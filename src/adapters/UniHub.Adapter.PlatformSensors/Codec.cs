using System.Globalization;
using UniHub.Shared;

namespace UniHub.Adapter.PlatformSensors;

public sealed record Sensor(string Name, string Kind, decimal Value, string? Hardware = null);
public sealed record Drive(string? Model, int? HealthCode, int? TemperatureC, int? WearPercent)
{
    public int? WarningTemperatureC { get; init; }
    public int? CriticalTemperatureC { get; init; }
    internal bool FromTemperatureDescriptor { get; init; }
    internal bool HasTemperature => TemperatureC != null && (FromTemperatureDescriptor || TemperatureC > 0);
}
public sealed record Link(string? Device, uint? Generation, uint? Width, uint? MaxGeneration, uint? MaxWidth);
public sealed record Sample(
    string? Manufacturer = null, string? Board = null, string? Cpu = null,
    string? BiosVersion = null, DateOnly? BiosDate = null, bool Elevated = false,
    bool? PawnIoRunning = null, Drive[]? Drives = null, Link? Pcie = null,
    Sensor[]? Sensors = null, string? Error = null)
{
    internal CpuProfile? CpuProfile { get; init; }
    public string Status => Error ?? (!Elevated ? "ElevationRequired" :
        PawnIoRunning != true ? "PawnIOUnavailable" :
        Codec.Complete(this) ? "Healthy" : "SensorsUnsupported");
}

public static class Codec
{
    public static DateOnly? ParseDate(string? cimDate) =>
        cimDate is { Length: >= 8 } && DateOnly.TryParseExact(cimDate[..8], "yyyyMMdd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    public static bool IsDownshifted(Link link) =>
        link.Generation > 0 && link.Generation < link.MaxGeneration || link.Width > 0 && link.Width < link.MaxWidth;

    internal static bool Complete(Sample s) =>
        SensorMetrics(s).Keys.Any(k => k != "board.chip");

    public static string[] MissingChannels(Sample sample)
    {
        // Only a failed supported probe can establish a missing channel. No assumption
        // about installed DIMMs, water cooling, or optional external probes.
        var metrics = SensorMetrics(sample);
        List<string> missing = [];
        if (sample.Error == "PawnIoReadUnavailable")
            missing.AddRange((sample.CpuProfile?.Keys ?? ["tctl", "package"]).Except(metrics.Keys));
        if (sample.Error == "Nct6687ReadUnavailable" ||
            Nct6687PawnIoReader.Matches(sample.Manufacturer, sample.Board) && sample.Elevated &&
            sample.PawnIoRunning == true && !metrics.ContainsKey("board.chip"))
            missing.Add("board.chip");
        return [.. missing];
    }

    public static Slot Decode(Sample s)
    {
        List<Metric> metrics = [.. SensorMetrics(s).Values];
        if (s.BiosDate is DateOnly date)
        {
            var version = s.BiosVersion == null ? null : $"BIOS {s.BiosVersion}";
            metrics.Add(new("bios", "BIOS 发布日期", date.Year * 10000 + date.Month * 100 + date.Day,
                "yyyyMMdd", 0, $"{version} {date:yyyy-MM-dd}".Trim()));
        }
        if (s.Pcie is { Generation: > 0, Width: > 0 } link)
        {
            var status = $"PCIe {link.Generation}.0 x{link.Width}" + (IsDownshifted(link) ? " · 低于最大链路" : "");
            metrics.Add(new("pcie", $"{link.Device} 协商状态", link.Width.Value, "lanes", 0, status));
        }
        int index = 0;
        foreach (var drive in s.Drives ?? [])
        {
            var suffix = index == 0 ? "" : $".{index}";
            string label = $"NVMe {++index} {drive.Model}".Trim();
            if (drive.HealthCode is int code)
                metrics.Add(new("health" + suffix, label + " 存储健康", code, "", 0,
                    code switch { 0 => "正常", 1 => "警告", 2 => "不健康", _ => "未知" }));
            if (drive.HasTemperature && drive.TemperatureC is int temperature)
                metrics.Add(new("nvme" + suffix, label + " 温度", temperature, "°C", 0));
            if (drive.WarningTemperatureC is int warning)
                metrics.Add(new("nvmeWarning" + suffix, label + " 温度警告阈值", warning, "°C", 0));
            if (drive.CriticalTemperatureC is int critical)
                metrics.Add(new("nvmeCritical" + suffix, label + " 临界温度", critical, "°C", 0));
            if (drive.WearPercent is >= 0 and <= 100)
                metrics.Add(new("smart" + suffix, label + " SMART 剩余寿命", 100 - drive.WearPercent.Value, "%", 0));
        }

        var statusText = s.Status;
        var source = string.Join(" · ", new[] { "CIM", s.Board, s.Cpu,
            s.Drives?.Any(d => d.FromTemperatureDescriptor) == true ? "NVMe IOCTL" : null,
            s.BiosVersion == null ? null : $"BIOS {s.BiosVersion}",
            s.Elevated && s.PawnIoRunning == true && s.Sensors?.Length > 0 ? "LibreHardwareMonitor" : null,
            statusText switch
            {
                "ElevationRequired" => "主板直读需要提权 Daemon",
                "PawnIoNotInstalled" => "未安装 PawnIO",
                "PawnIoNotRunning" => "PawnIO 未运行",
                "SensorsUnsupported" => "未检出支持的传感器",
                "PawnIoReadUnavailable" or "Nct6687ReadUnavailable" => "传感器读取失败",
                _ => null
            }, statusText }.Where(x => x != null));
        return new(new Telemetry(source, [.. metrics], metrics.Count > 0 || s.Board != null ? 1 : 0),
            Access.Read, statusText == "Healthy" ? Health.Healthy : Health.Degraded);
    }

    private static Dictionary<string, Metric> SensorMetrics(Sample sample)
    {
        Dictionary<string, Metric> found = [];
        if (!sample.Elevated || sample.PawnIoRunning != true ||
            sample.Error is not (null or "PawnIoReadUnavailable" or "Nct6687ReadUnavailable")) return found;
        int dimms = 0, fans = 0, pumps = 0;
        var reserved = (sample.Sensors ?? []).Select(BoardMetric).OfType<Metric>().Select(m => m.Key).ToHashSet();
        string Next(string prefix, ref int number)
        {
            while (reserved.Contains($"{prefix}.{++number}")) { }
            return $"{prefix}.{number}";
        }
        foreach (var sensor in sample.Sensors ?? [])
        {
            var value = sensor.Value;
            if (sensor.Kind == "Temperature" && value is <= -30 or >= 125) continue;
            Metric? metric = BoardMetric(sensor) ?? (sensor.Kind.ToUpperInvariant(), sensor.Name.Trim().ToUpperInvariant()) switch
            {
                ("TEMPERATURE", "CORE (TCTL/TDIE)" or "CORE (TCTL)" or "CPU (TCTL/TDIE)" or "TCTL" or "CPU TCTL") =>
                    new("tctl", "CPU Tctl", value, "°C", 1),
                ("TEMPERATURE", "CORE (TDIE)") when sensor.Hardware == "amdcpu" && value > 0 =>
                    new("board.cpu.tdie", "CPU Tdie（已扣除控制偏移）", value, "°C", 1),
                ("TEMPERATURE", "PACKAGE DTS") when sensor.Hardware == "intelcpu" && value > 0 =>
                    new("board.cpu.package", "CPU 封装温度（DTS）", value, "°C", 0),
                ("TEMPERATURE", "SAMPLED CORE DTS") when sensor.Hardware == "intelcpu" && value > 0 =>
                    new("board.cpu.core", "CPU 当前采样核心温度（DTS）", value, "°C", 0),
                ("TEMPERATURE", "CCD1 (TDIE)") when sensor.Hardware == "amdcpu" && value is > 0 and < 125 =>
                    new("ccd.1", "CPU CCD1 温度", value, "°C", 1),
                ("TEMPERATURE", "CCD2 (TDIE)") when sensor.Hardware == "amdcpu" && value is > 0 and < 125 =>
                    new("ccd.2", "CPU CCD2 温度", value, "°C", 1),
                ("POWER", "PACKAGE") when sensor.Hardware == "amdcpu" => new("package", "CPU 封装功耗", value, "W", 1),
                ("POWER", "CPU PACKAGE" or "CPU PACKAGE POWER") => new("package", "CPU 封装功耗", value, "W", 1),
                ("TEMPERATURE", "VRM MOS" or "MOS" or "VR MOS") => new("vrm", "VRM MOS 温度", value, "°C", 1),
                ("TEMPERATURE", "PCH" or "CHIPSET") => new("pch", "PCH 温度", value, "°C", 1),
                ("TEMPERATURE", "T_SENSOR" or "T SENSOR" or "THERMISTOR SENSOR") => new("T_SENSOR", "外接温度", value, "°C", 1),
                ("FLOW", "W_FLOW" or "W FLOW") => new("W_FLOW", "水冷流速", value, "L/h", 1),
                ("TEMPERATURE", var n) when n.Contains("DIMM") || n.Contains("DDR5") || sensor.Hardware == "dimm" =>
                    new("ddr5", "DDR5 DIMM 最高温度", value, "°C", 1),
                ("FAN", var n) when sensor.Hardware is "board" or null && value is >= 0 and < 65535 &&
                    n.Contains("PUMP") => new(Next("pump", ref pumps), $"水泵 {pumps} 转速", value, "RPM", 0),
                ("FAN", var n) when sensor.Hardware is "board" or null && value is >= 0 and < 65535 &&
                    n.Contains("FAN") => new(Next("fan", ref fans), $"主板风扇 {fans} 转速", value, "RPM", 0),
                ("VOLTAGE", "VCORE" or "CPU VCORE" or "CORE (SVI2 TFN)" or "CORE (SVI3 TFN)") =>
                    new("vcore", "CPU Vcore 电压", value, "V", 3),
                ("VOLTAGE", "CPU NORTHBRIDGE/SOC" or "VSOC" or "CPU VSOC" or "CPU SOC" or "SOC VOLTAGE" or "CPU SOC VOLTAGE"
                    or "SOC (SVI2 TFN)" or "SOC (SVI3 TFN)") =>
                    new("vsoc", "CPU VSOC 电压", value, "V", 3),
                _ => null
            };
            if (metric == null) continue;
            if (metric.Key == "ddr5")
            {
                string key = $"ddr5.{++dimms}";
                found[key] = metric with { Key = key, Label = $"DDR5 DIMM {dimms} 温度" };
                if (found.TryGetValue(metric.Key, out var prior) && prior.Value > value) continue;
            }
            found[metric.Key] = metric;
        }
        return found;
    }

    private static readonly Dictionary<string, string> Tachometers = new()
    {
        ["CPU Fan"] = "fan.1", ["Pump Fan"] = "pump.1", ["Pump Fan #1"] = "pump.1",
        ["Chipset Fan"] = "fan.chipset", ["EZ-Connect Fan"] = "fan.ez",
        ["W_FLOW"] = "W_FLOW", ["W FLOW"] = "W_FLOW",
        ["System Fan #1"] = "fan.2", ["System Fan #2"] = "fan.3", ["System Fan #3"] = "fan.4",
        ["System Fan #4"] = "fan.5", ["System Fan #5"] = "fan.6", ["System Fan #6"] = "fan.7",
        ["System Fan #7"] = "fan.8", ["Tach #4"] = "tach.4", ["Tach #5"] = "tach.5",
        ["Tach #6"] = "tach.6", ["Tach #7"] = "tach.7", ["Tach #8"] = "tach.8"
    };

    private static Metric? BoardMetric(Sensor s)
    {
        if (Nct679xCodec.BoardMetric(s) is { } metric) return metric;
        if (IteSuperIoCodec.BoardMetric(s) is { } ite) return ite;
        if (s.Hardware != "board") return null;
        if (s.Kind == "ChipId" && s.Name == "NCT6687")
            return new("board.chip", "NCT6687 Super I/O", s.Value, "", 0, $"PawnIO · 0x{(int)s.Value:X4}");
        if (s is { Kind: "Temperature", Name: "Aux" })
            return new("board.aux", "主板辅助传感器 / Aux", s.Value, "°C", 1);
        if (s.Kind == "Temperature" && s.Name is "CPU" or "System")
            return new("board." + s.Name.ToLowerInvariant(), $"主板 {s.Name} 温度", s.Value, "°C", 1);
        if (s.Kind == "Voltage" && s.Name is "+12V" or "+5V" or "+3.3V" or "DIMM" or "AVSB" or "VREF")
            return new("voltage." + s.Name.TrimStart('+').Replace(' ', '.').ToLowerInvariant(),
                $"{s.Name} 电压", s.Value, "V", 3);
        if (s.Kind != "Fan" || s.Value is < 0 or >= 65535 || !Tachometers.TryGetValue(s.Name, out var key))
            return null;
        return new(key, s.Name, s.Value, "RPM", 0, s.Value == 0 ? "0 RPM · 停转或未接线" :
            key.StartsWith("tach.", StringComparison.Ordinal) ? "接线未确认" : null);
    }
}
