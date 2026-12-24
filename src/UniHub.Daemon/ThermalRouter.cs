using UniHub.Shared;
using Gpu = UniHub.Adapter.NvidiaGpu;
using Board = UniHub.Adapter.PlatformSensors;

namespace UniHub.Daemon;

// One owner across the two devices. Only explicit UI operations acquire control.
// A client heartbeat never substitutes for either adapter's three-second sensor watchdog.
internal sealed class ThermalRouter : IDisposable
{
    private readonly Lock gate = new();
    private readonly Dictionary<int, Board.Nct6687FanController> fans = [];
    private readonly Dictionary<(string, int), int?> targets = [];
    private sealed record Program(FollowTemperature Setting, FanResponse Response);
    private readonly Dictionary<(string, int), Program> programs = [];
    private Gpu.NvmlControl? gpu;
    // A poll started before a verified SET must not overwrite that readback.
    private (long Timestamp, Gpu.NvmlSnapshot Snapshot)? verified;

    private bool RecordReadback(Gpu.NvmlControl controller)
    {
        if (!controller.Read(out var actual).Success || actual == null)
        {
            verified = null;
            return false;
        }
        verified = (TimeProvider.System.GetTimestamp(), actual);
        return true;
    }

    internal static Device MergeReadback(Device device, long timestamp, Gpu.NvmlSnapshot actual)
    {
        if (device.Id != "gpu" || device.Find<Telemetry>() is not { } t || t.Samples > timestamp) return device;
        var metrics = t.Metrics.ToDictionary(m => m.Key);
        metrics["limit"] = new("limit", "功率上限", actual.Power.Milliwatts / 1000m, "W", 1);
        if (actual.Acoustic != null)
            metrics["acoustic"] = new("acoustic", "温度目标", actual.Acoustic.Current, "°C", 0);
        metrics["fanCount"] = new("fanCount", "风扇数量", actual.Fans.Length, "", 0);
        for (int i = 0; i < actual.Fans.Length; i++)
        {
            var fan = actual.Fans[i];
            var rpm = metrics.GetValueOrDefault(i == 0 ? "fan" : $"fan{i + 1}")?.Value;
            string mode = fan.Policy == Gpu.FanPolicy.Automatic ? "自动" : "手动";
            var status = mode + (rpm switch { 0 => " · 零转速", > 0 => " · 运行", _ => " · 转速未知" });
            string key = $"fanPolicy{i + 1}";
            metrics[key] = new(key, $"风扇 {i + 1} 策略", (int)fan.Policy, "", 0, status);
            if (i != 0) continue;
            if (fan.Policy == Gpu.FanPolicy.Automatic && rpm == 0) metrics.Remove("fanPercent");
            else metrics["fanPercent"] = new("fanPercent", "风扇转速", fan.Percent, "%", 0);
        }
        // Keep the sensor timestamp. Reading the policy never renews the temperature watchdog.
        var updated = t with { Metrics = [.. metrics.Values] };
        return device with { Capabilities = device.Capabilities.SetItem(t.Id,
            device.Capabilities[t.Id] with { Value = updated }) };
    }

    private Device Latest(Device device) => verified is { } value ?
        MergeReadback(device, value.Timestamp, value.Snapshot) : device;

    private Guid owner;
    private long renewed;
    private readonly Timer timer;
    private bool disposed;

    internal ThermalRouter() => timer = new(_ => Tick(), null, 500, 500);

    internal static bool Valid(Write w) => (w.DeviceId, w.Change) switch
    {
        ("gpu", SetPowerLimit { Watts: > 0 and <= 600 }) => true,
        ("gpu", SetDuty { Index: >= 0 and <= 7, Percent: >= 30 and <= 100 }) => true,
        ("gpu", SetTemperatureTarget { Celsius: >= 1 and <= 110 }) => true,
        ("gpu", FollowTemperature { Timing: null, Index: >= 0 and <= 7, Source: "GPU" } f) => f.ValidFor(30),
        ("board", FollowTemperature { Index: >= 0 and <= 8, Source: "CPU Tctl" or "CPU" or "System" or "GPU" or "VRM MOS" or "PCH" } f) =>
            ((f.Index == 1) == f.PumpConfirmed) && f.ValidFor(f.Index == 1 ? 40 : 30),
        ("board", SetDuty { Index: 0 or >= 2 and <= 8, PumpConfirmed: false, Percent: >= 30 and <= 100 }) => true,
        ("board", SetDuty { Index: 1, Percent: >= 40 and <= 100, PumpConfirmed: true }) => true,
        ("gpu", RestoreAuto { Index: null or >= 0 and <= 7 }) => true,
        ("board", RestoreAuto { Index: null or >= 0 and <= 8 }) => true,
        _ => false
    };

    internal static (RangeSpec Power, int Fans)? Bounds(Device device)
    {
        if (device is not { Id: "gpu", VendorKey: "nvidia", Connected: true } ||
            device.Find<Telemetry>() is not { } telemetry) return null;
        decimal? Value(string key) => telemetry.Metrics.FirstOrDefault(m => m.Key == key)?.Value;
        if (Value("limitMin") is not decimal min || Value("limitMax") is not decimal max ||
            min <= 0 || Math.Ceiling(min) > Math.Min(600, Math.Floor(max))) return null;
        var count = Value("fanCount") ?? 0;
        return (new(Math.Ceiling(min), Math.Min(600, Math.Floor(max)), 1),
            count is >= 0 and <= 8 && count == Math.Truncate(count) ? (int)count : 0);
    }

    internal static bool Supported(Device device)
    {
        var metrics = device.Find<Telemetry>()?.Metrics;
        return device.Id switch
        {
            "gpu" => Bounds(device) != null,
            "board" => device.VendorKey == "msi" && metrics?.Any(m => m.Key == "board.chip" && m.Value == 0xD592) == true,
            _ => false
        };
    }

    internal HubSnapshot Describe(HubSnapshot state)
    {
        lock (gate)
        {
            var devices = state.Devices.ToBuilder();
            foreach (var device in state.Devices.Values.Where(Supported).Select(Latest))
            {
                bool graphics = device.Id == "gpu";
                var bounds = Bounds(device);
                string[] names = graphics ? [.. Enumerable.Range(1, bounds!.Value.Fans).Select(i => $"风扇 {i}")] : ["CPU Fan", "Pump", "SYS1", "SYS2", "SYS3", "SYS4", "SYS5", "SYS6", "SYS7"];
                var metrics = device.Find<Telemetry>()!.Metrics;
                var channels = names.Select((name, i) =>
                {
                    bool pump = !graphics && i == 1;
                    var setting = programs.GetValueOrDefault((device.Id, i))?.Setting;
                    var rpm = graphics ? metrics.FirstOrDefault(m => m.Key == (i == 0 ? "fan" : $"fan{i + 1}")) : null;
                    var policy = graphics ? metrics.FirstOrDefault(m => m.Key == $"fanPolicy{i + 1}") : null;
                    return new FanChannel(name, setting?.Source ?? (graphics ? "GPU" : "CPU Tctl"),
                        pump ? 40 : 30, setting?.Nodes ?? [])
                    {
                        Rpm = (int?)rpm?.Value,
                        Motion = policy?.Status,
                        ZeroForbidden = pump,
                        Timing = setting?.Timing,
                        FollowsTemperature = targets.TryGetValue((device.Id, i), out var target) && target == null,
                        TargetPercent = target
                    };
                });
                var acoustic = graphics && metrics.FirstOrDefault(m => m.Key == "acoustic") is { } targetTemp &&
                    metrics.FirstOrDefault(m => m.Key == "acousticMin") is { } min &&
                    metrics.FirstOrDefault(m => m.Key == "acousticMax") is { } max
                    ? new Gpu.AcousticTarget((uint)min.Value, (uint)targetTemp.Value, (uint)max.Value) : null;
                var curve = new FanCurve([.. channels], [], "3 s")
                {
                    TemperatureSources = graphics ? ["GPU"] : ["CPU", "System", "VRM MOS", "PCH", "CPU Tctl", "GPU"],
                    TemperatureRange = acoustic == null ? null : new(acoustic.Min, acoustic.Max, 1),
                    TemperatureTarget = (int?)acoustic?.Current,
                    Warning = graphics
                        ? gpu?.Health == Health.Degraded ? gpu.LastResult.Message + " 请恢复硬件自动后重试。" : null
                        : fans.Values.Any(f => f.Health == Health.Degraded) ? "PWM 回读异常，请恢复 BIOS 自动后重试。" : null
                };
                var slots = device.Capabilities.SetItem(curve.Id, new(curve, Access.ReadWrite, Tier: 2));
                if (graphics && device.Find<Telemetry>()!.Metrics.FirstOrDefault(m => m.Key == "limit") is { } limit)
                    slots = slots.SetItem(CapabilityId.GpuPowerLimit,
                        new(new GpuPowerLimit((int)limit.Value, bounds!.Value.Power)
                        {
                            DefaultWatts = (int?)device.Find<Telemetry>()!.Metrics.FirstOrDefault(m => m.Key == "limitDefault")?.Value
                        }, Access.ReadWrite, Tier: 2));
                devices[device.Id] = device with { Capabilities = slots };
            }
            return state with { Devices = devices.ToImmutable() };
        }
    }

    internal Reply Execute(ThermalRequest request, HubSnapshot state, CancellationToken token)
    {
        var (id, write) = request;
        long started = Environment.TickCount64;
        bool Expired() => Environment.TickCount64 - started >= 2000;
        Reply Result(Outcome result, string? reason = null) =>
            new(result, write == null ? state : Describe(state), result == Outcome.Applied || write == null ? [] : [write]) { Message = reason };
        lock (gate)
        {
            if (token.IsCancellationRequested && write?.Change is RestoreAuto)
                return Result(Outcome.Disconnected, "热控请求已取消，自动控制归还未确认");
            token.ThrowIfCancellationRequested();
            if (disposed || id == Guid.Empty || owner != Guid.Empty && id != owner)
                return Result(Outcome.Locked, "热控已由其他窗口接管");
            if (write == null)
            {
                if (owner != id) return Result(Outcome.Locked);
                renewed = Environment.TickCount64;
                return Result(Outcome.Applied);
            }
            if (!Valid(write)) return Result(Outcome.Invalid);
            if (write.Change is RestoreAuto restore)
            {
                // Still attempt a safe restore after a queue delay. A late result is
                // not an on-time acknowledgement and the caller can retry idempotently.
                bool restored = Restore(write.DeviceId, restore.Index);
                if (Expired() || token.IsCancellationRequested)
                    return Result(Outcome.Disconnected, $"{write.DeviceId} 自动控制归还超时或已取消，请重试确认");
                return restored ? Result(Outcome.Applied, $"{write.DeviceId} 指定项已归还或未接管") :
                    Result(Outcome.ReadbackMismatch, $"{write.DeviceId} 自动控制归还未确认，请重试");
            }
            if (Expired()) return Result(Outcome.Locked, "热控请求已超时，请重新确认");
            if (!state.Devices.TryGetValue(write.DeviceId, out var device) || !Supported(device))
                return Result(Outcome.Disconnected, "未取得匹配的硬件读数");
            if (write.DeviceId == "gpu" && Bounds(device) is { } bounds && write.Change switch
            {
                SetPowerLimit p => !bounds.Power.Contains(p.Watts),
                SetDuty d => d.Index >= bounds.Fans,
                FollowTemperature f => f.Index >= bounds.Fans,
                _ => false
            }) return Result(Outcome.Invalid, "超出当前显卡的实测控制范围");
            if (device.Find<Telemetry>() is not { } sampleState ||
                TimeProvider.System.GetElapsedTime(sampleState.Samples).TotalSeconds is < 0 or >= 3)
                return Result(Outcome.Disconnected, "未取得匹配的硬件读数或读数已过期");
            void Acquire()
            {
                owner = id;
                renewed = Environment.TickCount64;
            }
            try
            {
                if (write.DeviceId == "gpu")
                {
                    if (gpu == null)
                    {
                        var opened = Gpu.NvmlControl.TryOpen(out gpu);
                        if (gpu == null) return Result(Outcome.Locked, opened.Message);
                    }
                    if (gpu.Health == Health.Degraded)
                        return Result(Outcome.Locked, "请先恢复硬件自动并重新验证");
                    token.ThrowIfCancellationRequested();
                    if (Expired()) return Result(Outcome.Locked, "显卡验证超时，请重试");
                    if (write.Change is SetTemperatureTarget target && (gpu.Initial.Acoustic is not { } range ||
                        target.Celsius < range.Min || target.Celsius > range.Max))
                        return Result(Outcome.Locked, "温度目标不可用或超出驱动验证范围");
                    var result = write.Change switch
                    {
                        SetTemperatureTarget t => gpu.SetTemperatureTarget(t.Celsius),
                        SetPowerLimit p => gpu.SetPowerLimit((uint)p.Watts * 1000),
                        SetDuty d => gpu.SetFanSpeed((uint)d.Index, d.Percent),
                        FollowTemperature f => gpu.SetFanCurve((uint)f.Index, f.Nodes),
                        _ => throw new InvalidOperationException()
                    };
                    if (!result.Success)
                        return Result(gpu.HasOverrides || result.Status == Gpu.ControlStatus.ReadbackMismatch ? Outcome.ReadbackMismatch :
                            Outcome.Locked, $"目标 {write.Change} · {result.Status} {result.Message}");
                    if (!RecordReadback(gpu))
                    {
                        bool restored = Restore("gpu", null);
                        return Result(Outcome.ReadbackMismatch, restored ? "显卡写后状态未取得，已恢复硬件自动控制。" :
                            "显卡写后状态未取得，硬件自动控制归还未确认，请重试。");
                    }
                    if (write.Change is FollowTemperature c)
                    {
                        targets[("gpu", c.Index)] = null;
                        programs[("gpu", c.Index)] = new(c, new(c.Nodes));
                    }
                }
                else
                {
                    var curve = write.Change as FollowTemperature;
                    var pwm = write.Change as SetDuty;
                    int index = curve?.Index ?? pwm!.Index;
                    if (!fans.TryGetValue(index, out var fan))
                    {
                        fan = Board.Probe.OpenFanController((Board.NctFan)index);
                        if (fan == null) return Result(Outcome.Locked, "未验证主板型号、芯片或 PawnIO 状态");
                        fans[index] = fan;
                    }
                    token.ThrowIfCancellationRequested();
                    if (Expired()) return Result(Outcome.Locked, "主板验证超时，请重试");
                    Program? program = curve == null ? null : new(curve, new(curve.Nodes, curve.Timing));
                    var sample = program == null ? null : Temperature(state, program.Setting.Source);
                    if (program != null && sample == null) return Result(Outcome.Locked, "温源不可用或已过期");
                    int duty = pwm?.Percent ?? (int)program!.Response.Evaluate(sample!.Value.Degrees, TimeProvider.System);
                    if (index == 1) fan.ApprovePump();
                    if (!fan.SetManualPwm(duty, sample?.Time))
                        return Result(Outcome.ReadbackMismatch, $"PWM 目标 {duty}% · 实际 {fan.LastReadback ?? "未确认"}，请恢复自动后重试");
                    if (program != null)
                    {
                        programs[("board", index)] = program;
                        targets[("board", index)] = null;
                    }
                }
                Acquire();
                if (write.Change is SetDuty manual)
                {
                    programs.Remove((write.DeviceId, manual.Index));
                    targets[(write.DeviceId, manual.Index)] = manual.Percent;
                }
                return Result(Outcome.Applied);
            }
            catch (Exception e) when (Board.Nct6687PawnIoReader.Unavailable(e) || e is System.Runtime.InteropServices.COMException)
            {
                return Restore(write.DeviceId, null)
                    ? Result(Outcome.Locked, "热控通道不可用 · " + e.Message)
                    : Result(Outcome.ReadbackMismatch, "热控通道异常，自动控制归还未确认，请重试");
            }
            finally
            {
                // Tick ignores unowned devices. Close any handles opened during failed preflight.
                if (owner == Guid.Empty && (gpu != null || fans.Count != 0))
                {
                    Release();
                    // Keep the watchdog retrying if a partial write could not be rolled back.
                    if (gpu != null || fans.Count != 0) Acquire();
                }
            }
        }
    }

    internal static (uint Degrees, long Time)? Temperature(HubSnapshot state, string source)
    {
        var key = source switch { "CPU Tctl" => "cpu.tctl", "CPU" => "board.cpu", "System" => "board.system", "GPU" => "core", "VRM MOS" => "vrm", "PCH" => "pch", _ => null };
        var t = state.Devices.GetValueOrDefault(source == "GPU" ? "gpu" : "board")?.Find<Telemetry>();
        if (key == null || t == null || TimeProvider.System.GetElapsedTime(t.Samples).TotalSeconds is < 0 or >= 3 ||
            t.Metrics.FirstOrDefault(m => m.Key == key) is not { Value: > 0 and < 125 } metric) return null;
        return ((uint)Math.Ceiling(metric.Value), t.Samples);
    }

    // Only a new hardware sample may extend the curve watchdog. Never reacquire
    // after suspend, a readback failure or a missed deadline.
    internal void Sample(HubSnapshot state)
    {
        lock (gate)
        {
            if (disposed) return;
            foreach (var (key, program) in programs.Where(p => p.Key.Item1 == "board").ToArray())
            {
                var fan = fans[key.Item2];
                var sample = Temperature(state, program.Setting.Source);
                if (sample is { } s && fan.SetManualPwm((int)program.Response.Evaluate(s.Degrees, TimeProvider.System),
                    s.Time, continuing: true)) continue;
                if (!fan.RestoreBiosAuto())
                    System.Diagnostics.Trace.TraceError("主板通道 {0} 温源失效，自动控制归还未确认", key.Item2);
                programs.Remove(key);
                targets.Remove(key);
            }
        }
    }

    private void Tick()
    {
        lock (gate)
        {
            if (disposed || owner == Guid.Empty) return;
            if (Environment.TickCount64 - renewed >= 5000) { Release(); return; }
            foreach (var (index, fan) in fans)
                if (!programs.ContainsKey(("board", index)) && !fan.Refresh()) targets.Remove(("board", index));
            if (gpu is { HasManualFans: false })
                foreach (var key in targets.Keys.Where(k => k.Item1 == "gpu").ToArray()) { targets.Remove(key); programs.Remove(key); }
        }
    }

    private bool Restore(string device, int? index)
    {
        try { return RestoreCore(device, index); }
        catch (Exception e)
        {
            // Retain the controller for retry. Never let one failing adapter prevent
            // the watchdog from attempting to restore the other device.
            System.Diagnostics.Trace.TraceError("{0} RestoreAuto: {1}", device, e.GetType().Name);
            return false;
        }
    }

    private bool RestoreCore(string device, int? index)
    {
        bool ok = true;
        if (device == "gpu" && gpu != null)
        {
            if (index is int i)
            {
                ok = !targets.ContainsKey((device, i)) || gpu.RestoreFan((uint)i).Success;
                if (ok) ok = RecordReadback(gpu);
                if (ok && !gpu.HasOverrides) { gpu.Dispose(); gpu = null; }
            }
            else if (gpu.RestoreAll().Success && !gpu.HasOverrides && RecordReadback(gpu))
            {
                gpu.Dispose();
                gpu = null;
            }
            else ok = false;
        }
        if (device == "board")
            foreach (var (key, fan) in fans.ToArray())
            {
                if (index != null && key != index) continue;
                if (!fan.RestoreBiosAuto()) { ok = false; continue; }
                fan.Dispose();
                fans.Remove(key);
                programs.Remove(("board", key));
                targets.Remove(("board", key));
            }
        if (ok)
            foreach (var key in targets.Keys.Where(k => k.Item1 == device && (index == null || index == k.Item2)).ToArray())
                { targets.Remove(key); programs.Remove(key); }
        if (gpu == null && fans.Count == 0) owner = Guid.Empty;
        return ok;
    }

    internal bool Release()
    {
        lock (gate)
        {
            bool graphics = Restore("gpu", null);
            bool board = Restore("board", null);
            return graphics && board;
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            if (!Release()) throw new InvalidOperationException("散热自动控制归还未确认，看门狗将继续重试");
            disposed = true;
            timer.Dispose();
        }
    }
}
