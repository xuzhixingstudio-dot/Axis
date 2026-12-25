using System.Collections.Immutable;
using UniHub.Daemon;
using UniHub.Host;
using UniHub.Shared;
using UniHub.Transport;
using Gpu = UniHub.Adapter.NvidiaGpu;

namespace UniHub.Ipc.Tests;

public sealed class RecoveryTests
{
    private static Device Board(long stamp) => HardwareReads.Device("board", "msi", DeviceCategory.System,
        "board", "board", new Slot(new Telemetry("EC", [new("board.chip", "chip", 0xd592, "", 0),
            new("cpu.tctl", "CPU", 50, "°C", 0)], stamp), Access.Read));

    private sealed class Peer(HubSnapshot value) : IHubIpcClient
    {
        public Exception? Failure;
        public ValueTask<HubSnapshot> PullAsync(CancellationToken cancellationToken = default) =>
            Failure == null ? new(value) : ValueTask.FromException<HubSnapshot>(Failure);
        public ValueTask<Reply> ExecuteAsync(HubCommand command, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Stale thermal data must never be used for a write");
    }

    [Theory]
    [InlineData(0, "未检测到")]
    [InlineData(1, "超时")]
    [InlineData(2, "拒绝访问")]
    [InlineData(3, "版本不匹配")]
    public async Task DisconnectPreservesOnlyReadOnlyInventoryAndExplainsFailure(int kind, string reason)
    {
        using var router = new ThermalRouter();
        var board = Board(TimeProvider.System.GetTimestamp());
        var snapshot = router.Describe(new(ImmutableDictionary<string, Device>.Empty.Add("board", board),
            [], [], null, null, false, false, []) { Live = new([]) });
        var source = new Peer(snapshot);
        var view = new DaemonViewClient(source);
        using var rig = new LiveControlRig(additional: [board]);
        using var hub = new UnifiedLiveHubClient(rig.Client, false, view);
        Assert.True((await hub.PullAsync()).Live!.DaemonConnected);
        source.Failure = kind switch
        {
            0 => new FileNotFoundException(), 1 => new TimeoutException(),
            2 => new UnauthorizedAccessException(), _ => new InvalidDataException()
        };
        var held = await hub.PullAsync();
        Assert.False(held.Live!.DaemonConnected);
        Assert.NotNull(held.Live.StaleSince);
        Assert.Contains(held.Live.Diagnostics, text => text.Contains(reason));
        Assert.Equal(Access.Read, held.Devices["board"].Capabilities[CapabilityId.FanCurve].Access);
        Assert.Equal(Outcome.Locked, (await hub.ExecuteAsync(new Write("board", new SetDuty(0, 50)))).Outcome);
        var expired = DaemonViewClient.Expired(snapshot with
            { Live = snapshot.Live! with { StaleSince = DateTimeOffset.UtcNow.AddMinutes(-1) } }, reason);
        Assert.Empty(expired.Devices);
        source.Failure = null;
        Assert.Null((await view.PullAsync()).Live!.StaleSince);
    }

    [Fact]
    public async Task SensorLoopAdvancesWhilePeripheralProbeRemainsBlocked()
    {
        int samples = 0;
        var hid = new BlockedProbe();
        var again = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var hub = new TelemetryHub(new(new LiveSource("EC", () =>
        {
            long stamp = TimeProvider.System.GetTimestamp();
            if (Interlocked.Increment(ref samples) >= 2 && hid.IsBlocked) again.TrySetResult(stamp);
            return [Board(stamp)];
        })), new(new LiveSource("HID", () =>
        {
            hid.Block();
            return [];
        })));
        hub.Start();
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await hid.Entered.WaitAsync(deadline.Token);
            long stamp = await again.Task.WaitAsync(deadline.Token);
            // The driver callback runs before TelemetryHub publishes the new snapshot.
            var sample = ThermalRouter.Temperature(await hub.PullAsync(deadline.Token), "CPU Tctl");
            while (sample is null || sample.Value.Time < stamp)
            {
                await Task.Delay(20, deadline.Token);
                sample = ThermalRouter.Temperature(await hub.PullAsync(deadline.Token), "CPU Tctl");
            }
            Assert.NotNull(sample);
            Assert.Equal(50u, sample.Value.Degrees);
            Assert.True(hid.IsBlocked);
        }
        finally { hid.Release(); }
    }

    [Fact]
    public void VerifiedReadbackOverridesOnlyPollsThatStartedBeforeWrite()
    {
        var card = HardwareReads.Device("gpu", "nvidia", DeviceCategory.Gpu, "", "", HardwareReads.GraphicsSlot(
            new("RTX 5090 D", "1", FanRpm: 0, Policy1: Gpu.FanPolicy.Automatic,
                LimitMilliwatts: 500000, MinMilliwatts: 400000, MaxMilliwatts: 600000,
                Acoustic: new(50, 70, 85)) { FanCount = 3 }));
        var updated = new Gpu.NvmlSnapshot(new(450000, 400000, 600000, 600000),
            [new(50, Gpu.FanPolicy.Manual), new(0, Gpu.FanPolicy.Automatic), new(0, Gpu.FanPolicy.Automatic)],
            new(50, 65, 85));
        var merged = ThermalRouter.MergeReadback(card, 3, updated);
        using var router = new ThermalRouter();
        var actual = router.Describe(new(ImmutableDictionary<string, Device>.Empty.Add("gpu", merged),
            [], [], null, null, false, false, [])).Devices["gpu"];
        Assert.Equal(450, actual.Find<GpuPowerLimit>()!.Watts);
        Assert.Equal(65, actual.Find<FanCurve>()!.TemperatureTarget);
        Assert.Contains("手动", actual.Find<FanCurve>()!.Channels[0].Motion);
        Assert.Equal(card.Find<Telemetry>()!.Samples, merged.Find<Telemetry>()!.Samples);
        Assert.Same(card, ThermalRouter.MergeReadback(card, 0, updated));
    }

    private sealed class Desktop : IDesktopSession
    {
        public string? Foreground;
        public string? ForegroundProcess() => Foreground;
        public string? ForegroundScene() => null;
        public string? Error => null;
        public ImmutableArray<GameRule> ReadRules() => [];
        public Outcome Edit(EditGameRule edit) => Outcome.Invalid;
        public ImmutableArray<Conflict> Conflicts() => [];
    }

    [Fact]
    public async Task GameExitRetriesOnlyUnrestoredBalanceAfterTemporaryFailure()
    {
        var desktop = new Desktop();
        var balance = 40;
        var anc = AncMode.Off;
        int restoredAnc = 0;
        bool fail = false;
        var binding = new LivePeripheral("headset", "sony", _ => HardwareReads.Device("headset", "sony",
            DeviceCategory.Audio, "", "", new Slot(new AudioBalance(balance, 10), Access.ReadWrite),
            new Slot(new Anc(anc), Access.ReadWrite)), patch =>
        {
            if (patch is SetBalance mix)
            {
                if (fail) return Outcome.Disconnected;
                balance = mix.GameChat;
            }
            if (patch is SetAnc mode)
            {
                anc = mode.Mode;
                if (anc == AncMode.Off) restoredAnc++;
            }
            return Outcome.Applied;
        }, () => { }, () => { });
        GameAudio Game() => new(null, null, null, null, null, null, [], [], new("flat", EqPreset.Flat, []),
            [new("game.exe", null, AncMode.NoiseCancel, 60, null)]);
        using var rig = new LiveControlRig(bindings: [binding], configure: c => c with { ReadGameAudio = Game });
        using var hub = new UnifiedLiveHubClient(rig.Client, false, desktop: desktop);
        await hub.PullAsync();
        desktop.Foreground = "game.exe";
        await hub.PullAsync();
        Assert.Equal((60, AncMode.NoiseCancel), (balance, anc));
        fail = true;
        desktop.Foreground = null;
        Assert.Contains((await hub.PullAsync()).Live!.Unavailable, text => text.Contains("未完整恢复"));
        Assert.Equal((60, AncMode.Off), (balance, anc));
        fail = false;
        await hub.PullAsync();
        Assert.Equal((40, AncMode.Off), (balance, anc));
        Assert.Equal(1, restoredAnc);
    }

    private sealed class BusyThermalPeer(HubSnapshot snapshot) : IHubIpcClient
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<Patch> Operations { get; } = [];
        public ValueTask<HubSnapshot> PullAsync(CancellationToken cancellationToken = default) => new(snapshot);
        public async ValueTask<Reply> ExecuteAsync(HubCommand command, CancellationToken cancellationToken = default)
        {
            if (command is ThermalRequest { Operation: { } write })
            {
                Operations.Add(write.Change);
                if (write.Change is SetDuty)
                {
                    Entered.TrySetResult();
                    await Resume.Task.WaitAsync(TimeSpan.FromSeconds(4), cancellationToken);
                }
            }
            return new(Outcome.Applied, snapshot, []);
        }
    }

    [Fact]
    public async Task ReleasingDuringThermalWriteRestoresAfterAcquisitionWithoutBlockingAudio()
    {
        using var router = new ThermalRouter();
        var board = Board(TimeProvider.System.GetTimestamp());
        var peer = new BusyThermalPeer(router.Describe(new(ImmutableDictionary<string, Device>.Empty.Add("board", board),
            [], [], null, null, false, false, []) { Live = new([]) }));
        using var rig = new LiveControlRig(additional: [board]);
        using var hub = new UnifiedLiveHubClient(rig.Client, false, peer);
        await hub.PullAsync();
        var write = hub.ExecuteAsync(new Write("board", new SetDuty(0, 45))).AsTask();
        await peer.Entered.Task.WaitAsync(TimeSpan.FromSeconds(1));
        var release = hub.ExecuteAsync(new SetReleased("board", true)).AsTask();
        try
        {
            var audio = await hub.ExecuteAsync(new Write("audio", new PatchEndpoint("speaker", 30))).AsTask()
                .WaitAsync(TimeSpan.FromSeconds(1));
            Assert.True(audio.Success);
            Assert.False(release.IsCompleted);
        }
        finally { peer.Resume.TrySetResult(); }
        Assert.True((await write).Success);
        Assert.Equal(HandleState.Released, (await release).State.Devices["board"].Handle);
        Assert.Equal<Patch>([new SetDuty(0, 45), new RestoreAuto()], peer.Operations);
        Assert.Equal(Outcome.Locked, (await hub.ExecuteAsync(new Write("board", new SetDuty(0, 50)))).Outcome);
    }
}
