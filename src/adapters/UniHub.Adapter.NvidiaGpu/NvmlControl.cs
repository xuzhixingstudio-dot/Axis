using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.Adapter.NvidiaGpu;

public enum ControlStatus
{
    Success, ElevationRequired, DriverError, InvalidRequest, ReadbackMismatch, SensorUnavailable,
    SensorTimeout, OverTemperature, Suspended, ReadOnly, Busy
}

public sealed record ControlResult(ControlStatus Status, string Message = "")
{
    public bool Success => Status == ControlStatus.Success;
    internal static readonly ControlResult Ok = new(ControlStatus.Success);
}

public sealed record NvmlSnapshot(NvmlPower Power, ImmutableArray<NvmlFan> Fans, AcousticTarget? Acoustic = null);

/// <summary>One owner per GPU in the daemon. Opening a session only reads the hardware.</summary>
public sealed partial class NvmlControl : IDisposable
{
    public const string PhysicalLimit = "进程被强杀、驱动卡死或硬断电时，软件无法保证归还硬件自动控制。";
    private readonly INvmlDevice device;
    private readonly Lock gate = new();
    private readonly Dictionary<uint, FanProgram> fans = [];
    private bool powerOwned, degraded, suspended, disposed;
    private uint? originalAcoustic;
    private bool Active => originalAcoustic.HasValue || powerOwned || fans.Count != 0;
    private ControlResult last = ControlResult.Ok;

    public bool HasOverrides { get { lock (gate) return Active; } }
    public bool HasManualFans { get { lock (gate) return fans.Count != 0; } }
    public NvmlSnapshot Initial { get; }
    public ControlResult LastResult { get { lock (gate) return last; } }
    public Access Access { get { lock (gate) return degraded || suspended || disposed ? Access.Read : Access.ReadWrite; } }
    public Health Health { get { lock (gate) return degraded ? Health.Degraded : Health.Healthy; } }

    public static ControlResult TryOpen(out NvmlControl? control, uint index = 0)
    {
        control = null;
        if (!OperatingSystem.IsWindows()) return new(ControlStatus.DriverError, "WindowsRequired");
        try
        {
            var gpu = new NvmlDevice(index);
            try { control = new(gpu, TimeProvider.System, true); }
            catch { gpu.Dispose(); throw; }
            return ControlResult.Ok;
        }
        catch (NvmlFailure error) { return error.Result; }
        catch (Exception e) when (e is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            return new(ControlStatus.DriverError, e.Message);
        }
    }

    internal NvmlControl(INvmlDevice device, TimeProvider clock, bool monitorPower = false)
    {
        this.device = device;
        this.clock = clock;
        Initial = Pull();
        sampler = clock.CreateTimer(Sample, null, Off, Off);
        watchdog = clock.CreateTimer(CheckDeadline, null, Off, Off);
        if (monitorPower)
        {
            notifications = new PowerNotifications(OnSystemPowerSuspendOrShutdown, OnResume);
            AppDomain.CurrentDomain.ProcessExit += Exit;
        }
    }

    private NvmlPower ReadPower()
    {
        var p = device.Power();
        if (p.Min == 0 || p.Min > p.Max || p.Milliwatts < p.Min || p.Milliwatts > p.Max ||
            p.Default < p.Min || p.Default > p.Max)
            throw new NvmlFailure(ControlStatus.DriverError, "NVML 功耗范围无效。");
        return p;
    }

    private NvmlSnapshot Pull()
    {
        if (device.MaxTemperature is 0 or > 150)
            throw new NvmlFailure(ControlStatus.DriverError, "NVML 温度保护阈值无效。");
        var power = ReadPower();
        var states = ImmutableArray.CreateBuilder<NvmlFan>();
        for (uint i = 0; i < device.FanCount; i++)
        {
            var fan = device.Fan(i);
            if (!Enum.IsDefined(fan.Policy))
                throw new NvmlFailure(ControlStatus.DriverError, "NVML 风扇策略未知。");
            states.Add(fan);
        }
        return new(power, states.ToImmutable(), ReadAcoustic());
    }

    public ControlResult Read(out NvmlSnapshot? snapshot)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            try { snapshot = Pull(); return ControlResult.Ok; }
            catch (NvmlFailure e) { snapshot = null; return e.Result; }
        }
    }

    // A plain read cannot clear a failed readback. Require an explicit, fresh verification.
    public ControlResult Revalidate()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (Active || suspended || reading) return new(ControlStatus.ReadOnly, "请先完成安全归还。");
            try
            {
                Pull();
                RequireSafe(device.Temperature());
                degraded = false;
                return last = ControlResult.Ok;
            }
            catch (NvmlFailure e) { return last = e.Result; }
        }
    }

    private AcousticTarget? ReadAcoustic()
    {
        var range = device.Acoustic();
        return range is { Min: > 0 } && range.Min <= range.Current && range.Current <= range.Max &&
            range.Max <= device.MaxTemperature ? range : null;
    }

    public ControlResult SetTemperatureTarget(int celsius)
    {
        if (Initial.Acoustic == null) return new(ControlStatus.ReadOnly, "驱动没有提供可验证的温度目标范围。");
        return Command(_ =>
        {
            var range = ReadAcoustic() ?? throw new NvmlFailure(ControlStatus.ReadOnly, "温度目标范围不可用。");
            uint target = (uint)Math.Clamp(celsius, (int)range.Min, (int)range.Max);
            if (target == range.Current) return;
            device.SetAcoustic(target);
            originalAcoustic ??= range.Current;
            VerifyAcoustic(target);
        });
    }

    private void VerifyAcoustic(uint target)
    {
        var actual = ReadAcoustic()?.Current;
        if (actual != target)
            throw new NvmlFailure(ControlStatus.ReadbackMismatch,
                $"温度目标回读失配 · 目标 {target} °C · 实际 {actual?.ToString() ?? "未知"} °C");
    }

    public ControlResult SetPowerLimit(uint milliwatts) => Command(_ =>
    {
        var p = ReadPower();
        uint value = Math.Clamp(milliwatts, p.Min, p.Max);
        if (value == p.Milliwatts) return;
        device.SetPower(value);
        powerOwned = true;
        Verify(ReadPower().Milliwatts == value);
    });

    public ControlResult SetFanSpeed(uint index, int percent) =>
        StartFan(index, new((uint)Math.Clamp(percent, 30, 100), []));

    public ControlResult SetFanCurve(uint index, ImmutableArray<FanPoint> points)
    {
        if (points.IsDefaultOrEmpty || points.Length < 2) return new(ControlStatus.InvalidRequest);
        FanPoint? previous = null;
        foreach (var p in points)
        {
            if (p is null || p.Celsius is < 0 or > 150 || p.DutyPercent is < 30 or > 100 ||
                p.Celsius <= previous?.Celsius || p.DutyPercent < previous?.DutyPercent)
                return new(ControlStatus.InvalidRequest, "曲线需升温不降速，转速为 30–100%。");
            previous = p;
        }
        return StartFan(index, new(0, points));
    }

    private ControlResult StartFan(uint index, FanProgram program)
    {
        if (index >= device.FanCount) return new(ControlStatus.InvalidRequest);
        return Command(temp =>
        {
            var current = device.Fan(index);
            if (!Enum.IsDefined(current.Policy))
                throw new NvmlFailure(ControlStatus.DriverError, "NVML 风扇策略未知。");
            WriteFan(index, program, program.Evaluate(temp, clock));
        });
    }

    private void WriteFan(uint index, FanProgram program, uint speed)
    {
        // SetFanSpeed_v2 switches to manual itself. Never enter manual before setting a safe duty.
        device.SetSpeed(index, speed);
        fans[index] = program;
        program.LastSpeed = speed;
        // Physical RPM can lag the command. Verify the policy and requested target instead.
        Verify(device.Fan(index).Policy == FanPolicy.Manual && device.Target(index) == speed);
    }

    private static void Verify(bool matched)
    {
        if (!matched) throw new NvmlFailure(ControlStatus.ReadbackMismatch, "NVML 回读失配，已停写，请复验后重试。");
    }

    public ControlResult RestoreFan(uint index)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (index >= device.FanCount) return new(ControlStatus.InvalidRequest);
            if (suspended) return new(ControlStatus.Suspended);
            generation++; // Invalidate a racing manual command even if other channels stay active.
            try { RestoreOne(index); }
            catch (NvmlFailure e) { return Fail(e.Result); }
            if (!Active) StopTimers();
            return last = ControlResult.Ok;
        }
    }

    private void RestoreOne(uint index)
    {
        try
        {
            device.DefaultFan(index);
            if (device.Fan(index).Policy == FanPolicy.Automatic)
            {
                fans.Remove(index);
                return;
            }
        }
        catch (NvmlFailure e) when (e.Result.Status == ControlStatus.DriverError)
        {
            // The default-speed operation failed. Try the independent automatic-policy API.
        }
        device.AutomaticPolicy(index);
        Verify(device.Fan(index).Policy == FanPolicy.Automatic);
        fans.Remove(index);
    }

    /// <summary>Return all channels taken by this session to NVML defaults.</summary>
    public ControlResult RestoreAll()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return last = Release();
        }
    }

    private ControlResult Fail(ControlResult error)
    {
        degraded = true;
        var release = Release();
        return last = release.Success ? error : release with { Message = error.Message + " " + release.Message };
    }

    private ControlResult Release()
    {
        StopTimers();
        ControlResult result = ControlResult.Ok;
        foreach (var index in fans.Keys.ToArray())
        {
            try { RestoreOne(index); }
            catch (NvmlFailure e) { result = e.Result; }
        }
        if (originalAcoustic is uint saved)
        {
            try
            {
                var range = ReadAcoustic();
                if (range == null || saved < range.Min || saved > range.Max)
                    throw new NvmlFailure(ControlStatus.ReadOnly, "原温度目标超出当前可验证范围。");
                if (range.Current != saved) device.SetAcoustic(saved);
                VerifyAcoustic(saved);
                originalAcoustic = null;
            }
            catch (NvmlFailure e) { result = e.Result; }
        }
        if (powerOwned)
        {
            try
            {
                var value = ReadPower().Default;
                device.SetPower(value);
                Verify(ReadPower().Milliwatts == value);
                powerOwned = false;
            }
            catch (NvmlFailure e) { result = e.Result; }
        }
        if (!result.Success)
        {
            degraded = true;
            if (!disposed) watchdog.Change(Interval, Off);
            return result with { Message = "硬件归还未确认。" + result.Message };
        }
        return result;
    }
}
