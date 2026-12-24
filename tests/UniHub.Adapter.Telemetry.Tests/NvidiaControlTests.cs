using System.Text.Json;
using UniHub.Adapter.NvidiaGpu;

namespace UniHub.Adapter.Telemetry.Tests;

public sealed class NvidiaControlTests
{
    private readonly Clock clock = new();
    private readonly Device gpu = new();

    [Fact]
    public void OpenAndDisposeLeaveExistingPolicyAndLimitAlone()
    {
        gpu.PowerState = gpu.PowerState with { Milliwatts = 490000 };
        gpu.Fans[2] = new(47, FanPolicy.Manual);
        using (var session = new NvmlControl(gpu, clock))
        {
            Assert.Equal(490000u, session.Initial.Power.Milliwatts);
            Assert.Equal(3, session.Initial.Fans.Length);
            Assert.Equal(new NvmlFan(47, FanPolicy.Manual), session.Initial.Fans[2]);
            Assert.True(session.Read(out _).Success);
            clock.Advance(10000);
        }
        Assert.Empty(gpu.Writes);
        Assert.True(gpu.Closed);
    }

    [Theory]
    [InlineData(1u, 400000u)]
    [InlineData(500123u, 500123u)]
    [InlineData(uint.MaxValue, 600000u)]
    public void PowerIsClampedInMilliwattsAndRestored(uint request, uint expected)
    {
        gpu.PowerState = gpu.PowerState with { Milliwatts = 550000 };
        using var session = new NvmlControl(gpu, clock);
        Assert.True(session.SetPowerLimit(request).Success);
        Assert.Equal(expected, gpu.PowerState.Milliwatts);
        Assert.True(session.RestoreAll().Success);
        Assert.Equal(600000u, gpu.PowerState.Milliwatts);
    }

    [Fact]
    public void RechecksActualLimitsBeforeEveryWrite()
    {
        using var session = new NvmlControl(gpu, clock);
        gpu.PowerState = new(490000, 360000, 510000, 500000);
        Assert.True(session.SetPowerLimit(520000).Success);
        Assert.Equal(510000u, gpu.PowerState.Milliwatts);
        gpu.PowerState = gpu.PowerState with { Min = 530000 };
        Assert.False(session.SetPowerLimit(600000).Success);
        Assert.Single(gpu.Writes);
    }

    [Fact]
    public void FanFloorAndCeilingArePerChannelAndDefaultsPermitZeroRpm()
    {
        using var session = new NvmlControl(gpu, clock);
        Assert.False(session.SetFanSpeed(3, 50).Success);
        Assert.True(session.SetFanSpeed(0, 0).Success);
        Assert.True(session.SetFanSpeed(2, 150).Success);
        Assert.Equal([30u, 0u, 100u], gpu.Fans.Select(f => f.Percent));
        Assert.True(session.RestoreFan(0).Success);
        Assert.Equal(FanPolicy.Manual, gpu.Fans[2].Policy);
        gpu.NeedsPolicy = true;
        Assert.True(session.RestoreAll().Success);
        Assert.All(gpu.Fans, f => Assert.Equal(new NvmlFan(0, FanPolicy.Automatic), f));
        Assert.Equal(["0=30", "2=100", "default0", "default2", "auto2"], gpu.Writes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LastValidSampleArmsThreeSecondsForPowerAndFans(bool throwOnRead)
    {
        using var session = new NvmlControl(gpu, clock);
        Assert.True(session.SetPowerLimit(450000).Success);
        Assert.True(session.SetFanSpeed(1, 55).Success);
        clock.Advance(1000);
        gpu.InvalidSensor = throwOnRead;
        gpu.Temp = uint.MaxValue;
        clock.Advance(2999);
        Assert.Equal(FanPolicy.Manual, gpu.Fans[1].Policy);
        clock.Advance(1);
        Assert.Equal(ControlStatus.SensorTimeout, session.LastResult.Status);
        Assert.Equal(FanPolicy.Automatic, gpu.Fans[1].Policy);
        Assert.Equal(600000u, gpu.PowerState.Milliwatts);
        Assert.Equal(Access.Read, session.Access);
    }

    [Fact]
    public async Task StalledTemperatureReadDoesNotHoldReleaseLockOrReplayCurve()
    {
        using var session = new NvmlControl(gpu, clock);
        Assert.True(session.SetFanCurve(0, [new(40, 30), new(80, 100)]).Success);
        using var entered = new ManualResetEventSlim();
        using var resume = new ManualResetEventSlim();
        gpu.OnRead = () => { entered.Set(); resume.Wait(TimeSpan.FromSeconds(5)); };
        var pending = Task.Run(() => clock.Advance(500));
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(3)));
            clock.Advance(2500);
            Assert.Equal(FanPolicy.Automatic, gpu.Fans[0].Policy);
            session.Dispose();
            Assert.False(gpu.Closed);
        }
        finally { resume.Set(); await pending; }
        Assert.True(gpu.Closed);
        Assert.Equal("default0", gpu.Writes.Last());
    }

    [Fact]
    public void InvalidOrHotFirstSamplePreventsControlAndOverheatReleasesImmediately()
    {
        using var session = new NvmlControl(gpu, clock);
        gpu.Temp = 0;
        Assert.Equal(ControlStatus.SensorUnavailable, session.SetFanSpeed(0, 31).Status);
        Assert.Empty(gpu.Writes);
        gpu.Temp = 60;
        Assert.True(session.SetFanSpeed(0, 31).Success);
        gpu.Temp = gpu.MaxTemperature;
        clock.Advance(500);
        Assert.Equal(ControlStatus.OverTemperature, session.LastResult.Status);
        Assert.Equal(FanPolicy.Automatic, gpu.Fans[0].Policy);
    }

    [Fact]
    public void CurveInterpolatesRisesImmediatelyAndDampsCooling()
    {
        using var session = new NvmlControl(gpu, clock);
        Assert.False(session.SetFanCurve(1, [new(40, 35), new(40, 50)]).Success);
        Assert.False(session.SetFanCurve(1, [new(40, 20), new(60, 50)]).Success);
        gpu.Temp = 50;
        Assert.True(session.SetFanCurve(1, [new(40, 30), new(60, 70), new(80, 100)]).Success);
        Assert.Equal(50u, gpu.Fans[1].Percent);
        gpu.Temp = 70;
        clock.Advance(500);
        Assert.Equal(85u, gpu.Fans[1].Percent);
        gpu.Temp = 68;
        clock.Advance(9000);
        Assert.Equal(2, gpu.Writes.Count);
        gpu.Temp = 60;
        clock.Advance(8499);
        Assert.Equal(85u, gpu.Fans[1].Percent);
        clock.Advance(1);
        Assert.Equal(70u, gpu.Fans[1].Percent);
    }

    [Fact]
    public void SuspendAndDisposeReleaseOnlyOwnedChannelsWithoutReplay()
    {
        gpu.Fans[0] = new(40, FanPolicy.Manual);
        var session = new NvmlControl(gpu, clock);
        Assert.True(session.SetFanSpeed(1, 60).Success);
        session.OnSystemPowerSuspendOrShutdown();
        Assert.Equal(FanPolicy.Automatic, gpu.Fans[1].Policy);
        Assert.Equal(ControlStatus.Suspended, session.SetFanSpeed(1, 80).Status);
        session.OnResume();
        clock.Advance(5000);
        Assert.True(session.SetFanSpeed(2, 70).Success);
        session.Dispose();
        session.Dispose();
        Assert.Equal(["1=60", "default1", "2=70", "default2"], gpu.Writes);
        Assert.Equal(FanPolicy.Manual, gpu.Fans[0].Policy);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PermissionDeniedReportsDaemonAndNeverEntersManual(bool power)
    {
        using var session = new NvmlControl(gpu, clock);
        gpu.Deny = true;
        var result = power ? session.SetPowerLimit(510000) : session.SetFanSpeed(1, 55);
        Assert.Equal(ControlStatus.ElevationRequired, result.Status);
        Assert.Contains("UniHub.Daemon", result.Message);
        Assert.Equal(Access.Read, session.Access);
        Assert.Empty(gpu.Writes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadbackFailureReleasesLocksAndAllowsExplicitRetry(bool power)
    {
        using var session = new NvmlControl(gpu, clock);
        gpu.Mismatch = true;
        ControlResult Apply() => power ? session.SetPowerLimit(410000) : session.SetFanSpeed(1, 55);
        Assert.Equal(ControlStatus.ReadbackMismatch, Apply().Status);
        Assert.Equal(FanPolicy.Automatic, gpu.Fans[1].Policy);
        Assert.Equal(600000u, gpu.PowerState.Milliwatts);
        Assert.Equal(Health.Degraded, session.Health);
        Assert.True(session.Read(out _).Success);
        Assert.Equal(Access.Read, session.Access);
        Assert.Equal(ControlStatus.ReadOnly, Apply().Status);
        gpu.Mismatch = false;
        Assert.True(session.Revalidate().Success);
        Assert.True(Apply().Success);
    }

    [Fact]
    public void FrequentPowerCommandsCannotPostponeCurveSampling()
    {
        using var session = new NvmlControl(gpu, clock);
        Assert.True(session.SetFanCurve(0, [new(40, 30), new(80, 100)]).Success);
        gpu.Temp = 80;
        for (var i = 0; i < 5; i++)
        {
            clock.Advance(100);
            Assert.True(session.SetPowerLimit(500000).Success);
        }
        Assert.Equal(100u, gpu.Fans[0].Percent);
    }

    [Fact]
    public void LateCommandCannotTakeBackAnExplicitlyReleasedFan()
    {
        using var session = new NvmlControl(gpu, clock);
        Assert.True(session.SetFanSpeed(1, 55).Success);
        Assert.True(session.SetFanSpeed(0, 45).Success);
        gpu.OnRead = () => Assert.True(session.RestoreFan(0).Success);
        Assert.False(session.SetFanSpeed(0, 60).Success);
        Assert.Equal(FanPolicy.Automatic, gpu.Fans[0].Policy);
        Assert.Equal(FanPolicy.Manual, gpu.Fans[1].Policy);
    }

    [Fact]
    public void FailedDefaultOnExitUsesExplicitAutomaticPolicy()
    {
        var session = new NvmlControl(gpu, clock);
        Assert.True(session.SetFanSpeed(1, 55).Success);
        gpu.FailFirstDefault = true;
        session.Dispose();
        Assert.Equal(["1=55", "default1", "auto1"], gpu.Writes);
        Assert.Equal(FanPolicy.Automatic, gpu.Fans[1].Policy);
    }

    [Fact]
    public void FailedReleaseDoesNotSkipOtherFansAndRetriesUntilConfirmed()
    {
        using var session = new NvmlControl(gpu, clock);
        Assert.True(session.SetFanSpeed(0, 50).Success);
        Assert.True(session.SetFanSpeed(1, 60).Success);
        gpu.FailFirstDefault = true;
        gpu.FailFirstPolicy = true;
        Assert.False(session.RestoreAll().Success);
        Assert.Equal(FanPolicy.Automatic, gpu.Fans[1].Policy);
        Assert.False(session.Revalidate().Success);
        clock.Advance(500);
        Assert.Equal(FanPolicy.Automatic, gpu.Fans[0].Policy);
        Assert.Equal(Access.Read, session.Access);
    }

    private sealed class Device : INvmlDevice
    {
        private static readonly NvmlSnapshot Fixture = JsonSerializer.Deserialize<NvmlSnapshot>(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "rtx5090d-control.json")))!;
        public readonly List<string> Writes = [];
        public readonly NvmlFan[] Fans = Fixture.Fans.ToArray();
        public NvmlPower PowerState = Fixture.Power;
        public bool Closed, InvalidSensor, Deny, NeedsPolicy, Mismatch, FailFirstDefault, FailFirstPolicy;
        public Action? OnRead;
        public uint Temp = 44;
        public uint FanCount => (uint)Fans.Length;
        public uint MaxTemperature => 90;
        public uint Temperature()
        {
            OnRead?.Invoke();
            NvmlFailure.Check(InvalidSensor ? 999 : 0);
            return Temp;
        }
        public NvmlPower Power() => PowerState;
        public NvmlFan Fan(uint index) => Fans[index];
        public uint Target(uint index) => Mismatch ? 0 : Fans[index].Percent;
        public void SetPower(uint value)
        {
            NvmlFailure.Check(Deny ? 4 : 0);
            Writes.Add($"power={value}");
            PowerState = PowerState with { Milliwatts = Mismatch && value != PowerState.Default ? value + 1 : value };
        }
        public void SetSpeed(uint index, uint percent)
        {
            NvmlFailure.Check(Deny ? 4 : 0);
            Writes.Add($"{index}={percent}");
            Fans[index] = new(percent, FanPolicy.Manual);
        }
        public void DefaultFan(uint index)
        {
            Writes.Add($"default{index}");
            if (FailFirstDefault) { FailFirstDefault = false; NvmlFailure.Check(999); }
            if (!NeedsPolicy) Fans[index] = new(0, FanPolicy.Automatic);
        }
        public void AutomaticPolicy(uint index)
        {
            Writes.Add($"auto{index}");
            if (FailFirstPolicy) { FailFirstPolicy = false; NvmlFailure.Check(999); }
            Fans[index] = new(0, FanPolicy.Automatic);
        }
        public void Dispose() => Closed = true;
    }

    private sealed class Clock : TimeProvider
    {
        private readonly List<Timer> timers = [];
        private long now;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => now;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new Timer(this, callback, state);
            timers.Add(timer);
            timer.Change(dueTime, period);
            return timer;
        }

        public void Advance(long milliseconds)
        {
            long end = now + milliseconds;
            while (timers.MinBy(t => t.Due) is { } next && next.Due <= end)
            {
                now = next.Due;
                next.Fire();
            }
            now = Math.Max(now, end);
        }

        private sealed class Timer(Clock clock, TimerCallback callback, object? state) : ITimer
        {
            public long Due { get; private set; }
            private TimeSpan period;
            public bool Change(TimeSpan delay, TimeSpan repeat)
            {
                Due = delay < TimeSpan.Zero ? long.MaxValue : clock.now + (long)delay.TotalMilliseconds;
                period = repeat;
                return true;
            }
            public void Fire() { Change(period, period); callback(state); }
            public void Dispose() => Due = long.MaxValue;
            public ValueTask DisposeAsync() { Dispose(); return default; }
        }
    }
}
