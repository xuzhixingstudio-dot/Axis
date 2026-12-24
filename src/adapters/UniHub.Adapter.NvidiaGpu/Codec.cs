using UniHub.Shared;

namespace UniHub.Adapter.NvidiaGpu;

public enum FanMotion { Unknown, AutoStopped, AutoRunning, ManualStopped, ManualRunning }

public sealed record Sample(
    string? Name = null, string? Vbios = null, uint? TemperatureC = null,
    uint? InstantMilliwatts = null, uint? LimitMilliwatts = null, uint? MinMilliwatts = null,
    uint? MaxMilliwatts = null, uint? GraphicsMHz = null, ulong? UsedBytes = null, ulong? TotalBytes = null,
    uint? FanPercent = null, uint? FanRpm = null, uint? Generation = null, uint? Width = null,
    uint? MaxGeneration = null, uint? MaxWidth = null, string? Error = null, uint? Fan2 = null, uint? Fan3 = null, uint? DefaultMilliwatts = null,
    uint? MemoryMHz = null, FanPolicy? Policy1 = null, FanPolicy? Policy2 = null, FanPolicy? Policy3 = null, AcousticTarget? Acoustic = null)
{
    public uint? FanCount { get; init; }
}

public static class Codec
{
    public static FanMotion Motion(uint? rpm, FanPolicy? policy) => (rpm, policy) switch
    {
        (0, FanPolicy.Automatic) => FanMotion.AutoStopped,
        (> 0, FanPolicy.Automatic) => FanMotion.AutoRunning,
        (0, FanPolicy.Manual) => FanMotion.ManualStopped,
        (> 0, FanPolicy.Manual) => FanMotion.ManualRunning,
        _ => FanMotion.Unknown
    };

    // A link can downshift at idle. This is a comparison, not a hardware fault.
    public static bool IsDownshifted(Sample s) =>
        s.Generation > 0 && s.Generation < s.MaxGeneration || s.Width > 0 && s.Width < s.MaxWidth;

    public static Slot Decode(Sample s)
    {
        List<Metric> metrics = [];
        bool partial = s.Error != null || s.Name == null || s.Vbios == null;
        void Add(string key, string label, decimal? value, string unit, int decimals = 0)
        {
            if (value.HasValue) metrics.Add(new(key, label, value.Value, unit, decimals));
            else partial = true;
        }

        Add("core", "核心温度", s.TemperatureC, "°C");
        Add("board", "板卡瞬时功耗", s.InstantMilliwatts / 1000m, "W", 1);
        Add("limit", "功率上限", s.LimitMilliwatts / 1000m, "W", 1);
        Add("limitMin", "功率上限下界", s.MinMilliwatts / 1000m, "W", 1);
        Add("limitMax", "功率上限上界", s.MaxMilliwatts / 1000m, "W", 1);
        if (s.DefaultMilliwatts != null) Add("limitDefault", "默认功耗墙", s.DefaultMilliwatts / 1000m, "W");
        Add("clock", "核心频率", s.GraphicsMHz, "MHz");
        if (s.Acoustic is { } range)
        {
            Add("acousticMin", "温度目标下界", range.Min, "°C");
            Add("acoustic", "温度目标", range.Current, "°C");
            Add("acousticMax", "温度目标上界", range.Max, "°C");
        }
        if (s.MemoryMHz != null) Add("memoryClock", "显存频率", s.MemoryMHz, "MHz");
        const decimal bytesPerGiB = 1024m * 1024 * 1024;
        Add("vram", "显存占用", s.UsedBytes / bytesPerGiB, "GiB", 2);
        Add("vramTotal", "显存总量", s.TotalBytes / bytesPerGiB, "GiB", 2);
        if (s.FanCount != null) Add("fanCount", "风扇数量", s.FanCount, "");
        Add("fanPercent", "风扇转速", s.FanPercent, "%");
        Add("fan", "风扇 1 转速", s.FanRpm, "RPM");
        if (s.Fan2 != null) Add("fan2", "风扇 2 转速", s.Fan2, "RPM");
        if (s.Fan3 != null) Add("fan3", "风扇 3 转速", s.Fan3, "RPM");
        void Policy(int index, uint? rpm, FanPolicy? policy)
        {
            if (policy == null || !Enum.IsDefined(policy.Value)) return;
            var text = Motion(rpm, policy) switch
            {
                FanMotion.AutoStopped => "自动 · 零转速",
                FanMotion.AutoRunning => "自动 · 运行",
                FanMotion.ManualStopped => "手动 · 未检测到转速",
                FanMotion.ManualRunning => "手动 · 运行",
                _ => policy == FanPolicy.Automatic ? "自动 · 转速未知" : "手动 · 转速未知"
            };
            metrics.Add(new($"fanPolicy{index}", $"风扇 {index} 策略", (int)policy.Value, "", 0, text));
        }
        Policy(1, s.FanRpm, s.Policy1);
        Policy(2, s.Fan2, s.Policy2);
        Policy(3, s.Fan3, s.Policy3);
        if (s.Generation is > 0 && s.Width is > 0)
        {
            var status = $"PCIe {s.Generation}.0 x{s.Width}" + (IsDownshifted(s) ? " · 低于最大链路" : "");
            metrics.Add(new("pcie", "PCIe 协商状态", s.Width.Value, "lanes", 0, status));
        }
        else partial = true;

        var source = string.Join(" · ", new[] { "NVML", s.Name, s.Vbios == null ? null : $"VBIOS {s.Vbios}", s.Error }
            .Where(x => x != null));
        return new(new Telemetry(source, [.. metrics], metrics.Count > 0 ? 1 : 0),
            Access.Read, partial ? Health.Degraded : Health.Healthy);
    }
}
