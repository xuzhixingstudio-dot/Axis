using Microsoft.Extensions.Time.Testing;
using UniHub.Core;

namespace UniHub.Core.Tests;

public abstract class HubTest : IDisposable
{
    protected readonly FakeTimeProvider Clock = new();
    protected readonly MockHubClient Client;
    protected HubEngine Sim => Client.Simulation;
    protected HubSnapshot State => Sim.Pull();
    protected HubTest() => Client = new(Clock);
    protected Device Device(string id) => State.Devices[id];
    protected T Get<T>(string id) where T : Capability => Assert.IsType<T>(Device(id).Find<T>());
    protected Reply Run(HubCommand command, Outcome expected = Outcome.Applied)
    {
        var result = Sim.Execute(command);
        Assert.Equal(expected, result.Outcome);
        return result;
    }
    protected void Put(string id, Patch patch, Outcome expected = Outcome.Applied) => Run(new Write(id, patch), expected);
    protected void Advance(int ms) => Clock.Advance(TimeSpan.FromMilliseconds(ms));
    public void Dispose() => Client.Dispose();
}

public sealed class SafetyTests : HubTest
{
    private static SetControl Sleep(bool value) => new(ControlPolicy.SleepLight, new ToggleValue(value));
    private static SetControl Level(decimal value) => new(ControlPolicy.Brightness, new NumberValue(value));

    [Fact]
    public void HostRejectsFabricatedOperationsAndWidenedSchemas()
    {
        var original = Get<DeclarativeControls>("he");
        var unknown = original.Items[0] with { OperationId = "custom.write" };
        Assert.False(ControlPolicy.Approved(unknown));
        Assert.False(ControlPolicy.Valid(new([original.Items[0], original.Items[0]])));
        Assert.False(ControlPolicy.Approved(original.Items[1] with { Range = new(0, 120, 1) }));
        Assert.False(ControlPolicy.Approved(original.Items[2] with { Options = ["solid", "arbitrary"] }));
        var device = Device("he");
        var slot = device.Capabilities[CapabilityId.DeclarativeControls] with { Value = new DeclarativeControls([unknown]) };
        var invalid = device with { Capabilities = device.Capabilities.SetItem(CapabilityId.DeclarativeControls, slot) };
        var tampered = State with { Devices = State.Devices.SetItem("he", invalid) };
        Assert.Throws<ArgumentException>(() => new HubEngine(tampered, State.Devices, Clock));
        Put("he", new SetControl("custom.write", new ToggleValue(true)), Outcome.Unapproved);
        Put("he", new SetControl(ControlPolicy.SleepLight, new NumberValue(1)), Outcome.Invalid);
        Put("he", Level(101), Outcome.Invalid);
        Put("he", Level(13), Outcome.Invalid);
        Put("mouse", new SetControl(ControlPolicy.Calibration, new NumberValue(10)), Outcome.Locked);
        Assert.Equal(original, Get<DeclarativeControls>("he"));
    }

    [Fact]
    public void SlidingBudgetsApplyToBothOperationAndDevice()
    {
        for (int i = 0; i < 3; i++) Put("he", Sleep(i % 2 == 0));
        Put("he", Sleep(false), Outcome.RateLimited);
        for (int i = 0; i < 3; i++) Put("he", Level(i * 5));
        var color = new SetControl(ControlPolicy.Accent, new ColorValue(0xFFFFFF));
        Put("he", color, Outcome.RateLimited);
        Put("mouse", new SetControl(ControlPolicy.DockLight, new ChoiceValue("always")));
        Advance(999);
        Put("he", color, Outcome.RateLimited);
        Advance(1);
        Put("he", color);
    }

    [Fact]
    public async Task FirstFailureFreezesSiblingsUntilIndependentVerification()
    {
        Put("he", Level(45));
        var prior = Get<DeclarativeControls>("he");
        Sim.FailNextReadback("he", CapabilityId.DeclarativeControls);
        Put("he", Sleep(true), Outcome.ReadbackMismatch);
        var state = await Client.PullAsync();
        var slot = state.Devices["he"].Capabilities[CapabilityId.DeclarativeControls];
        Assert.Equal(Health.Degraded, slot.Health);
        Assert.Equal(Access.Read, slot.Access);
        Put("he", Level(20), Outcome.Locked);
        Run(new RestoreBaseline(), Outcome.Partial);
        Assert.Equal(prior, Get<DeclarativeControls>("he"));
        Assert.False(Sim.VerifyControls("he", Get<DeclarativeControls>("mouse")));
        Assert.True(Sim.VerifyControls("he", prior));
        Put("he", Level(20));
    }

    [Fact]
    public async Task ConcurrentWritersCannotSlipThroughAfterFirstFault()
    {
        var original = Get<DeclarativeControls>("he");
        Sim.FailNextReadback("he", CapabilityId.DeclarativeControls);
        var calls = Enumerable.Range(0, 32).Select(i => Task.Run(() =>
            Sim.Execute(new Write("he", i % 2 == 0 ? Sleep(true) : Level(85))))).ToArray();
        var replies = await Task.WhenAll(calls);
        Assert.Single(replies, r => r.Outcome == Outcome.ReadbackMismatch);
        Assert.Equal(31, replies.Count(r => r.Outcome == Outcome.Locked));
        Assert.Equal(original, Get<DeclarativeControls>("he"));
    }

    [Fact]
    public void VcpFailureIsLocalAndBaselineCannotOverrideIt()
    {
        Put("monitor", new SetVcp(0x10, 75));
        Sim.FailNextReadback("monitor", CapabilityId.DisplayDdc, 0x10);
        Put("monitor", new SetVcp(0x10, 68), Outcome.ReadbackMismatch);
        Put("monitor", new SetVcp(0x12, 45));
        Put("monitor", new SetVcp(0x10, 60), Outcome.Locked);
        var skip = Assert.Single(Run(new RestoreBaseline(), Outcome.Partial).Skipped);
        Assert.Equal(new SetVcp(0x10, 100), skip.Change);
        var items = Get<DisplayDdc>("monitor").Items;
        Assert.Equal(75, items[0x10].Value);
        Assert.Equal(Health.Degraded, items[0x10].Health);
        Assert.Equal(Access.Read, items[0x10].Access);
        Assert.Equal(70, items[0x12].Value);
        Put("monitor", new SetVcp(0x60, 16), Outcome.Invalid);
        Put("monitor", new SetVcp(0x12, 110), Outcome.Invalid);
        Put("monitor", new SetVcp(0x14, 1), Outcome.Locked);
        Put("monitor", new SetVcp(0xD6, 1), Outcome.Locked);
    }

    [Fact]
    public void SceneUndoHonorsNewVcpLock()
    {
        Run(new ApplyScene("fps"));
        Sim.FailNextReadback("monitor", CapabilityId.DisplayDdc, 0x10);
        Put("monitor", new SetVcp(0x10, 71), Outcome.ReadbackMismatch);
        Run(new RevertScene(), Outcome.Locked);
        Assert.Equal(95, Get<DisplayDdc>("monitor").Items[0x10].Value);
        Assert.Equal(8000, Get<PollingRate>("mouse").Hz);
        Assert.Equal("fps", State.ActiveScene);
    }

    [Fact]
    public void MaintenancePreservesReleaseAndNestedVendorLocksAcrossRestore()
    {
        Put("headset", new SetBalance(25));
        Run(new SetReleased("headset", true));
        Run(new SetMaintenance(true, "sony"));
        Assert.Equal(HandleState.Maintenance, Device("monitor").Handle);
        Assert.Equal(HandleState.Maintenance, Device("pad").Handle);
        Assert.Equal(HandleState.Acquired, Device("mouse").Handle);
        Run(new SetReleased("headset", false), Outcome.Locked);
        Run(new SetMaintenance(true));
        Run(new RestoreBaseline(), Outcome.Partial);
        Run(new SetMaintenance(false));
        Assert.Equal(HandleState.Maintenance, Device("headset").Handle);
        Run(new SetMaintenance(false, "sony"));
        Assert.Equal(HandleState.Released, Device("headset").Handle);
        Run(new RestoreBaseline(), Outcome.Partial);
        Assert.Equal(25, Get<AudioBalance>("headset").GameChat);
        Assert.Equal(100, Get<DisplayDdc>("monitor").Items[0x10].Value);
        Put("headset", new SetBalance(0), Outcome.Locked);
    }

    [Fact]
    public void DisconnectBlocksManualSceneAndBaseline()
    {
        Sim.SimulateConnection("monitor", false);
        Put("monitor", new SetVcp(0x10, 30), Outcome.Disconnected);
        Run(new ApplyScene("fps"), Outcome.Disconnected);
        Assert.Equal(1000, Get<PollingRate>("mouse").Hz);
        Assert.False(State.Competitive);
        Run(new RestoreBaseline(), Outcome.Partial);
        Assert.Equal(82, Get<DisplayDdc>("monitor").Items[0x10].Value);
    }

    [Fact]
    public void FaultDuringSceneRetainsLockButDiscardsOtherWrites()
    {
        Sim.FailNextReadback("monitor", CapabilityId.DisplayDdc, 0x10);
        Run(new ApplyScene("fps"), Outcome.ReadbackMismatch);
        Assert.Null(State.ActiveScene);
        Assert.Equal(Health.Degraded, Get<DisplayDdc>("monitor").Items[0x10].Health);
        Assert.Equal("interface", Get<AudioRouting>("audio").DefaultEndpoint);
        Assert.Equal(1000, Get<PollingRate>("he").Hz);
    }

    [Fact]
    public void RealTimerChangesCadenceAndHonorsTargetedMaintenance()
    {
        long Count(string id) => Get<Telemetry>(id).Samples;
        Advance(1099);
        Assert.Equal(0, Count("system"));
        Advance(1);
        Assert.Equal(1, Count("system"));
        Run(new SetCompetitive(true));
        Assert.True(State.ThermalWatchdogActive);
        Assert.Equal(2500, State.TelemetryIntervalMs);
        Run(new SetMaintenance(true, "msi"));
        Advance(2499);
        Assert.Equal(1, Count("gpu"));
        Advance(1);
        Assert.Equal(2, Count("gpu"));
        Assert.Equal(1, Count("system"));
        Run(new SetMaintenance(false, "msi"));
        Run(new SetCompetitive(false));
        Advance(1100);
        Assert.Equal(2, Count("system"));
        Assert.True(State.ThermalWatchdogActive);
    }
}
