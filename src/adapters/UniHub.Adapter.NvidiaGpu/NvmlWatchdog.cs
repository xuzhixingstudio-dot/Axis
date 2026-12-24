using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.Adapter.NvidiaGpu;

public sealed partial class NvmlControl
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan Off = Timeout.InfiniteTimeSpan;
    private readonly TimeProvider clock;
    private readonly ITimer sampler, watchdog;
    private readonly PowerNotifications? notifications;
    private long? heartbeat;
    private long generation;
    private bool reading;

    private void RequireSafe(uint temp)
    {
        if (temp is 0 or > 150)
            throw new NvmlFailure(ControlStatus.SensorUnavailable, "GPU 温度无效。");
        if (temp >= device.MaxTemperature)
            throw new NvmlFailure(ControlStatus.OverTemperature, "GPU 达到硬件温度上限，停止接管。");
    }

    private ControlResult Command(Action<uint> apply) => Measure(apply);
    private void Sample(object? _) => Measure(null);

    private ControlResult Measure(Action<uint>? apply)
    {
        long epoch, started;
        lock (gate)
        {
            if (disposed || suspended) return new(ControlStatus.Suspended);
            if (degraded) return new(ControlStatus.ReadOnly, "已锁回只读，请复验后重试。");
            if (apply is null && !Active) return last;
            if (Expired()) return TimeoutRelease();
            if (reading) return new(ControlStatus.Busy);
            reading = true;
            epoch = generation;
            started = clock.GetTimestamp();
        }

        // No control lock during the sensor call. A stuck temperature query must not
        // prevent the independent deadline callback or suspend path from releasing.
        uint temp = 0;
        ControlResult? failure = null;
        try
        {
            temp = device.Temperature();
            RequireSafe(temp);
        }
        catch (NvmlFailure e) { failure = e.Result; }

        lock (gate)
        {
            reading = false;
            if (disposed)
            {
                device.Dispose();
                return new(ControlStatus.Suspended);
            }
            if (epoch != generation) return new(ControlStatus.ReadOnly, "控制会话已变化。");
            if (Expired() || clock.GetElapsedTime(started) >= Deadline) return TimeoutRelease();
            if (failure is not null)
            {
                if (failure.Status is ControlStatus.OverTemperature or ControlStatus.ElevationRequired)
                    return Fail(failure);
                // Leave the previous deadline armed. An invalid sample never renews it.
                return last = failure;
            }
            bool starting = !Active;
            heartbeat = started;
            ArmDeadline();
            try
            {
                if (apply != null) apply(temp);
                else UpdateCurves(temp);
                if (!Active) StopTimers();
                else if (Expired()) return TimeoutRelease();
                else if (starting) sampler.Change(Interval, Interval);
                return last = ControlResult.Ok;
            }
            catch (NvmlFailure e) { return Fail(e.Result); }
        }
    }

    private void UpdateCurves(uint temperature)
    {
        foreach (var (index, program) in fans)
        {
            var state = device.Fan(index);
            if (state.Policy != FanPolicy.Manual || device.Target(index) != program.LastSpeed)
                throw new NvmlFailure(ControlStatus.ReadbackMismatch, "风扇策略或目标已变化，停止接管。");
            var speed = program.Evaluate(temperature, clock);
            if (speed != program.LastSpeed) WriteFan(index, program, speed);
        }
    }

    private bool Expired() => heartbeat is long start && clock.GetElapsedTime(start) >= Deadline;

    private ControlResult TimeoutRelease() => Fail(new(ControlStatus.SensorTimeout, "GPU 温度心跳已超时 3 秒。"));

    private void CheckDeadline(object? _)
    {
        lock (gate)
        {
            if (disposed || !Active) return;
            if (degraded)
            {
                var retry = Release();
                if (!retry.Success) last = retry;
            }
            else if (Expired()) TimeoutRelease();
            else ArmDeadline(); // early timer or callback queued before the latest sample
        }
    }

    private void ArmDeadline()
    {
        if (heartbeat is not long start) return;
        var remaining = (Deadline - clock.GetElapsedTime(start)).TotalMilliseconds;
        watchdog.Change(TimeSpan.FromMilliseconds(Math.Max(1, Math.Ceiling(remaining))), Off);
    }

    private void StopTimers()
    {
        generation++;
        heartbeat = null;
        sampler.Change(Off, Off);
        watchdog.Change(Off, Off);
    }

    public void OnSystemPowerSuspendOrShutdown()
    {
        lock (gate)
        {
            if (disposed) return;
            suspended = true;
            last = Release();
        }
    }

    public void OnResume()
    {
        lock (gate) suspended = false; // No restart or replay of prior settings.
    }

    private void Exit(object? sender, EventArgs args) => Dispose();

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            var release = Release();
            if (release.Status is ControlStatus.DriverError or ControlStatus.ReadbackMismatch)
                release = Release(); // Last bounded retry before tearing down NVML.
            if (!release.Success) last = release;
            sampler.Dispose();
            watchdog.Dispose();
            // The caller may still be in NVML. Defer shutdown until it returns.
            if (!reading) device.Dispose();
        }
        AppDomain.CurrentDomain.ProcessExit -= Exit;
        notifications?.Dispose();
    }

    private sealed class FanProgram(uint fixedSpeed, ImmutableArray<FanPoint> points)
    {
        public uint LastSpeed { get; set; }
        private readonly FanResponse response = new(points);
        public uint Evaluate(uint temperature, TimeProvider clock) =>
            points.IsEmpty ? fixedSpeed : response.Evaluate(temperature, clock);
    }
}
