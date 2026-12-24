using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.Adapter.WindowsDisplay;

public sealed record Output(string Id, string Model, string Source, bool Active, bool Virtual,
    int Width, int Height, int X, int Y, double Hz, bool? HdrSupported, bool? HdrEnabled)
{
    public bool Primary => Active && X == 0 && Y == 0;
}

public sealed record Reading(byte Code, int? Value, int? Maximum)
{
    // DXVA2 MC_SET_PARAMETER. Null means the source did not supply native type information.
    public bool? Parameter { get; init; }
    public int? Error { get; init; }

    public string? Explain(bool? hdrEnabled)
    {
        if (Error is null && Code == 0xDC && Value is int mode && !M10sDdc.Presets[Code].ContainsKey(mode))
            return $"VCP 0xDC 返回未识别的显示模式 {mode}，暂时只读。请重新读取。";
        if (Error is not int error) return null;
        string prefix = $"VCP 0x{Code:X2} · DDC/CI 暂不可用 (0x{error:X8})";
        if (!DdcBus.IsTransient(error)) return prefix;
        var hdr = hdrEnabled == true ? "HDR 已开启，部分项目可能受限。" : "";
        return $"{prefix} · I²C 收发失败。{hdr}请检查显示器 DDC/CI 开关、OSD 或其他控制软件占用。";
    }
}
public sealed record DisplaySample(Output Output, Reading[] Ddc);

public static class Codec
{
    public static ImmutableDictionary<byte, string> Features { get; } = new Dictionary<byte, string>
    {
        [0x10] = "亮度", [0x12] = "对比度", [0x14] = "色温预设",
        [0x16] = "红色增益", [0x18] = "绿色增益", [0x1A] = "蓝色增益",
        [0x60] = "输入源", [0x62] = "音量", [0xD6] = "电源",
        [0xDC] = "显示模式（MCCS）", [0xFD] = "厂商扩展（只读）"
    }.ToImmutableDictionary();

    internal static bool IsM10s(Output output) =>
        (!output.Id.StartsWith(@"\\?\", StringComparison.Ordinal) ||
         output.Id.StartsWith(@"\\?\DISPLAY#SNY0838#", StringComparison.OrdinalIgnoreCase)) &&
        output.Model.StartsWith("SDM27Q102", StringComparison.OrdinalIgnoreCase);

    internal static bool M10sOnly(byte code) => code is not (0x10 or 0x12 or 0x60 or 0x62 or 0xD6);

    public static bool IsVirtual(string name, uint technology) =>
        technology == 17 || name.Contains("GameViewer", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Virtual Display", StringComparison.OrdinalIgnoreCase);

    public static bool CanProbe(Output output, IReadOnlyList<Output> topology) =>
        output.Active && !output.Virtual && output.Source.Length != 0 &&
        topology.Count(o => o.Active && o.Source == output.Source) == 1;

    public static DisplayTopology Topology(IReadOnlyList<Output> outputs)
    {
        var screens = outputs.Select(o => new Screen(o.Id, o.Model, o.Width, o.Height,
            (int)Math.Round(o.Hz), o.HdrSupported == true) { Virtual = o.Virtual }).ToImmutableArray();
        var layout = new Layout(outputs.FirstOrDefault(o => o.Primary)?.Id ?? "",
            outputs.ToImmutableDictionary(o => o.Id, o => new ScreenState(o.Active, o.HdrEnabled == true)));
        return new(screens, layout);
    }

    public static Vcp? Control(Reading sample, bool writable, ImmutableArray<int> options = default)
    {
        if (sample.Error != null || !Features.TryGetValue(sample.Code, out var label) || sample.Value is not int value) return null;
        if (options.IsDefault) options = [];
        bool discrete = sample.Code is 0x14 or 0x60 or 0xD6 or 0xDC;
        if (sample.Code is 0x14 or 0xDC)
            options = [.. options.Intersect(M10sDdc.Presets[sample.Code].Keys)];
        if (sample.Code is 0x16 or 0x18 or 0x1A && sample.Maximum != 100)
            writable = false;
        int maximum = sample.Maximum ?? 0;
        if (discrete && maximum <= 0) maximum = ushort.MaxValue;
        bool approved = writable && sample.Parameter != false && maximum <= ushort.MaxValue && sample.Code != 0xFD && value >= 0 && value <= maximum &&
            (discrete ? options.Contains(value) : maximum > 0);
        return new(sample.Code, label, value, new(0, maximum, 1), approved ? Access.ReadWrite : Access.Read,
            Options: options);
    }
}
