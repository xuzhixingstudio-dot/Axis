using UniHub.Adapter.PlatformSensors;

namespace UniHub.Adapter.Telemetry.Tests;

public partial class Nct6687PawnIoTests
{
    private sealed class Clock : TimeProvider, ITimer
    {
        private long now;
        private long due = long.MaxValue;
        private TimerCallback? tick;
        public Action<bool> Power = null!;

        public Nct6687FanController Open(Ports p, NctFan channel = NctFan.Cpu) =>
            new(channel, p.Reader, this, callback => { Power = callback; return this; });
        public override long GetTimestamp() => now;
        public override long TimestampFrequency => 1000;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            tick = callback;
            Change(dueTime, period);
            return this;
        }
        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            Assert.Equal(Timeout.InfiniteTimeSpan, period);
            due = dueTime == Timeout.InfiniteTimeSpan ? long.MaxValue : now + (long)dueTime.TotalMilliseconds;
            return true;
        }
        public void Advance(int ms)
        {
            now += ms;
            if (now >= due) tick!(null);
        }
        public void Dispose() => due = long.MaxValue;
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }

    [Fact]
    public void WindowsPowerSubscriptionCanBeRegisteredWithoutOpeningHardware()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var subscription = new NctPowerNotifications(_ => { });
    }

    [Fact]
    public void PumpNeedsIndependentApprovalAndFortyPercentWithNoStartupWrite()
    {
        var p = new Ports();
        var clock = new Clock();
        using var fan = clock.Open(p, NctFan.Pump);
        Assert.False(fan.SetManualPwm(60));
        fan.ApprovePump();
        foreach (int invalid in new[] { -1, 0, 39, 101 }) Assert.False(fan.SetManualPwm(invalid));
        Assert.Equal(0, p.Opens);
        Assert.True(fan.SetManualPwm(40));
        Assert.Equal(new Nct6687FanController.Baseline(0x10, 122), fan.Original);
        Assert.Equal(102, p.Bytes[0xA29]);
        Assert.Equal(0x12, p.Bytes[0xA00]);
        Assert.True(fan.SetManualPwm(80));
        Assert.Equal(204, p.Bytes[0xA29]);
        p.Bytes[0xA00] |= 4; // unrelated channel changed while we held the pump
        Assert.True(fan.RestoreBiosAuto());
        Assert.Equal(0x14, p.Bytes[0xA00]);
        Assert.False(fan.SetManualPwm(80));
        Assert.DoesNotContain(p.Writes, w => w.Register == 0xA29 && w.Value < 102);
    }

    [Fact]
    public void TimeoutIsMeasuredFromLatestHardwareSampleAndReleasesOnlyOwnedBit()
    {
        var p = new Ports();
        var clock = new Clock();
        using var fan = clock.Open(p);
        Assert.True(fan.SetManualPwm(50));
        Assert.Equal(128, p.Bytes[0xA28]);
        clock.Advance(2000);
        Assert.True(fan.Refresh());
        clock.Advance(2999);
        Assert.Equal(0x11, p.Bytes[0xA00]);
        clock.Advance(1);
        Assert.Equal(0x10, p.Bytes[0xA00]);
        Assert.Null(fan.Original);
        Assert.False(fan.Refresh());
        Assert.All(p.Writes, w => Assert.Contains(w.Register, new[] { 0xA00, 0xA01, 0xA28 }));
    }

    [Fact]
    public void SuspendAndExitRestoreWithoutAutomaticResume()
    {
        var p = new Ports();
        var clock = new Clock();
        using (var fan = clock.Open(p))
        {
            Assert.True(fan.SetManualPwm(60));
            clock.Power(true);
            Assert.Equal(0x10, p.Bytes[0xA00]);
            Assert.False(fan.SetManualPwm(50));
            clock.Power(false);
            Assert.Equal(0x10, p.Bytes[0xA00]);
            Assert.True(fan.SetManualPwm(60));
        }
        Assert.Equal(0x10, p.Bytes[0xA00]);
    }

    [Fact]
    public void RejectedManualTransactionStillReleasesIfModeBitChanged()
    {
        var p = new Ports { RejectManual = true };
        using var fan = new Clock().Open(p);
        Assert.False(fan.SetManualPwm(55));
        Assert.Equal(Access.Read, fan.Access);
        Assert.Equal(0x10, p.Bytes[0xA00]);
        Assert.Null(fan.Original);
    }

    [Fact]
    public void ReadbackMismatchLatchesReadOnlyAndRetriesFailedRelease()
    {
        var p = new Ports { Mismatch = true, FailRestore = true };
        var clock = new Clock();
        using var fan = clock.Open(p);
        Assert.False(fan.SetManualPwm(60));
        Assert.Equal(Access.Read, fan.Access);
        Assert.Equal(Health.Degraded, fan.Health);
        Assert.NotNull(fan.Original);
        Assert.Equal("0% (1/255)", fan.LastReadback);
        p.FailRestore = p.Mismatch = false;
        clock.Advance(200);
        Assert.Equal(0x10, p.Bytes[0xA00]);
        Assert.Null(fan.Original);
        Assert.False(fan.SetManualPwm(60));
    }

    [Fact]
    public void NeverTakesExistingManualControlOrRunsOnUnverifiedRevision()
    {
        var p = new Ports();
        p.Bytes[0xA00] = 0x11;
        using var fan = new Clock().Open(p);
        Assert.False(fan.SetManualPwm(60));
        Assert.True(fan.RestoreBiosAuto());
        Assert.Equal(0x11, p.Bytes[0xA00]);
        p.Id = 0xD59F;
        p.Bytes[0xA00] = 0;
        Assert.False(fan.SetManualPwm(60));
        Assert.Empty(p.Writes);
    }

    [Fact]
    public void InvalidSensorCannotRenewManualControl()
    {
        var p = new Ports();
        using var fan = new Clock().Open(p);
        Assert.True(fan.SetManualPwm(60));
        p.Bytes[0x100] = 0xFF;
        Assert.False(fan.Refresh());
        Assert.Equal(0x10, p.Bytes[0xA00]);
        Assert.Equal(Access.Read, fan.Access);
    }

    [Theory]
    [InlineData(2, 0x15E, 0xC70)]
    [InlineData(3, 0x15C, 0xC58)]
    [InlineData(4, 0x15A, 0xC40)]
    [InlineData(5, 0x158, 0xC28)]
    [InlineData(6, 0x156, 0xC10)]
    [InlineData(7, 0x154, 0xBF8)]
    [InlineData(8, 0x152, 0xBE0)]
    public void SystemFanPreservesAllSevenPointsAcrossUpdatesAndTimeout(int index, int tach, int start)
    {
        var p = new Ports();
        p.Bytes[tach] = 5;
        var clock = new Clock();
        for (int i = 0; i < 14; i++) p.Bytes[start + i] = (byte)(40 + i);
        var before = p.Bytes[start..(start + 14)];
        using var fan = clock.Open(p, (NctFan)index);
        Assert.Empty(p.Writes);
        Assert.True(fan.SetManualPwm(50, 0));
        Assert.True(fan.SetManualPwm(60, 0, true));
        for (int i = 0; i < 7; i++) Assert.Equal(153, p.Bytes[start + i * 2]);
        clock.Advance(3000);
        Assert.Equal(before, p.Bytes[start..(start + 14)]);
        Assert.False(fan.SetManualPwm(70, 3000, true));
        Assert.All(p.Writes, w => Assert.True(w.Register == 0xA01 ||
            w.Register >= start && w.Register < start + 14 && w.Register % 2 == 0));
    }

    [Fact]
    public void DisconnectedSys2AndStaleCurveCannotTakeControl()
    {
        var p = new Ports();
        var clock = new Clock();
        using (var fan = clock.Open(p, NctFan.Sys2)) Assert.False(fan.SetManualPwm(60));
        p.Bytes[0x15C] = 5;
        clock.Advance(3001);
        using var stale = clock.Open(p, NctFan.Sys2);
        Assert.False(stale.SetManualPwm(60, 0));
        Assert.Empty(p.Writes);
    }
}
