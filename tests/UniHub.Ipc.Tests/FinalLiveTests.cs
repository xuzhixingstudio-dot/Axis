using UniHub.Daemon;
using UniHub.Host;
using UniHub.Shared;
using UniHub.Transport;

namespace UniHub.Ipc.Tests;

public sealed class FinalLiveTests
{
    [Theory]
    [InlineData("--minimized", true)]
    [InlineData("--MINIMIZED", true)]
    [InlineData("--minimized=false", false)]
    [InlineData("--mode=live-control", false)]
    public void OnlyStandaloneFlagHidesWindow(string arg, bool expected)
        => Assert.Equal(expected, LaunchOptions.Minimized(["app", arg]));

    [Theory]
    [InlineData("127.0.0.1", 6742, true)]
    [InlineData("0.0.0.0", 6742, true)]
    [InlineData("127.0.0.1", 6743, false)]
    [InlineData("192.168.2.1", 6742, false)]
    public void SdkOnlyTargetsTheLocalListener(string address, int port, bool expected)
        => Assert.Equal(expected, BoardLighting.HasListener([new(System.Net.IPAddress.Parse(address), port)]));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExtendedDisplayControlsSurviveBothProjectionLayers(bool readOnly)
    {
        using var rig = new LiveControlRig();
        foreach (var (code, value) in new (byte, int)[] { (20, 11), (22, 60), (24, 70), (26, 80), (220, 1), (253, 2) })
            rig.Values.Add(code, value);
        using var client = new UnifiedLiveHubClient(rig.Client, readOnly);
        const string id = "display/oled";
        var items = (await client.PullAsync()).Devices[id].Find<DisplayDdc>()!.Items;
        Assert.Equal(11, items.Count);
        Assert.All(items.Values, v => Assert.Equal(readOnly || v.Code is 214 or 253 ? Access.Read : Access.ReadWrite, v.Access));
        foreach (Patch patch in new Patch[] { new SetVcp(20, 8), new SetVcp(220, 5), new RestoreRgbGains() })
            Assert.Equal(readOnly ? Outcome.Locked : Outcome.Applied, (await client.ExecuteAsync(new Write(id, patch))).Outcome);
        Assert.Equal(Outcome.Locked, (await client.ExecuteAsync(new Write(id, new SetVcp(253, 1)))).Outcome);
        Assert.Equal(readOnly ? 0 : 5, rig.Calls.Count);
        if (!readOnly) Assert.All(new byte[] { 22, 24, 26 }, c => Assert.Equal(100, rig.Values[c]));
    }

    [Fact]
    public async Task RgbResetStopsOnMismatchAndRequiresManualRecheck()
    {
        using var rig = new LiveControlRig { VcpOffset = -1 };
        foreach (byte c in new byte[] { 22, 24, 26 }) rig.Values[c] = 65;
        using var client = new UnifiedLiveHubClient(rig.Client, false);
        var reset = new Write("display/oled", new RestoreRgbGains());
        var result = await client.ExecuteAsync(reset);
        Assert.Equal(Outcome.ReadbackMismatch, result.Outcome);
        Assert.Contains("100/100/100", result.Message);
        Assert.Equal(Outcome.Locked, (await client.ExecuteAsync(reset)).Outcome);
        Assert.Single(rig.Calls);
        Assert.Equal(65, rig.Values[24]);
        rig.VcpOffset = 0;
        foreach (byte c in new byte[] { 22, 24, 26 })
            Assert.True((await client.ExecuteAsync(new RetryRead(reset.DeviceId, CapabilityId.DisplayDdc, c))).Success);
        Assert.True((await client.ExecuteAsync(reset)).Success);
    }

    [Fact]
    public async Task FiveLiveDisplayValuesAreProjectedWithIndependentPermissions()
    {
        using var rig = new LiveControlRig();
        rig.Values[16] = 100;
        rig.Values[98] = 50;
        using var client = new UnifiedLiveHubClient(rig.Client, false);
        var screen = (await client.PullAsync()).Devices["display/oled"];
        Assert.Contains("M10S", screen.Model);
        var items = screen.Find<DisplayDdc>()!.Items;
        Assert.Equal(5, items.Count);
        foreach (var (code, value) in rig.Values)
        {
            Assert.Equal(value, items[code].Value);
            Assert.Equal(code is 214 ? Access.Read : Access.ReadWrite, items[code].Access);
        }
        Assert.Empty(rig.Calls);
    }

    [Fact]
    public async Task DaemonProjectsBothCcdsAndMergesOnlyCpuWithLocalStorage()
    {
        Slot cpu = TelemetryHub.CpuChannels(new(new Telemetry("PawnIO",
            [new("ccd.1", "CCD1", 44, "°C", 1), new("ccd.2", "CCD2", 46, "°C", 1),
             new("package", "Power", 75, "W", 1), new("tctl", "Tctl", 55, "°C", 1),
             new("nvme", "Remote", 99, "°C", 0)]), Access.Read));
        var board = HardwareReads.Device("board", "msi", DeviceCategory.System, "cpu", "board",
            new Slot(new Telemetry("CIM", [new("nvme", "Local", 47, "°C", 0)]), Access.Read));
        using var rig = new LiveControlRig(additional: [board]);
        using var daemon = new TelemetryHub(new LiveReadOnlyHubClient(new LiveSource("fixture",
            () => [board with { Capabilities = board.Capabilities.SetItem(CapabilityId.Telemetry, cpu) }])));
        daemon.Agent.Record(new(SessionEventKind.Foreground, 42, FullScreenKind.Borderless) { Game = true });
        daemon.Agent.Record(new(SessionEventKind.Poll));
        daemon.Start();
        using var client = new UnifiedLiveHubClient(rig.Client, false, daemon);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        while ((await daemon.PullAsync(timeout.Token)).Devices.Count == 0) await Task.Delay(10, timeout.Token);
        var snapshot = await client.PullAsync();
        var metrics = snapshot.Devices["board"].Find<Telemetry>()!.Metrics.ToDictionary(m => m.Key, m => m.Value);
        Assert.Equal(44, metrics["cpu.ccd1"]);
        Assert.Equal(46, metrics["cpu.ccd2"]);
        Assert.Equal(55, metrics["cpu.tctl"]);
        Assert.Equal(75, metrics["cpu.power"]);
        Assert.Equal(47, metrics["nvme"]);
        Assert.Contains("前台游戏 · 无边框全屏", Assert.Single(snapshot.Live!.Diagnostics));
        daemon.Agent.Record(new(SessionEventKind.Locked));
        daemon.Agent.Record(new(SessionEventKind.Ready));
        Assert.Contains("已锁屏", daemon.Agent.Describe());
        daemon.Agent.Reset();
        Assert.DoesNotContain("前台游戏", daemon.Agent.Describe());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("8.8.8.8")]
    [InlineData("localhost")]
    [InlineData("127.0.0.1")]
    [InlineData("192.168.1.255")]
    public async Task NoConfiguredPrivateTargetMeansNoPairingOrWrite(string? address)
    {
        var tv = Television.Create(address, Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json"));
        using var rig = new LiveControlRig(bindings: [tv]);
        using var hub = new UnifiedLiveHubClient(rig.Client, false);
        var device = (await hub.PullAsync()).Devices["tv"];
        Assert.Equal(Access.Read, Assert.Single(device.Capabilities).Value.Access);
        Assert.False(device.Find<DisplayNetworkControl>()!.NeedsPairing);
        Assert.Equal(Outcome.Locked, tv.Apply(new ControlScreen(ScreenAction.Pair)));
        Assert.Equal(Outcome.Locked, (await hub.ExecuteAsync(new Write("tv", new ControlScreen(ScreenAction.Off)))).Outcome);
    }

    [Fact]
    public void PrivateAddressWaitsForExplicitPairingAndInvalidOverrideCannotFallBack()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, """{"ip":"192.168.1.10"}""");
            var tv = Television.Create(null, file);
            Assert.True(tv.Read(null).Find<DisplayNetworkControl>()!.NeedsPairing);
            Assert.Equal(Outcome.Locked, tv.Apply(new ControlScreen(ScreenAction.Standby)));
            tv.Dispose();
            var invalid = Television.Create("invalid", file);
            Assert.Equal(Access.Read, Assert.Single(invalid.Read(null).Capabilities).Value.Access);
            invalid.Dispose();
        }
        finally { File.Delete(file); }
    }

    private sealed class Light(string id, bool lamp)
    {
        public readonly List<Patch> Calls = [];
        public bool Owned, Fail;
        public int Reads;
        public LivePeripheral Binding => new(id, "vendor", _ =>
        {
            Reads++;
            var rgb = new Lighting(lamp ? "LampArray" : "OpenRGB", "online", !lamp && Owned, lamp && Owned);
            return HardwareReads.Device(id, "vendor", lamp ? DeviceCategory.Keyboard : DeviceCategory.System,
                id, id, new Slot(rgb, Access.ReadWrite));
        }, change =>
        {
            Calls.Add(change);
            if (Fail) return Outcome.ReadbackMismatch;
            Owned = change is LightsOff or StaticColor;
            return Outcome.Applied;
        }, () => Owned = false, () => { });
    }

    [Fact]
    public async Task NightRestoresSdkBaselineAndReleasesLampArray()
    {
        var sdk = new Light("board", false);
        var lamp = new Light("he", true);
        using var rig = new LiveControlRig(bindings: [sdk.Binding, lamp.Binding]);
        using var hub = new UnifiedLiveHubClient(rig.Client, false);
        Assert.True((await hub.ExecuteAsync(new ApplyScene("night"))).Success);
        Assert.True(sdk.Owned && lamp.Owned);
        Assert.True((await hub.ExecuteAsync(new RevertScene())).Success);
        Assert.Equal([new LightsOff(), new RestoreLighting()], sdk.Calls);
        Assert.Equal([new LightsOff(), new ReleaseLighting()], lamp.Calls);
        Assert.Equal(50, rig.Values[16]);
    }

    [Fact]
    public async Task FailedBlackoutLocksLightingAndCompensatesBrightness()
    {
        var sdk = new Light("board", false) { Fail = true };
        using var rig = new LiveControlRig(bindings: [sdk.Binding]);
        using var hub = new UnifiedLiveHubClient(rig.Client, false);
        var reply = await hub.ExecuteAsync(new ApplyScene("night"));
        Assert.Equal(Outcome.ReadbackMismatch, reply.Outcome);
        Assert.Equal(50, rig.Values[16]);
        Assert.Null(reply.State.ActiveScene);
        Assert.Equal(Access.Read, (await hub.PullAsync()).Devices["board"].Capabilities[CapabilityId.Rgb].Access);
        Assert.Equal(Outcome.Locked, (await hub.ExecuteAsync(new Write("board", new StaticColor(1)))).Outcome);
        Assert.Single(sdk.Calls);
    }

    [Fact]
    public async Task ReleaseAndMaintenanceStopLampReadsAndWrites()
    {
        var lamp = new Light("he", true);
        using var rig = new LiveControlRig(bindings: [lamp.Binding]);
        using var hub = new UnifiedLiveHubClient(rig.Client, false);
        Assert.True((await hub.ExecuteAsync(new Write("he", new StaticColor(1)))).Success);
        await hub.ExecuteAsync(new SetReleased("he", true));
        Assert.False(lamp.Owned);
        int reads = lamp.Reads;
        await hub.PullAsync();
        Assert.Equal(reads, lamp.Reads);
        await hub.ExecuteAsync(new SetMaintenance(true, "vendor"));
        await hub.ExecuteAsync(new SetReleased("he", false));
        Assert.Equal(reads, lamp.Reads);
        Assert.Equal(Outcome.Locked, (await hub.ExecuteAsync(new Write("he", new LightsOff()))).Outcome);
        Assert.Single(lamp.Calls);
    }
}
