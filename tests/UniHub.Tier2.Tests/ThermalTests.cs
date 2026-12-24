using UniHub.Shared;
using UniHub.ThermalGuard;

namespace UniHub.Tier2.Tests;

public sealed class ThermalTests
{
    private readonly FakeTimeProvider clock = new();
    private static readonly FanChannel Fan = new("fan", "max(CPU, GPU)", 30, [new(30, 30), new(100, 100)]);
    private static readonly FanChannel Pump = new("pump", "T_SENSOR", 30, Fan.Curve) { ZeroForbidden = true };
    private static readonly Temperatures Sample = new(40, 50, 35);
    private ThermalWatchdog Create() => new([Fan, Pump], clock);

    private static void Start(ThermalWatchdog guard)
    {
        Assert.True(guard.Heartbeat(Sample));
        Assert.True(guard.TryPreviewDuty("fan", 60));
        Assert.True(guard.ApprovePumpPreview("pump"));
        Assert.True(guard.TryPreviewDuty("pump", 70));
        Assert.Equal(Access.Read, guard.Access);
    }

    private static void CheckReleased(ThermalWatchdog guard, ReleaseReason reason)
    {
        foreach (string name in new[] { "fan", "pump" })
            Assert.Equal(new ChannelState(ControlMode.HardwareAuto, LastRelease: reason), guard.Read(name));
        Assert.False(guard.TryPreviewDuty("fan", 60));
        Assert.False(guard.ApprovePumpPreview("pump"));
    }

    [Fact]
    public void InitializationPreservesHardwarePolicyAndReportsPhysicalLimit()
    {
        using var guard = Create();
        clock.Advance(TimeSpan.FromHours(1));
        Assert.True(guard.InitDoesNotOverwrite);
        Assert.Equal(ControlMode.Unchanged, guard.Read("pump").Mode);
        Assert.False(guard.TryPreviewDuty("fan", 70));
        Assert.Contains("TerminateProcess", ThermalWatchdog.PhysicalLimit);
        Assert.Contains("硬断电", ThermalWatchdog.PhysicalLimit);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TimerReleasesAllAtThreeSecondsWithoutPolling(bool competitive)
    {
        using var guard = Create();
        Start(guard);
        guard.Competitive = competitive;
        clock.Advance(TimeSpan.FromMilliseconds(2500));
        Assert.True(guard.Heartbeat(Sample));
        clock.Advance(TimeSpan.FromMilliseconds(2999));
        Assert.Equal(ControlMode.Preview, guard.Read("fan").Mode);
        Assert.False(guard.Heartbeat(new(double.NaN, 60, 35)));
        Assert.False(guard.Heartbeat(new(55, null, 35)));
        Assert.False(guard.Heartbeat(new(55, 60, double.PositiveInfinity)));
        Assert.False(guard.Heartbeat(new(55, 60, -100)));
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(1, guard.TimeoutCount);
        CheckReleased(guard, ReleaseReason.SensorTimeout);
        Assert.True(guard.Heartbeat(Sample));
        Assert.False(guard.TryPreviewDuty("pump", 60));
        Assert.Equal(ControlMode.HardwareAuto, guard.Read("fan").Mode);
    }

    [Fact]
    public void PerChannelRevertRevokesOnlyThatPumpApproval()
    {
        using var guard = Create();
        Start(guard);
        guard.RevertChannelToHardwareAuto("pump");
        Assert.Equal(ReleaseReason.Manual, guard.Read("pump").LastRelease);
        Assert.False(guard.TryPreviewDuty("pump", 80));
        Assert.Equal(60, guard.Read("fan").PreviewDuty);
    }

    [Fact]
    public void PumpHasIndependentApprovalAndHardFloor()
    {
        using var guard = new ThermalWatchdog([Pump, Pump with { Name = "pump2" }], clock);
        Assert.True(guard.Heartbeat(new(TSensor: 38)));
        Assert.False(guard.TryPreviewDuty("pump", 60));
        Assert.True(guard.ApprovePumpPreview("pump"));
        Assert.False(guard.TryPreviewDuty("pump2", 60));
        Assert.False(guard.TryPreviewDuty("pump", 0));
        Assert.False(guard.TryPreviewDuty("pump", 29));
        Assert.False(guard.TryPreviewDuty("pump", 101));
        Assert.True(guard.TryPreviewDuty("pump", 30));
        Assert.Throws<ArgumentException>(() => new ThermalWatchdog([Pump with { MinimumDuty = 0 }], clock));
    }

    [Fact]
    public void PowerAndDisposalRevokeControlAndCancelTimer()
    {
        using var guard = Create();
        Start(guard);
        guard.OnSystemPowerSuspendOrShutdown();
        clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(0, guard.TimeoutCount);
        CheckReleased(guard, ReleaseReason.Power);
        Start(guard);
        guard.Dispose();
        CheckReleased(guard, ReleaseReason.Disposed);
        Assert.Throws<ObjectDisposedException>(() => guard.Heartbeat(Sample));
    }

    [Fact]
    public void SeparateBindingsFilterSpikesAndUseSlowerCooling()
    {
        using var guard = Create();
        void Step(double cpu, int expected)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            Assert.True(guard.Heartbeat(Sample with { Cpu = cpu }));
            Assert.Equal(expected, guard.Read("fan").SuggestedDuty);
            Assert.Equal(35, guard.Read("pump").SuggestedDuty);
        }

        Step(40, 50);
        Step(95, 50);
        Step(40, 50);
        Step(80, 50);
        Step(80, 50);
        Step(80, 80);
        for (int i = 0; i < 10; i++) Step(78, 80);
        for (int i = 0; i < 8; i++) Step(60, 80);
        Step(60, 60);
    }
}
