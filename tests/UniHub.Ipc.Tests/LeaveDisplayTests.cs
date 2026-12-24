using System.Collections.Immutable;
using UniHub.Host;
using UniHub.Shared;
using UniHub.Transport;

namespace UniHub.Ipc.Tests;

public sealed class LeaveDisplayTests
{
    private static readonly Write Hdr = new("display", new SetHdr("oled", true));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedImmediateOrTimedRollbackBlocksModeChangeUntilVerified(bool expire)
    {
        using var rig = new LiveControlRig { FailRestore = true };
        using var hub = new UnifiedLiveHubClient(rig.Client, false);
        Assert.True((await hub.ExecuteAsync(Hdr)).Success);
        if (expire) rig.Clock.Advance(TimeSpan.FromSeconds(15));
        var refused = await hub.PrepareLeaveAsync();
        Assert.False(refused.Allowed);
        Assert.Contains("显示回滚", refused.BlockedReason);
        Assert.True(rig.Current.Screens["oled"].Hdr);
        Assert.True((await hub.PullAsync()).Live!.DisplayRollbackFailed);
        rig.FailRestore = false;
        Assert.True((await hub.PrepareLeaveAsync()).Allowed);
        Assert.False(rig.Current.Screens["oled"].Hdr);
    }

    [Fact]
    public async Task ConfirmedLayoutIsPreserved()
    {
        using var rig = new LiveControlRig();
        using var hub = new UnifiedLiveHubClient(rig.Client, false);
        Assert.True((await hub.ExecuteAsync(Hdr)).Success);
        Assert.True((await hub.ExecuteAsync(new ResolveDisplay(true))).Success);
        Assert.True((await hub.PrepareLeaveAsync()).Allowed);
        Assert.True(rig.Current.Screens["oled"].Hdr);
        Assert.DoesNotContain("restore", rig.Calls);
    }

    [Fact]
    public async Task AgentAbsentExposesLocalWarningAndLeaveRestoresCinema()
    {
        using var rig = new LiveControlRig(configure: c => c with
        {
            Display = new AgentDisplayPreview(c.Display) { Exchange = _ => null }
        });
        using var hub = new UnifiedLiveHubClient(rig.Client, false);
        var result = await hub.ExecuteAsync(new ApplyScene("cinema"));
        Assert.True(result.Success);
        Assert.Contains(result.State.Live!.Diagnostics, m => m.Contains("Host 内 15 秒"));
        Assert.NotNull(result.State.DisplayConfirmationDeadline);
        Assert.Equal("tv", rig.Current.Primary);
        Assert.True((await hub.PrepareLeaveAsync()).Allowed);
        Assert.Equal("oled", rig.Current.Primary);
    }

    [Theory]
    [InlineData("rejected")]
    [InlineData("pending")]
    [InlineData("disconnected")]
    [InlineData("mismatch")]
    public async Task AgentMustConfirmTheEndAndLocalReadMustMatchOriginal(string failure)
    {
        var deadline = DateTimeOffset.UtcNow.AddMinutes(1);
        bool retry = false;
        int restores = 0;
        LiveControlRig? rig = null;
        Layout? before = null;
        PreviewReply? Exchange(PreviewRequest request)
        {
            if (request.Action == PreviewAction.Begin)
            {
                before = rig!.Current;
                rig.Current = request.Layout!;
                return new(true, deadline, false);
            }
            if (request.Action != PreviewAction.Restore) return new(true, null, false);
            restores++;
            if (!retry)
                return failure switch
                {
                    "rejected" => new(false, null, false),
                    "pending" => new(true, deadline, false),
                    "disconnected" => null,
                    _ => new(true, null, false)
                };
            rig!.Current = before!;
            return new(true, null, false);
        }
        using var instance = rig = new LiveControlRig(configure: c => c with
            { Display = new AgentDisplayPreview(c.Display) { Exchange = Exchange } });
        using var hub = new UnifiedLiveHubClient(rig.Client, false);
        Assert.True((await hub.ExecuteAsync(Hdr)).Success);
        Assert.False((await hub.PrepareLeaveAsync()).Allowed);
        Assert.True(rig.Current.Screens["oled"].Hdr);
        retry = true;
        // If the agent already dropped its transaction, only an independently
        // observed correction to the original layout can satisfy the local check.
        if (failure == "mismatch")
        {
            Assert.False((await hub.PrepareLeaveAsync()).Allowed);
            rig.Current = before!;
        }
        Assert.True((await hub.PrepareLeaveAsync()).Allowed);
        Assert.False(rig.Current.Screens["oled"].Hdr);
        Assert.Equal(failure == "mismatch" ? 1 : 2, restores);
        Assert.Empty(rig.Calls);
    }

    private sealed class Size : ISizePreview
    {
        public DateTimeOffset? Deadline { get; private set; }
        public Exception? RollbackError { get; private set; }
        public bool Fail, Closed;
        public int Restores;
        public void PreviewCentered(bool enabled) => Deadline = DateTimeOffset.UtcNow.AddSeconds(15);
        public bool Confirm() => false;
        public void Rollback()
        {
            Restores++;
            Deadline = null;
            RollbackError = Fail ? new IOException("readback") : null;
        }
        public void Dispose() => Closed = true;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SizePreviewChecksSilentFailureBeforeDisposing(bool fail)
    {
        var size = new Size { Fail = fail };
        using var rig = new LiveControlRig(configure: c => c with
        {
            ReadDdc = id => c.ReadDdc(id) with { SupportsSizePreview = true },
            SizePreview = _ => size
        });
        using var hub = new UnifiedLiveHubClient(rig.Client, false);
        Assert.True((await hub.ExecuteAsync(new Write("display/oled", new SetDisplaySizeMode(true)))).Success);
        if (fail)
        {
            var rejected = await hub.PrepareLeaveAsync();
            Assert.False(rejected.Allowed);
            Assert.Contains("尺寸", rejected.BlockedReason);
            Assert.False(size.Closed);
            size.Fail = false;
        }
        Assert.True((await hub.PrepareLeaveAsync()).Allowed);
        Assert.True(size.Closed);
        Assert.Equal(fail ? 2 : 1, size.Restores);
    }

    private sealed class Desktop : IDesktopSession
    {
        public string? Process;
        public string? ForegroundProcess() => Process;
        public Func<string?> Scene = () => null;
        public string? ForegroundScene() => Scene();
        public string? Error => null;
        public ImmutableArray<GameRule> ReadRules() => [];
        public Outcome Edit(EditGameRule edit) => Outcome.Invalid;
        public ImmutableArray<Conflict> Conflicts() => [];
    }

    [Fact]
    public async Task ForegroundObservationFinishingAfterFreezeCannotStartNewScene()
    {
        var desktop = new Desktop();
        using var rig = new LiveControlRig();
        using var hub = new UnifiedLiveHubClient(rig.Client, false, desktop: desktop);
        await hub.PullAsync();
        using var resume = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        desktop.Scene = () =>
        {
            entered.TrySetResult();
            resume.Wait(TimeSpan.FromSeconds(5));
            return "day";
        };
        var observation = Task.Run(async () => await hub.PullAsync());
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var leave = hub.PrepareLeaveAsync();
        resume.Set();
        Assert.Null((await observation).ActiveScene);
        Assert.True((await leave).Allowed);
        Assert.Empty(rig.Calls);
    }

    [Theory]
    [InlineData(Outcome.Disconnected)]
    [InlineData(Outcome.Applied)]
    public async Task UnrestoredGameSettingRetainsPeripheralAcrossRetry(Outcome replyWithoutRestore)
    {
        var desktop = new Desktop();
        bool close = false, fail = false;
        int balance = 40;
        var binding = new LivePeripheral("headset", "sony", _ => HardwareReads.Device("headset", "sony",
            DeviceCategory.Audio, "", "", new Slot(new AudioBalance(balance, 10), Access.ReadWrite)), patch =>
        {
            if (fail) return replyWithoutRestore;
            balance = ((SetBalance)patch).GameChat;
            return Outcome.Applied;
        }, () => { }, () => close = true);
        using var rig = new LiveControlRig(bindings: [binding], configure: c => c with
        {
            ReadGameAudio = () => new(null, null, null, null, null, null, [], [], new("flat", EqPreset.Flat, []),
                [new("game.exe", null, null, 60, null)])
        });
        using var hub = new UnifiedLiveHubClient(rig.Client, false, desktop: desktop);
        await hub.PullAsync();
        desktop.Process = "game.exe";
        await hub.PullAsync();
        Assert.Equal(60, balance);
        fail = true;
        var failed = await hub.PrepareLeaveAsync();
        Assert.False(failed.Allowed);
        Assert.Contains("游戏配置", failed.BlockedReason);
        Assert.False(close);
        fail = false;
        Assert.True((await hub.PrepareLeaveAsync()).Allowed);
        Assert.Equal(40, balance);
        Assert.True(close);
    }
}
