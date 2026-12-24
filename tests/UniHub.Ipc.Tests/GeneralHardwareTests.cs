using System.Collections.Immutable;
using System.IO.Pipes;
using Microsoft.Extensions.Time.Testing;
using UniHub.Adapter.WindowsDisplay;
using UniHub.Daemon;
using UniHub.Host;
using UniHub.SessionAgent;
using UniHub.Shared;
using UniHub.Transport;

namespace UniHub.Ipc.Tests;

public class GeneralHardwareTests
{
    [Theory]
    [InlineData(null, "Control")]
    [InlineData("live-control", "Control")]
    [InlineData("live-readonly", "ReadOnly")]
    [InlineData("live", "ReadOnly")]
    [InlineData("unknown", "ReadOnly")]
    [InlineData("mock", "Mock")]
    public void Startup(string? option, string expected) => Assert.Equal(expected, LaunchOptions.ParseMode(option).ToString());

    [Fact]
    public async Task OnlyPreviouslySeenPeripheralsLeaveOfflineCards()
    {
        bool online = false;
        var bindings = new[] { "pointer", "he", "headset", "omni" }.Select(id => new LivePeripheral(id, "vendor",
            _ => HardwareReads.Device(id, "vendor", DeviceCategory.Deck, "", "") with { Connected = online },
            _ => Outcome.Locked, () => { }, () => { })).ToArray();
        using var rig = new LiveControlRig(bindings: bindings);
        var empty = await rig.Pull();
        Assert.All(bindings, b => Assert.False(empty.Devices.ContainsKey(b.Id)));
        online = true;
        var found = await rig.Pull();
        Assert.All(bindings, b => Assert.True(found.Devices[b.Id].Connected));
        online = false;
        var lost = await rig.Pull();
        Assert.All(bindings, b => Assert.False(lost.Devices[b.Id].Connected));
    }

    [Fact]
    public async Task DistinctLampBindingsNeverShareWritesOrReleases()
    {
        using var rig = new LiveControlRig();
        List<string> calls = [];
        LivePeripheral Binding(string id) => new(id, "lamp-array", _ => HardwareReads.Device(id, "lamp-array",
            DeviceCategory.Deck, "Lights", id, new Slot(new Lighting("LampArray", "", false, true), Access.ReadWrite)),
            _ => { calls.Add(id); return Outcome.Applied; }, () => calls.Add("release " + id), () => { });
        using var client = new LiveControlledHubClient(new LiveControls(() => throw new IOException(),
            _ => Outcome.Locked, _ => throw new IOException(), (_, _) => throw new IOException(),
            new DisplayPreview(() => throw new IOException(), _ => { }, () => () => { }, rig.Clock),
            () => throw new IOException(), _ => { }, () => throw new IOException(), () => { }))
            { DiscoverLamps = () => [Binding("lamp/a"), Binding("lamp/b")] };
        Assert.Equal(2, (await client.PullAsync()).Devices.Count);
        Assert.True((await client.ExecuteAsync(new SetReleased("lamp/a", true))).Success);
        Assert.Equal(Outcome.Locked, (await client.ExecuteAsync(new Write("lamp/a", new LightsOff()))).Outcome);
        Assert.True((await client.ExecuteAsync(new Write("lamp/b", new LightsOff()))).Success);
        Assert.Equal(["release lamp/a", "lamp/b"], calls);
    }

    [Fact]
    public void ConflictNamesAndAffectedDevices()
    {
        string[] names = ["iCUE", "Corsair.Service", "CorsairDeviceControlService", "GCC", "AorusLcdService",
            "lghub", "lghub_agent", "SignalRgb", "L-Connect", "FanControl"];
        var matches = DesktopSession.Identify(names);
        Assert.Equal(names.Length, matches.Length);
        foreach (var name in names) Assert.Contains(matches, m => m.Process == name + ".exe");
        var gpu = HardwareReads.Device("gpu", "nvidia", DeviceCategory.Gpu, "NVML", "RTX");
        Assert.True(UnifiedLiveHubClient.Affects(matches.Single(m => m.Process == "FanControl.exe"), gpu));
        Assert.False(UnifiedLiveHubClient.Affects(matches.Single(m => m.Process == "lghub.exe"), gpu));
    }

    [Theory]
    [InlineData(125.5, 350.5, 2, 126, 350)]
    [InlineData(100, 800, 1, 100, 600)]
    public void GraphicsRangesUseHardwareAndClampToWholeSafeWatts(double min, double max, int fans, int low, int high)
    {
        var gpu = HardwareReads.Device("gpu", "nvidia", DeviceCategory.Gpu, "NVML", "RTX 4070",
            new Slot(new Telemetry("NVML", [new("fanCount", "", fans, "", 0),
                new("limitMin", "", (decimal)min, "W", 1), new("limitMax", "", (decimal)max, "W", 1),
                new("limit", "", 200, "W", 0)]), Access.Read));
        using var router = new ThermalRouter();
        HubSnapshot state = new(ImmutableDictionary<string, Device>.Empty.Add("gpu", gpu), [], [], null, null, false, false, []);
        var card = router.Describe(state).Devices["gpu"];
        Assert.Equal(new RangeSpec(low, high, 1), card.Find<GpuPowerLimit>()!.Range);
        Assert.Equal(fans, card.Find<FanCurve>()!.Channels.Length);
        foreach (Patch invalid in new Patch[] { new SetDuty(fans, 60), new SetPowerLimit(low - 1) })
            Assert.Equal(Outcome.Invalid, router.Execute(new(Guid.NewGuid(), new("gpu", invalid)), state, default).Outcome);
        Assert.False(ThermalRouter.Supported(gpu with { VendorKey = "amd" }));
    }

    [Fact]
    public void LocalFallbackOnlyBeforeSendingAndNoReplayOnReplyLoss()
    {
        var clock = new FakeTimeProvider();
        Layout layout = new("screen", ImmutableDictionary<string, ScreenState>.Empty.Add("screen", new(true, false)));
        int applied = 0, restored = 0;
        DisplayPreview Local() => new(() => new([], layout), _ => applied++, () => () => restored++, clock);
        using var fallback = new AgentDisplayPreview(Local()) { Exchange = _ => null };
        fallback.Preview(layout);
        Assert.Contains("降级", fallback.Warning);
        clock.Advance(TimeSpan.FromSeconds(15));
        Assert.Equal(1, restored);
        using var disconnected = new AgentDisplayPreview(Local())
        {
            Exchange = r => r.Action == PreviewAction.Begin ? throw new IOException() : new(true, null, false)
        };
        Assert.Throws<IOException>(() => disconnected.Preview(layout));
        Assert.True(disconnected.RollbackFailed);
        Assert.Equal(1, applied);
    }

    [Fact]
    public async Task GenericDisplayIsWritableOnlyViaStandardItems()
    {
        using var rig = new LiveControlRig { Model = "Generic" };
        var screen = (await rig.Pull()).Devices["display/oled"];
        Assert.Equal("mccs", screen.VendorKey);
        Assert.Equal([16, 18], screen.Find<DisplayDdc>()!.Items.Keys.Order().Select(k => (int)k));
        Assert.True((await rig.Put(screen.Id, new SetVcp(16, 17))).Success);
        Assert.Equal(Outcome.Locked, (await rig.Put(screen.Id, new SetVcp(96, 15))).Outcome);
        Assert.Single(rig.Calls);
    }

    [Fact]
    public async Task HostDisconnectLeavesAgentTimerAndSnapshotAliveForExactlyFifteenSeconds()
    {
        var clock = new FakeTimeProvider();
        Layout original = new("screen", ImmutableDictionary<string, ScreenState>.Empty.Add("screen", new(true, false)));
        var current = original;
        var next = original with { Screens = original.Screens.SetItem("screen", new(true, true)) };
        var display = new DisplayPreview(() => new([new("screen", "Panel", 1920, 1080, 60, true)], current),
            layout => current = layout, () => { var saved = current; return () => current = saved; }, clock);
        using var agent = new DisplayHost(display, () => true);
        var owner = Guid.NewGuid();
        string name = "UH" + owner.ToString("N")[..16];
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using (var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
        using (var host = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous))
        {
            var connection = server.WaitForConnectionAsync(timeout.Token);
            await host.ConnectAsync(timeout.Token);
            await connection;
            var request = agent.Serve(server, timeout.Token);
            await Frames.WriteAsync(host, new PreviewRequest(owner, PreviewAction.Begin, next), timeout.Token);
            Assert.True((await Frames.ReadAsync<PreviewReply>(host, timeout.Token)).Accepted);
            await request;
        }
        clock.Advance(TimeSpan.FromMilliseconds(14999));
        Assert.True(current.Screens["screen"].Hdr);
        Assert.False(agent.Execute(new(Guid.NewGuid(), PreviewAction.Confirm)).Accepted);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Same(original, current);
        Assert.Null(display.Deadline);
        Assert.True(agent.Execute(new(owner, PreviewAction.Begin, next)).Accepted);
        Assert.True(agent.Execute(new(owner, PreviewAction.Restore)).Accepted);
        Assert.Same(original, current);
        Assert.True(agent.Execute(new(owner, PreviewAction.Begin, next)).Accepted);
        Assert.True(agent.Execute(new(owner, PreviewAction.Confirm)).Accepted);
        clock.Advance(TimeSpan.FromSeconds(16));
        Assert.Same(next, current);
    }
}
