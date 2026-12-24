using UniHub.Core;

namespace UniHub.Core.Tests;

public sealed class DeviceTests : HubTest
{
    [Fact]
    public async Task IpcExposesFifteenTypedDevicesAndOnlySafePrimitives()
    {
        IHubIpcClient ipc = Client;
        var snapshot = await ipc.PullAsync();
        Assert.Equal(15, snapshot.Devices.Count);
        Assert.Equal(4, snapshot.Scenes.Length);
        Assert.Equal(5, snapshot.Conflicts.Length);
        var controls = snapshot.Devices.Values.SelectMany(d => d.Find<DeclarativeControls>()?.Items ?? []);
        Assert.Equal(6, controls.Select(c => c.Kind).Distinct().Count());
        Assert.All(controls, c => Assert.True(ControlPolicy.Approved(c)));
        var result = await ipc.ExecuteAsync(new Write("mouse", new SetDpi([100, 101, 3200, 50000], 3)));
        Assert.True(result.Success);
        Assert.Equal(50000, Get<Dpi>("mouse").Stages[3]);
        Put("mouse", new SetDpi([100, 200, 300, 50001], 0), Outcome.Invalid);
        Put("mouse", new SetPollingRate(999), Outcome.Invalid);
        Assert.Equal(10, Get<Eq>("headset").Bands.Length);
        Assert.Equal(4, Get<Eq>("headset").Presets.Count);
    }

    [Fact]
    public void MechanicalAndMagneticShareStandardContractsOnly()
    {
        Assert.Null(Device("he").Find<Battery>());
        Assert.NotNull(Device("mechanical").Find<Battery>());
        Assert.Null(Device("mechanical").Find<RapidTrigger>());
        Put("mechanical", new DisableSocd(), Outcome.NotFound);
        foreach (var id in new[] { "he", "mechanical" })
        {
            var remap = Get<OnboardRemap>(id);
            var bindings = remap.Bindings.Add(new(1, Key.W), Key.Up).Add(new(0, Key.A), Key.Left);
            Put(id, new SetRemap(bindings, true));
            Assert.True(Get<OnboardRemap>(id).LockWin);
            Put(id, new SetRemap(bindings.Add(new(2, Key.S), Key.Down), false), Outcome.Invalid);
            Put(id, SetRemap.Defaults);
            Assert.Empty(Get<OnboardRemap>(id).Bindings);
            Put(id, new SetProfile(3));
            Put(id, new SetDebounce(4));
            Assert.NotNull(Device(id).Find<FirmwareHealth>());
        }
    }

    [Fact]
    public void DraftEditsAreLocalAndSocdCannotBeReenabledByApplyOrRestore()
    {
        var original = Get<RapidTrigger>("he");
        var draft = new TriggerDraft(original.Settings);
        var travel = new Travel(0.10m, 0.05m, 0.10m, 0, 0);
        draft.Edit(draft.Current with { Enabled = true, Zones = draft.Current.Zones.Add(Zone.Main, travel) });
        draft.Edit(draft.Current with { Keys = draft.Current.Keys.Add(Key.W, travel with { Actuation = 4 }) });
        draft.Edit(draft.Current with { Enabled = false });
        draft.Undo();
        Assert.Equal(original, Get<RapidTrigger>("he"));
        Put("he", new DisableSocd());
        Put("he", draft.Apply());
        var current = Get<RapidTrigger>("he");
        Assert.True(current.Settings.Enabled);
        Assert.Equal(4, current.Settings.For(Key.W, Zone.Main).Actuation);
        Assert.Equal(0.1m, current.Settings.For(Key.A, Zone.Main).Actuation);
        Assert.False(current.SocdEnabled);
        Put("he", new ApplyTrigger(draft.Current with { Default = travel with { Actuation = 0.11m } }), Outcome.Invalid);
        Run(new RestoreBaseline());
        Assert.False(Get<RapidTrigger>("he").SocdEnabled);
        Assert.Equal(original.Settings, Get<RapidTrigger>("he").Settings);
    }

    [Theory]
    [InlineData("he")]
    [InlineData("mechanical")]
    public void StandardRgbSupportsBlackoutAndStickyReadbackFailure(string id)
    {
        var rgb = Get<Rgb>(id);
        Put(id, new SetRgb(rgb.Colors.SetItem(Zone.Main, rgb.Palette[2]), 60));
        Assert.Equal(60, Get<Rgb>(id).Brightness);
        Put(id, new LightsOff());
        Sim.FailNextReadback(id, CapabilityId.Rgb);
        Put(id, new SetRgb(rgb.Colors, 30), Outcome.ReadbackMismatch);
        Run(new RestoreBaseline(), Outcome.Partial);
        Assert.Equal(0, Get<Rgb>(id).Brightness);
        Assert.Equal(Health.Degraded, Device(id).Capabilities[CapabilityId.Rgb].Health);
        Put(id, new LightsOff(), Outcome.Locked);
    }

    [Fact]
    public void PlatformLightingHasNamesForEveryZoneAndKeyboardsKeepDefaults()
    {
        var board = Get<Rgb>("system");
        Assert.All(board.Colors.Keys, zone => Assert.False(string.IsNullOrWhiteSpace(board.ZoneLabels[zone])));
        Assert.Contains("Mystic Light", board.ZoneLabels[Zone.Main]);
        Assert.Contains("DDR5", board.ZoneLabels[Zone.Function]);
        Assert.Empty(Get<Rgb>("mechanical").ZoneLabels);
        Assert.Empty(Get<Rgb>("he").ZoneLabels);
    }

    [Fact]
    public void TriggerDraftComparesValuesAndIgnoresNoOpEdits()
    {
        var defaults = Get<RapidTrigger>("he").Settings;
        var travel = defaults.Default with { Actuation = .2m };
        var preset = defaults with { Keys = defaults.Keys.Add(Key.W, travel), Zones = defaults.Zones.Add(Zone.Main, travel) };
        var draft = new TriggerDraft(preset);
        draft.Edit(preset with { Keys = preset.Keys.Clear().Add(Key.W, travel) });
        Assert.False(draft.CanUndo);
        draft.Edit(preset with { Zones = preset.Zones.SetItem(Zone.Main, defaults.Default) });
        Assert.True(draft.CanUndo);
        Assert.False(draft.Current.SameValues(preset));
        draft.Edit(draft.Current with { Zones = draft.Current.Zones.SetItem(Zone.Main, travel) });
        Assert.True(draft.Current.SameValues(preset));
        draft.Undo();
        Assert.False(draft.Current.SameValues(preset));
        draft.Undo();
        Assert.False(draft.CanUndo);
        Assert.True(draft.Current.SameValues(preset));
    }

    [Fact]
    public async Task SandboxTemperatureFollowsSamplesAndFreezesDuringRelease()
    {
        static decimal Temperature(HubSnapshot state) => state.Devices["system"].Find<Telemetry>()!.Metrics[0].Value;
        var initial = Temperature(await Client.PullAsync());
        Advance(1100);
        var live = Temperature(await Client.PullAsync());
        Assert.NotEqual(initial, live);
        Assert.InRange(live, initial - 1, initial + 1);
        var released = await Client.ExecuteAsync(new SetReleased("system", true));
        Assert.Equal(live, Temperature(released.State));
        Advance(5500);
        Assert.Equal(live, Temperature(await Client.PullAsync()));
    }

    [Fact]
    public void PlatformActionsDoNotUnlockHigherTiers()
    {
        Put("system", new SetPowerPlan(Plan.Performance, false));
        Assert.Equal(Plan.Performance, Get<PowerPlan>("system").Mode);
        Assert.False(Get<PowerPlan>("system").UsbSelectiveSuspend);
        Put("system", new WakeTv());
        Assert.Equal(1, Get<PlatformNetwork>("system").WakeRequests);
        Assert.Equal(10000, Get<PlatformNetwork>("system").PrimaryMbps);
        Put("system", new LightsOff(), Outcome.Locked);
        foreach (var id in new[] { "gpu", "system" })
        {
            Assert.Equal(6, Get<FanCurve>(id).RequiredGates.Length);
            Assert.Equal(Access.Read, Device(id).Capabilities[CapabilityId.FanCurve].Access);
            Assert.Equal(2, Device(id).Capabilities[CapabilityId.FanCurve].Tier);
        }
        Assert.Equal(Access.Read, Device("gpu").Capabilities[CapabilityId.GpuPowerLimit].Access);
        Assert.Equal(11, Get<Telemetry>("system").Metrics.Length);
        Assert.Equal(11, Get<Telemetry>("gpu").Metrics.Length);
    }
}
