using System.Diagnostics;
using UniHub.Shared;
using Ec = UniHub.Adapter.PlatformSensors.Nct6687PawnIoReader.Ec;

namespace UniHub.Adapter.PlatformSensors;

// NCT6687DR layout (LHM Nct677X.Set6687DRControl). SYS uses seven volatile
// duty bytes. Never touch their temperature neighbours or the legacy mode bits.
internal enum NctFan { Cpu, Pump, Sys1, Sys2, Sys3, Sys4, Sys5, Sys6, Sys7 }

internal sealed class Nct6687FanController : IDisposable
{
    internal const string PhysicalLimit = "断电、强杀进程或硬件通信失败时，无法保证归还 BIOS 自动控制。";
    internal readonly record struct Baseline(byte Mode, byte Duty);
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(3);
    private readonly Lock gate = new();
    private readonly Nct6687PawnIoReader reader;
    private readonly TimeProvider clock;
    private readonly ITimer timer;
    private readonly IDisposable? notifications;
    private readonly int index;
    private readonly int mask;
    private bool approved, closing, suspended, failed, pendingFinish;
    private byte? expected;
    private byte[]? savedCurve;
    private long? sourceTime;
    private NctCurveResponse? curve;
    private int MinimumDuty => index == (int)NctFan.Pump ? 40 : 30;
    private bool SystemFan => index >= 2;
    private int CurveBase => 0xC70 - (index - 2) * 0x18;
    private ushort Point(int i) => (ushort)(CurveBase + i * 2);
    private byte[] ReadCurve(Ec ec) => Enumerable.Range(0, 7).Select(i => ec.Read(Point(i))).ToArray();
    private bool MatchesTarget(Ec ec) => SystemFan ? ReadCurve(ec).All(v => v == expected) :
        (ec.Read(0xA00) & mask) != 0 && ec.Read(Command) == expected;
    private long? lastSensor;
    private Baseline? original;

    internal string? LastReadback { get; private set; }
    private void CheckDuty(byte actual, byte target)
    {
        if (actual == target) return;
        LastReadback = $"{(actual * 100 + 127) / 255}% ({actual}/255)";
        throw new IOException("PWM mismatch");
    }

    internal Baseline? Original { get { lock (gate) return original; } }
    internal Health Health { get { lock (gate) return failed ? Health.Degraded : Health.Healthy; } }
    internal Access Access { get { lock (gate) return failed || closing || suspended || index == 1 && !approved
        ? Access.Read : Access.ReadWrite; } }


    internal Nct6687FanController(NctFan channel, Nct6687PawnIoReader reader, TimeProvider clock,
        Func<Action<bool>, IDisposable> registerPower)
    {
        if (!Enum.IsDefined(channel)) throw new ArgumentOutOfRangeException(nameof(channel));
        this.reader = reader;
        this.clock = clock;
        index = (int)channel;
        mask = 1 << index;
        timer = clock.CreateTimer(_ => CheckDeadline(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        try { notifications = registerPower(PowerChanged); }
        catch { timer.Dispose(); throw; }
        AppDomain.CurrentDomain.ProcessExit += Exit;
    }

    internal void ApprovePump()
    {
        lock (gate)
            if (index == 1 && !closing && !failed && !suspended) approved = true;
    }

    internal bool SetFanCurve(NctCurve setting) =>
        setting.ValidFor(MinimumDuty) && SetPwm(null, null, false, new(setting));

    internal bool SetManualPwm(int percent, long? sampleTime = null, bool continuing = false) =>
        percent >= MinimumDuty && percent <= 100 && SetPwm(percent, sampleTime, continuing, null);

    private bool SetPwm(int? fixedDuty, long? sampleTime, bool continuing, NctCurveResponse? response)
    {
        lock (gate)
        {
            LastReadback = null;
            if (continuing && original == null) return false;
            if (Access != Access.ReadWrite) return false;
            if (Expired()) { Restore(); return false; }
            sourceTime = sampleTime;
            try
            {
                return reader.Transaction(ec =>
                {
                    Validate(ec);
                    var current = Pull(ec);
                    if (!SystemFan && original == null && (current.Mode & mask) != 0) return false;
                    if (original != null && !MatchesTarget(ec))
                        throw new IOException("Fan ownership changed");
                    if (Expired()) throw new IOException("Stale sensor");
                    if (response != null) sourceTime = clock.GetTimestamp();
                    int percent = fixedDuty ?? response!.Read(ec, clock);
                    if (percent < MinimumDuty || percent > 100) throw new IOException("Unsafe PWM");
                    byte duty = (byte)((percent * 255 + 50) / 100);
                    RefreshSensor(ec);
                    if (expected != duty) Apply(ec, duty, current);
                    expected = duty;
                    curve = response;
                    return true;
                });
            }
            catch (Exception e) when (Nct6687PawnIoReader.Unavailable(e))
            {
                failed = true;
                Restore();
                return false;
            }
        }
    }

    // A client tick alone cannot extend the lease. Require fresh hardware samples.
    internal bool Refresh()
    {
        lock (gate)
        {
            if (original == null || Access != Access.ReadWrite) return false;
            if (curve != null) return SetPwm(null, null, true, curve);
            if (Expired()) { Restore(); return false; }
            try
            {
                return reader.Transaction(ec =>
                {
                    Validate(ec);
                    if (!MatchesTarget(ec))
                        throw new IOException("Fan ownership changed");
                    RefreshSensor(ec);
                    return true;
                });
            }
            catch (Exception e) when (Nct6687PawnIoReader.Unavailable(e))
            {
                failed = true;
                Restore();
                return false;
            }
        }
    }

    private static void Validate(Ec ec)
    {
        if (ec.ChipId != 0xD592) throw new IOException("Unverified PWM layout");
    }

    private ushort Command => (ushort)(0xA28 + index);
    private Baseline Pull(Ec ec) => new(ec.Read(0xA00),
        ec.Read((ushort)(SystemFan ? index == 8 ? 0xC93 : 0xE05 - (index - 2) : 0x160 + index)));

    private void RefreshSensor(Ec ec)
    {
        int tach = SystemFan ? 0x15E - 2 * (index - 2) : 0x140 + index * 2;
        int rpm = ec.Read((ushort)tach) << 8 | ec.Read((ushort)(tach + 1));
        if (rpm is 0 or 65535 || ec.Read(0x100) is 0 or >= 125 || Expired())
            throw new IOException("Missing or stale temperature/tachometer");
        lastSensor = sourceTime ?? clock.GetTimestamp();
        var remaining = Deadline - clock.GetElapsedTime(lastSensor.Value);
        if (remaining <= TimeSpan.Zero || remaining > Deadline) throw new IOException("Stale curve source");
        timer.Change(remaining, Timeout.InfiniteTimeSpan);
    }

    private static byte WaitForPhase(Ec ec, bool configuring)
    {
        long start = Stopwatch.GetTimestamp();
        do
        {
            byte state = ec.Read(0xCF8);
            if (configuring ? (state & 0x48) == 0x08 : (state & 0x68) == 0x60) return state;
            Thread.Sleep(1);
        } while (Stopwatch.GetElapsedTime(start).TotalMilliseconds < 100);
        throw new IOException("EC fan configuration timeout");
    }

    private void Apply(Ec ec, byte? duty, Baseline? current = null)
    {
        if ((ec.Read(0xCF8) & 0x48) != 0x40 || (ec.Read(0xA01) & 0x80) != 0)
            throw new IOException("Fan configuration busy");
        pendingFinish = true;
        try
        {
            ec.WriteFanRegister(0xA01, 0x80);
            WaitForPhase(ec, true);
            byte mode = ec.Read(0xA00);
            if (SystemFan)
            {
                if (duty.HasValue)
                {
                    if (Expired() || expected.HasValue && !MatchesTarget(ec)) throw new IOException("Stale SYS control");
                    savedCurve ??= ReadCurve(ec);
                    original ??= current;
                }
                for (int i = 0; i < 7; i++)
                    ec.WriteFanRegister(Point(i), duty ?? savedCurve![i]);
            }
            else if (duty.HasValue)
            {
                if (((mode & mask) != 0) != expected.HasValue || Expired())
                    throw new IOException("Unexpected manual mode");
                ec.WriteFanRegister(Command, duty.Value);
                CheckDuty(ec.Read(Command), duty.Value);
                original ??= current;
                ec.WriteFanRegister(0xA00, (byte)(mode | mask));
            }
            else
            {
                // Return only our bit to firmware. Never write a stale PWM over Smart Fan.
                ec.WriteFanRegister(0xA00, (byte)(mode & ~mask));
            }
        }
        finally { Finish(ec); }
        if (SystemFan)
        {
            var actual = ReadCurve(ec);
            if (duty.HasValue)
            {
                foreach (var value in actual) CheckDuty(value, duty.Value);
            }
            else if (!actual.SequenceEqual(savedCurve!))
                throw new IOException("SYS curve readback mismatch");
            return;
        }
        bool manual = (ec.Read(0xA00) & mask) != 0;
        if (duty.HasValue) CheckDuty(ec.Read(Command), duty.Value);
        if (manual != duty.HasValue)
        {
            if (duty.HasValue) LastReadback = "硬件自动";
            throw new IOException("Fan readback mismatch");
        }
    }

    private void Finish(Ec ec)
    {
        ec.WriteFanRegister(0xA01, 0x40);
        byte state = WaitForPhase(ec, false);
        pendingFinish = false;
        // An invalid request is complete. Do not wait on it forever before returning to auto.
        if ((state & 0x10) != 0) throw new IOException("EC rejected fan configuration");
    }

    private bool Expired() => lastSensor is long start && clock.GetElapsedTime(start) >= Deadline;

    private void CheckDeadline()
    {
        lock (gate)
        {
            if (original == null && !pendingFinish) return;
            var remaining = lastSensor is long start ? Deadline - clock.GetElapsedTime(start) : TimeSpan.Zero;
            if (remaining > TimeSpan.Zero)
            {
                timer.Change(TimeSpan.FromMilliseconds(Math.Ceiling(remaining.TotalMilliseconds)), Timeout.InfiniteTimeSpan);
                return;
            }
            if (!Restore() || !closing) return;
        }
        Dispose();
    }

    internal bool RestoreBiosAuto() { lock (gate) return Restore(); }

    private bool Restore()
    {
        approved = false;
        curve = null;
        lastSensor = null;
        if (original == null && !pendingFinish) return true;
        try
        {
            reader.Transaction(ec =>
            {
                Validate(ec);
                if (pendingFinish)
                {
                    if ((ec.Read(0xCF8) & 0x48) == 0x08) Finish(ec);
                    else { WaitForPhase(ec, false); pendingFinish = false; }
                }
                if (original != null && (SystemFan || (ec.Read(0xA00) & mask) != 0)) Apply(ec, null);
                return true;
            });
            savedCurve = null;
            sourceTime = null;
            original = null;
            expected = null;
            timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            return true;
        }
        catch (Exception e) when (Nct6687PawnIoReader.Unavailable(e))
        {
            failed = true;
            timer.Change(TimeSpan.FromMilliseconds(200), Timeout.InfiniteTimeSpan);
            return false;
        }
    }

    private void PowerChanged(bool suspend)
    {
        lock (gate)
        {
            suspended = suspend;
            if (suspend) Restore();
        }
    }

    private void Exit(object? sender, EventArgs args) => Dispose();

    public void Dispose()
    {
        lock (gate)
        {
            closing = true;
            if (!Restore()) return; // Keep retrying and retain exit protection.
            timer.Dispose();
            AppDomain.CurrentDomain.ProcessExit -= Exit;
        }
        notifications?.Dispose();
    }
}
