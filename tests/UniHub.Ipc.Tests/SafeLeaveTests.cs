using System.Collections.Immutable;
using UniHub.Daemon;
using UniHub.Host;
using UniHub.Shared;
using UniHub.Transport;

namespace UniHub.Ipc.Tests;

public sealed class SafeLeaveTests
{
    private static readonly Device Board = HardwareReads.Device("board", "msi", DeviceCategory.System, "", "");
    private static readonly Write Power = new("gpu", new SetPowerLimit(500));
    private static readonly Write Hdr = new("display", new SetHdr("oled", true));

    private static LivePeripheral Listener(Action close) => new("listener", "test",
        _ => HardwareReads.Device("listener", "test", DeviceCategory.Deck, "", ""),
        _ => Outcome.Locked, () => { }, close);

    private sealed class Peer : IHubIpcClient
    {
        private static readonly Slot Fan = new(new FanCurve([], [], "3 s"), Access.ReadWrite, Tier: 2);
        private static readonly Device Card = HardwareReads.Device("gpu", "nvidia", DeviceCategory.Gpu, "", "",
            Fan, new Slot(new GpuPowerLimit(400, new(100, 600, 1)), Access.ReadWrite, Tier: 2));
        private readonly HubSnapshot state = new(new[] { Card, Board with
            { Capabilities = Board.Capabilities.Add(Fan.Value.Id, Fan) } }.ToImmutableDictionary(d => d.Id),
            [], [], null, null, false, false, []) { Live = new([]) };
        public readonly List<string> Restored = [];
        public Func<string, Outcome> Restore = _ => Outcome.Applied;
        public bool Skip;
        public Outcome Acquisition = Outcome.Applied;
        public Task? Waiting;
        public readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ValueTask<HubSnapshot> PullAsync(CancellationToken cancellationToken = default) => new(state);
        public async ValueTask<Reply> ExecuteAsync(HubCommand command, CancellationToken cancellationToken = default)
        {
            if (command is ThermalRequest { Operation: { Change: RestoreAuto { Index: null } } write })
            {
                Restored.Add(write.DeviceId);
                Entered.TrySetResult();
                if (Waiting != null) await Waiting;
                return new(Restore(write.DeviceId), state, Skip ? [write] : []);
            }
            return new(Acquisition, state, []);
        }
    }

    private static void Blocked(SafeLeaveResult result, string name)
    {
        Assert.False(result.Allowed);
        Assert.False(result.CanForceIgnore);
        Assert.Contains(name, result.BlockedReason);
        Assert.Contains(result.Steps, s => !s.Succeeded && s.Name.Contains(name) && s.Detail.Length > 0);
    }

    [Theory]
    [InlineData(Outcome.Disconnected)]
    [InlineData(Outcome.ReadbackMismatch)]
    [InlineData(Outcome.Partial)]
    [InlineData(Outcome.Locked)]
    public async Task NegativeReceiptPreventsLeaveAndRetainsLeaseForRetry(Outcome failure)
    {
        int closed = 0;
        var peer = new Peer { Restore = _ => failure };
        using var rig = new LiveControlRig(bindings: [Listener(() => closed++)]);
        using var hub = new UnifiedLiveHubClient(rig.Client, false, peer);
        Assert.True((await hub.ExecuteAsync(Power)).Success);
        var rejected = await hub.PrepareLeaveAsync();
        Blocked(rejected, "gpu");
        Assert.Equal(0, closed);
        peer.Restore = _ => Outcome.Applied;
        Assert.True((await hub.PrepareLeaveAsync()).Allowed);
        Assert.Equal(["gpu", "gpu"], peer.Restored);
        Assert.Equal(1, closed);
    }

    [Theory]
    [InlineData(Outcome.Partial)]
    [InlineData(Outcome.Disconnected)]
    public async Task UncertainAcquisitionStillRequiresExplicitRestore(Outcome acquisition)
    {
        var peer = new Peer { Acquisition = acquisition, Restore = _ => Outcome.ReadbackMismatch };
        using var rig = new LiveControlRig();
        using var hub = new UnifiedLiveHubClient(rig.Client, false, peer);
        Assert.False((await hub.ExecuteAsync(Power)).Success);
        Blocked(await hub.PrepareLeaveAsync(), "gpu");
        peer.Restore = _ => Outcome.Applied;
        Assert.True((await hub.PrepareLeaveAsync()).Allowed);
        Assert.Equal(["gpu", "gpu"], peer.Restored);
    }

    [Fact]
    public async Task LocalDisposeCannotBypassMissingDaemonReceipt()
    {
        var peer = new Peer { Restore = _ => throw new TimeoutException("未收到回执") };
        using var rig = new LiveControlRig();
        using var hub = new UnifiedLiveHubClient(rig.Client, false, peer);
        Assert.True((await hub.ExecuteAsync(Power)).Success);
        Assert.Contains("未收到回执", Assert.Throws<InvalidOperationException>(rig.Client.Dispose).Message);
        peer.Restore = _ => Outcome.Applied;
        Assert.True((await hub.PrepareLeaveAsync()).Allowed);
    }

    [Fact]
    public async Task AppliedWithSkippedRestoreIsNotAnAcknowledgement()
    {
        var peer = new Peer { Skip = true };
        using var rig = new LiveControlRig();
        using var hub = new UnifiedLiveHubClient(rig.Client, false, peer);
        Assert.True((await hub.ExecuteAsync(Power)).Success);
        Blocked(await hub.PrepareLeaveAsync(), "gpu");
        peer.Skip = false;
        Assert.True((await hub.PrepareLeaveAsync()).Allowed);
    }

    [Fact]
    public async Task FailedBoardDoesNotStrandGpuAndOnlyUnconfirmedDeviceIsRetried()
    {
        var peer = new Peer { Restore = id => id == "board" ? Outcome.ReadbackMismatch : Outcome.Applied };
        using var rig = new LiveControlRig(additional: [Board]);
        using var hub = new UnifiedLiveHubClient(rig.Client, false, peer);
        Assert.True((await hub.ExecuteAsync(Power)).Success);
        Assert.True((await hub.ExecuteAsync(new Write("gpu", new SetDuty(1, 48)))).Success);
        Assert.True((await hub.ExecuteAsync(new Write("board", new SetDuty(0, 42)))).Success);
        var result = await hub.PrepareLeaveAsync();
        Blocked(result, "board");
        Assert.Contains(result.Steps, s => s.Succeeded && s.Name.Contains("gpu"));
        Assert.Equal(["board", "gpu"], peer.Restored);
        peer.Restore = _ => Outcome.Applied;
        Assert.True((await hub.PrepareLeaveAsync()).Allowed);
        Assert.Equal(["board", "gpu", "board"], peer.Restored);
    }

    [Fact]
    public async Task SuccessfulLeaveOrdersRollbackBeforeThermalBeforeReleaseAndIsTerminal()
    {
        List<string> events = [];
        using var rig = new LiveControlRig(bindings: [Listener(() => events.Add("close"))]);
        var peer = new Peer { Restore = id =>
        {
            events.Add(rig.Current.Screens["oled"].Hdr ? "wrong" : id);
            return Outcome.Applied;
        } };
        using var hub = new UnifiedLiveHubClient(rig.Client, false, peer);
        Assert.True((await hub.ExecuteAsync(Power)).Success);
        Assert.True((await hub.ExecuteAsync(Hdr)).Success);
        ISafeShutdownHubClient client = hub;
        var result = await client.PrepareLeaveAsync(default);
        Assert.True(result.Allowed);
        Assert.Null(result.BlockedReason);
        Assert.All(result.Steps, s => Assert.True(s.Succeeded));
        Assert.Same(result, await rig.Client.PrepareLeaveAsync());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => hub.ExecuteAsync(Power).AsTask());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => rig.Send(Hdr).AsTask());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => hub.PullAsync().AsTask());
        Assert.Equal(["gpu", "close"], events);
        Assert.Equal(["display", "restore"], rig.Calls);
    }

    [Fact]
    public async Task RollbackFailureStillReturnsThermalControlWithoutClosingSession()
    {
        int closed = 0;
        var peer = new Peer();
        using var rig = new LiveControlRig(bindings: [Listener(() => closed++)]) { FailRestore = true };
        using var hub = new UnifiedLiveHubClient(rig.Client, false, peer);
        Assert.True((await hub.ExecuteAsync(Power)).Success);
        Assert.True((await hub.ExecuteAsync(Hdr)).Success);
        Blocked(await hub.PrepareLeaveAsync(), "显示回滚");
        Assert.Equal(["gpu"], peer.Restored);
        Assert.Equal(0, closed);
        rig.FailRestore = false;
        Assert.True((await hub.PrepareLeaveAsync()).Allowed);
        Assert.Equal(1, closed);
        Assert.Single(peer.Restored);
    }

    [Fact]
    public async Task HungRestoreDoesNotRaceRetryOrRelease()
    {
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var peer = new Peer { Waiting = resume.Task };
        int closed = 0;
        using var rig = new LiveControlRig(bindings: [Listener(() => closed++)]);
        using var hub = new UnifiedLiveHubClient(rig.Client, false, peer);
        Assert.True((await hub.ExecuteAsync(Power)).Success);
        rig.Client.StepTimeout = TimeSpan.FromMilliseconds(150);
        rig.Client.DrainTimeout = TimeSpan.FromMilliseconds(100);
        try
        {
            var leave = hub.PrepareLeaveAsync();
            await peer.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Blocked(await leave, "gpu");
            Blocked(await hub.PrepareLeaveAsync(), "等待设备操作");
            Assert.Single(peer.Restored);
            Assert.Equal(0, closed);
        }
        finally { resume.SetResult(); }
        rig.Client.DrainTimeout = rig.Client.StepTimeout = TimeSpan.FromSeconds(5);
        Assert.True((await hub.PrepareLeaveAsync()).Allowed);
        Assert.Equal(1, closed);
        Assert.Single(peer.Restored);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InFlightWriteMustFinishBeforeRelease(bool timeout)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var resume = new ManualResetEventSlim();
        int closed = 0;
        using var rig = new LiveControlRig(bindings: [Listener(() => closed++)], configure: c => c with
        {
            ApplyAudio = patch =>
            {
                entered.TrySetResult();
                resume.Wait(TimeSpan.FromSeconds(5));
                return c.ApplyAudio(patch);
            }
        });
        using var hub = new UnifiedLiveHubClient(rig.Client, false);
        var write = hub.ExecuteAsync(new Write("audio", new PatchEndpoint("speaker", 20))).AsTask();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        if (timeout) rig.Client.DrainTimeout = TimeSpan.FromMilliseconds(100);
        var leaving = hub.PrepareLeaveAsync();
        try
        {
            Assert.Same(leaving, rig.Client.PrepareLeaveAsync());
            Assert.False(leaving.IsCompleted);
            await Assert.ThrowsAsync<ObjectDisposedException>(() => hub.ExecuteAsync(Hdr).AsTask());
            if (timeout) Blocked(await leaving, "等待设备操作");
            Assert.Equal(0, closed);
        }
        finally { resume.Set(); }
        Assert.True((await write).Success);
        Assert.True((await (timeout ? hub.PrepareLeaveAsync() : leaving)).Allowed);
        Assert.Equal(1, closed);
    }

    [Fact]
    public async Task SlowNativePollOutlivesPullButCannotOutliveRelease()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var resume = new ManualResetEventSlim();
        using var rig = new LiveControlRig(configure: c => c with
        {
            ReadAudio = () => { entered.TrySetResult(); resume.Wait(TimeSpan.FromSeconds(5)); return c.ReadAudio(); }
        });
        try
        {
            var pull = rig.Pull();
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Contains("audio", (await pull).Live!.Unavailable);
            rig.Client.DrainTimeout = TimeSpan.FromMilliseconds(100);
            Blocked(await rig.Client.PrepareLeaveAsync(), "等待设备操作");
        }
        finally { resume.Set(); }
        rig.Client.DrainTimeout = TimeSpan.FromSeconds(3);
        Assert.True((await rig.Client.PrepareLeaveAsync()).Allowed);
    }

    [Fact]
    public async Task CancellationDuringDetachedTelemetryReadLeavesHandlesIntact()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var resume = new ManualResetEventSlim();
        using var cancel = new CancellationTokenSource();
        int closed = 0;
        LiveControls? controls = null;
        using var rig = new LiveControlRig(configure: c => controls = c);
        using var client = new LiveControlledHubClient(controls! with
            { Peripherals = [Listener(() => closed++)] }, new LiveSource("slow", () =>
            {
                entered.TrySetResult();
                resume.Wait(TimeSpan.FromSeconds(5));
                return [];
            }));
        try
        {
            var pull = client.PullAsync();
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Contains("slow", (await pull).Live!.Unavailable);
            var leave = client.PrepareLeaveAsync(cancel.Token);
            cancel.Cancel();
            Blocked(await leave, "等待设备操作");
            Assert.Equal(0, closed);
        }
        finally { resume.Set(); }
        Assert.True((await client.PrepareLeaveAsync()).Allowed);
        Assert.Equal(1, closed);
    }

    [Fact]
    public async Task ReleaseExceptionRetainsOnlyUnfinishedResourcesForRetry()
    {
        int first = 0, second = 0;
        using var rig = new LiveControlRig(bindings: [Listener(() => first++),
            Listener(() => { if (++second == 1) throw new IOException("busy"); }) with { Id = "second" }]);
        Blocked(await rig.Client.PrepareLeaveAsync(), "second");
        await Assert.ThrowsAsync<ObjectDisposedException>(() => rig.Send(Hdr).AsTask());
        Assert.True((await rig.Client.PrepareLeaveAsync()).Allowed);
        Assert.Equal((1, 2), (first, second));
    }

    [Fact]
    public async Task PreCancelledLeaveDoesNotDisposeTheSession()
    {
        using var rig = new LiveControlRig();
        Blocked(await rig.Client.PrepareLeaveAsync(new(true)), "等待设备操作");
        Assert.NotEmpty((await rig.Pull()).Devices);
        Assert.True((await rig.Client.PrepareLeaveAsync()).Allowed);
    }

    [Fact]
    public async Task DaemonDistinguishesCancelledAndConfirmedRestore()
    {
        using var router = new ThermalRouter();
        using var rig = new LiveControlRig();
        var state = await rig.Pull();
        var restore = new ThermalRequest(Guid.NewGuid(), new("gpu", new RestoreAuto()));
        var cancelled = router.Execute(restore, state, new(true));
        Assert.False(cancelled.Success);
        Assert.Contains("未确认", cancelled.Message);
        Assert.Single(cancelled.Skipped);
        var ok = router.Execute(restore, state, default);
        Assert.True(ok.Success);
        Assert.Empty(ok.Skipped);
        Assert.Contains("已归还或未接管", ok.Message);
    }
}
