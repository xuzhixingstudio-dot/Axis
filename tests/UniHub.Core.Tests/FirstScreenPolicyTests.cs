using System.Collections.Immutable;
using UniHub.UI;

namespace UniHub.Core.Tests;

[Collection("UI language")]
public sealed class FirstScreenPolicyTests
{
    static Device With(string id, DeviceCategory kind, Capability cap, Access access = Access.ReadWrite) =>
        new(id, "vendor", kind, "label", id, ImmutableDictionary<CapabilityId, Slot>.Empty.Add(cap.Id, new(cap, access)));

    static HubSnapshot Live(params Device[] devices) => new(devices.ToImmutableDictionary(d => d.Id),
        [], [], null, null, false, false, []) { Live = new([]) { Unified = true, DaemonConnected = true } };

    static Device Mouse => With("mouse", DeviceCategory.Pointer, new Dpi([800], 0, new(100, 10000, 50)));
    static Device Sensor => With("sensor", DeviceCategory.System, new Telemetry("test", [new("cpu.tctl", "CPU", 45, "°C", 0)]), Access.Read);
    static Device Hid => With("protocol/046D:C547", DeviceCategory.Pointer, new HidSummary([]), Access.Read)
        with { Model = "hidpp2 · 046D:C547" };
    static Device Monitor(Access access = Access.ReadWrite, Health health = Health.Healthy) =>
        With("screen", DeviceCategory.Display, new DisplayDdc(ImmutableDictionary<byte, Vcp>.Empty.Add(DisplayMenu.Brightness,
            new(DisplayMenu.Brightness, "brightness", 50, new(0, 100, 1), access, health))));
    static Device Audio => With("sound", DeviceCategory.Session, new AudioRouting(
        ImmutableDictionary<string, Endpoint>.Empty.Add("speaker", new("speaker", "Speakers", 40, false)), "speaker", false));

    [Fact]
    public void TelemetryOnlyGraphicsUsesReportedUnitsAndHasNoThermalConsole()
    {
        var gpu = With("integrated", DeviceCategory.Gpu, new Telemetry("test",
            [new("temperature", "GPU", 42, "°C", 1), new("powerPercent", "Power", 10, "%", 0)]), Access.Read);
        Assert.True(UiPolicy.TelemetryOnlyGpu(gpu));
        Assert.Equal(42, UiPolicy.Temperature(gpu)!.Value);
        Assert.Equal("10 %", UiPolicy.TelemetryText(UiPolicy.PowerReading(gpu)!));
        Assert.False(FirstScreenPolicy.CanAdjust(Live(gpu), gpu, CapabilityId.Telemetry));
        var fanOnly = With("integrated", DeviceCategory.Gpu, new Telemetry("test",
            [new("fanRpm", "Fan", 1250, "RPM", 0)]), Access.Read);
        Assert.Null(UiPolicy.PowerReading(fanOnly));
        Assert.Null(UiPolicy.Temperature(fanOnly));
    }

    [Fact]
    public void GraphicsWithPowerControlKeepsBoardWattsAndThermalConsole()
    {
        var gpu = With("discrete", DeviceCategory.Gpu, new Telemetry("test",
            [new("core", "GPU", 33, "°C", 0), new("board", "Power", 27, "W", 0)]), Access.Read);
        var limit = new GpuPowerLimit(500, new(400, 600, 1));
        gpu = gpu with { Capabilities = gpu.Capabilities.Add(limit.Id, new(limit, Access.ReadWrite)) };
        Assert.False(UiPolicy.TelemetryOnlyGpu(gpu));
        Assert.Equal(33, UiPolicy.Temperature(gpu)!.Value);
        Assert.Equal("27 W", UiPolicy.TelemetryText(UiPolicy.PowerReading(gpu)!));
    }

    [Fact]
    public void AdjustableMouseFirstThenMonitorThenReadings()
    {
        var live = Live(Sensor, Monitor(), Hid, Mouse);
        Assert.Equal("mouse", FirstScreenPolicy.Select(live));
        Assert.Equal(["mouse", "screen", "sensor"], FirstScreenPolicy.Create(live).Primary.Select(d => d.Id));
    }

    [Fact]
    public void MonitorAndSystemAudioWithoutAnyMouse()
    {
        var live = Live(Audio, Monitor());
        Assert.Equal("screen", FirstScreenPolicy.Select(live));
        Assert.Equal("screen", Assert.Single(FirstScreenPolicy.Create(live).Primary).Id);
        Assert.True(FirstScreenPolicy.CanAdjust(live, Audio, CapabilityId.AudioRouting));
    }

    [Fact]
    public void SessionIsNeverADeviceCard()
    {
        var live = Live(Audio);
        Assert.Empty(FirstScreenPolicy.Select(live, Audio.Id));
        Assert.Empty(FirstScreenPolicy.Create(live).Primary);
    }

    [Theory]
    [InlineData(false, null, false)]
    [InlineData(true, null, false)]
    [InlineData(true, " ", false)]
    [InlineData(false, "192.0.2.1", false)]
    [InlineData(true, "192.0.2.1", true)]
    public void TvNeedsAConnectionAndConfiguration(bool connected, string? ip, bool pair)
    {
        var tv = With("tv", DeviceCategory.Display, new DisplayNetworkControl("Unavailable", pair, null) { Ip = ip })
            with { Connected = connected, Model = "LG OLED TV · webOS" };
        var live = Live(tv);
        var screen = FirstScreenPolicy.Create(live);
        Assert.True(screen.AddTv);
        Assert.Empty(screen.Primary);
        Assert.Empty(screen.Other);
        Assert.Empty(screen.Discovered);
        Assert.Empty(FirstScreenPolicy.Select(live, tv.Id));
    }

    [Fact]
    public void ConfiguredTelevisionRemainsUsable()
    {
        var tv = With("screen-1", DeviceCategory.Display, new DisplayNetworkControl("Active", false, 1) { Ip = "192.0.2.1" });
        Assert.Equal(tv.Id, FirstScreenPolicy.Select(Live(tv)));
        Assert.False(FirstScreenPolicy.HiddenTv(Live(tv), tv));
    }

    [Fact]
    public void AStatusStringCannotSubstituteForLiveConfiguration()
    {
        var tv = With("tv", DeviceCategory.Display, new DisplayNetworkControl("Active", false, 1));
        Assert.Empty(FirstScreenPolicy.Select(Live(tv)));
    }

    [Fact]
    public async Task SimulatedTvHasNoNetworkAddressButReportsItsCurrentInput()
    {
        using var client = new MockHubClient();
        var snapshot = await client.PullAsync();
        Assert.Contains(FirstScreenPolicy.Create(snapshot).Primary, d => d.Id == "tv");
    }

    [Fact]
    public void ProtocolOnlyGoesInDiscoveryWithoutDpiOrTechnicalName()
    {
        var live = Live(Hid);
        var screen = FirstScreenPolicy.Create(live);
        Assert.Empty(FirstScreenPolicy.Select(live, Hid.Id));
        Assert.Empty(screen.Primary);
        Assert.Equal(Loc.DiscoveryHint.Text, FirstScreenPolicy.Readiness(live, false, false, false));
        Assert.Equal(Loc.Mouse.Text, FirstScreenPolicy.Name(Assert.Single(screen.Discovered)));
    }

    [Fact]
    public void EmptyInventoryHasNeitherGhostCardNorTv()
    {
        var live = Live();
        var screen = FirstScreenPolicy.Create(live);
        Assert.Empty(FirstScreenPolicy.Select(live));
        Assert.Empty(screen.Primary);
        Assert.Empty(screen.Discovered);
        Assert.Empty(screen.Other);
        Assert.False(screen.AddTv);
    }

    [Fact]
    public void DisplayNameUsesFriendlyNameAndIgnoresBlankOverrides()
    {
        Assert.Equal("Office mouse", FirstScreenPolicy.Name(Hid with { FriendlyName = " Office mouse " }));
        Assert.Equal(Mouse.Model, FirstScreenPolicy.Name(Mouse with { FriendlyName = "  " }));
        var previous = Loc.Current;
        try
        {
            Loc.Entry[] builtIn = [new("Logitech 外设", "Logitech peripheral"), new("VIA 键盘", "VIA Keyboard"),
                new("USB 键盘", "USB Keyboard"), new("USB 鼠标", "USB Mouse"), new("USB 音频设备", "USB audio device"),
                new("灯光控制器", "Lighting controller"), new("USB 外设", "USB peripheral"), new("添加网络电视", "Add a network TV"),
                new("网络电视 · 未配置", "Network TV · Not set up"), new("网络电视 · 待配对", "Network TV · Pairing pending"),
                new("LG webOS 电视", "LG webOS TV")];
            foreach (var language in new[] { Language.Zh, Language.En })
            {
                Loc.Select(new(language));
                foreach (var name in builtIn)
                    Assert.Equal(name.Text, FirstScreenPolicy.Name(Hid with { FriendlyName = name.Zh }));
                Assert.Equal("Studio USB 鼠标", FirstScreenPolicy.Name(Hid with { FriendlyName = "Studio USB 鼠标" }));
            }
        }
        finally { Loc.Select(new(previous)); }
    }

    [Fact]
    public void GroupedReceiverCannotDisplaceAWorkingDevice()
    {
        var live = Live(Hid with { PhysicalGroupKey = "x" }, Mouse with { PhysicalGroupKey = "x" },
            Sensor with { PhysicalGroupKey = "x" });
        var screen = FirstScreenPolicy.Create(live);
        Assert.Equal(Mouse.Id, Assert.Single(screen.Primary).Id);
        Assert.Empty(screen.Discovered);
        Assert.Equal(Sensor.Id, Assert.Single(screen.Other).Id);
    }

    [Fact]
    public void EqualModelNumbersDoNotCollapseDistinctDevices()
    {
        var one = Mouse with { Id = "a", PhysicalGroupKey = " " };
        var two = Mouse with { Id = "Z" };
        Assert.Equal(["Z", "a"], FirstScreenPolicy.Create(Live(one, two)).Primary.Select(d => d.Id));
        Assert.Equal("Z", FirstScreenPolicy.Select(Live(two, one)));
    }

    [Fact]
    public void ExplicitSelectionOfAnAvailableDeviceIsPreserved() =>
        Assert.Equal("sensor", FirstScreenPolicy.Select(Live(Sensor, Mouse), "sensor"));

    [Theory]
    [InlineData(false, HandleState.Acquired)]
    [InlineData(true, HandleState.Maintenance)]
    [InlineData(true, HandleState.Released)]
    public void UnavailableDevicesAreReachableForRecoveryButNotSelected(bool connected, HandleState handle)
    {
        var d = Mouse with { Connected = connected, Handle = handle };
        var live = Live(d, Sensor);
        Assert.Equal("sensor", FirstScreenPolicy.Select(live));
        Assert.Equal(d, Assert.Single(FirstScreenPolicy.Create(live).Other));
    }

    [Fact]
    public void HeadsetReceiverWithoutRadioDoesNotOutrankAReading()
    {
        var receiver = With("headset", DeviceCategory.Audio, new Battery(90, false)) with { HeadsetConnected = false };
        Assert.Equal("sensor", FirstScreenPolicy.Select(Live(receiver, Sensor)));
    }

    [Fact]
    public void StaleServiceDataDoesNotSuppressLocalBrightness()
    {
        var live = Live(Sensor, Monitor()) with { Live = new([]) { Unified = true, StaleSince = DateTimeOffset.UnixEpoch } };
        Assert.Equal("screen", Assert.Single(FirstScreenPolicy.Create(live).Primary).Id);
    }

    [Fact]
    public void ReadOnlyMonitorItemCannotBeAdvertisedAsAdjustable()
    {
        var display = Monitor(Access.Read);
        var live = Live(display);
        Assert.True(display.CanControlNow);
        Assert.False(FirstScreenPolicy.CanAdjust(live, display, CapabilityId.DisplayDdc));
        Assert.Equal(display.Id, FirstScreenPolicy.Select(live));
    }

    [Fact]
    public void ADegradedDisplayValueAloneDoesNotCountAsFresh() =>
        Assert.Empty(FirstScreenPolicy.Create(Live(Monitor(health: Health.Degraded))).Primary);

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void InvalidDpiStageNeverBecomesAnAdjustableCard(int active)
    {
        var mouse = With("pointer", DeviceCategory.Pointer, new Dpi([800], active, new(100, 10000, 50)));
        Assert.Empty(FirstScreenPolicy.Create(Live(mouse)).Primary);
    }

    [Fact]
    public void EmptyTelemetryIsNotAReading() =>
        Assert.Empty(FirstScreenPolicy.Create(Live(With("board", DeviceCategory.System, new Telemetry("", []), Access.Read))).Primary);

    [Fact]
    public void LockedTierDoesNotOutrankUsableBrightness()
    {
        var mouse = Mouse with { Capabilities = Mouse.Capabilities.ToImmutableDictionary(p => p.Key, p => p.Value with { Tier = 2 }) };
        Assert.Equal("screen", FirstScreenPolicy.Select(Live(mouse, Monitor())));
    }

    [Fact]
    public void ReadOnlyModeOverridesCapabilities()
    {
        var live = Live(Mouse) with { Live = new([]) { ReadOnly = true } };
        Assert.False(FirstScreenPolicy.CanAdjust(live, Mouse, CapabilityId.Dpi));
        Assert.Equal(Loc.ViewingOnly.Text, FirstScreenPolicy.Readiness(live, true, true, false));
        Assert.Equal(Loc.ViewingOnly.Text, FirstScreenPolicy.Readiness(Live(), true, true, true));
    }

    [Fact]
    public void MaintenanceOverridesUsableControls()
    {
        var live = Live(Mouse) with { GlobalMaintenance = true };
        Assert.False(FirstScreenPolicy.CanAdjust(live, Mouse, CapabilityId.Dpi));
        Assert.Equal(Loc.AllDevicesUnderMaintenance.Text, FirstScreenPolicy.Readiness(live, true, true, false));
        Assert.False(FirstScreenPolicy.CanAdjust(live with { GlobalMaintenance = false, MaintenanceVendors = ["vendor"] }, Mouse, CapabilityId.Dpi));
    }

    [Fact]
    public void SimulationNeverClaimsHardwareReady() =>
        Assert.Equal(Loc.TrySimulation.Text, FirstScreenPolicy.Readiness(Live(Mouse) with { Live = null }, true, true, false));

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void ReadyLineReflectsOnlyUsableShortcutsEvenWithoutOptionalSensors(bool volume, bool brightness)
    {
        var live = Live(Audio, Monitor()) with { Live = new(["PawnIoNotRunning"]) { Unified = true } };
        string status = FirstScreenPolicy.Readiness(live, volume, brightness, false);
        Assert.Equal(volume, status.Contains(Loc.Volume.Text, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(brightness, status.Contains(Loc.DesktopBrightnessLabel.Text, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("Pawn", status);
        Assert.DoesNotContain("\n", status);
    }
}
