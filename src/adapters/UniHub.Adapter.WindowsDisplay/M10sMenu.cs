using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.Adapter.WindowsDisplay;

public enum M10sGroup { Basic, Picture, Color, Gaming, Audio, Display }

// SDM-27Q102, Hub model 07. Discrete maxima are often counts, not the highest wire value.
public static class M10sMenu
{
    public static ImmutableSortedDictionary<int, string> PictureModes { get; } =
        new Dictionary<int, string>
        {
            [0] = "标准", [1] = "FPS Pro", [2] = "电影", [3] = "游戏",
            [5] = "MOBA/RTS", [8] = "FPS Pro+", [10] = "sRGB", [11] = "自定义"
        }.ToImmutableSortedDictionary();

    public static ImmutableSortedDictionary<int, string> HdrPictureModes { get; } =
        new Dictionary<int, string>
        {
            [17] = "电影", [18] = "游戏", [19] = "标准", [20] = "RPG", [21] = "自定义"
        }.ToImmutableSortedDictionary();

    private sealed record Item(string Label, int ReportedMax, int Step = 1, bool Writable = true,
        ImmutableSortedDictionary<int, string>? Choices = null);

    private static ImmutableSortedDictionary<int, string> Options(params string[] labels) =>
        labels.Select((s, i) => (s, i)).ToImmutableSortedDictionary(p => p.i, p => p.s);

    internal static readonly ImmutableSortedDictionary<int, string> Inputs = new Dictionary<int, string>
        { [15] = "DP1", [17] = "HDMI1", [18] = "HDMI2" }.ToImmutableSortedDictionary();

    private static readonly ImmutableSortedDictionary<int, string> Toggle = Options("关", "开");
    private static readonly Dictionary<byte, Item> Items = new()
    {
        [0x10] = new("亮度", 100), [0x12] = new("对比度", 100),
        [0x14] = new("色温预设", 255, Choices: new Dictionary<int, string>
            { [2] = "中性", [3] = "暖", [10] = "冷", [11] = "自定义" }.ToImmutableSortedDictionary()),
        [0x16] = new("红色增益", 100), [0x18] = new("绿色增益", 100), [0x1A] = new("蓝色增益", 100),
        [0x4D] = new("低延迟", 2, Choices: Toggle),
        [0x4E] = new("亮度稳定器", 3, Choices: Options("关", "中", "高")),
        [0x4F] = new("防 VRR 闪烁", 4, Choices: Options("关", "中", "高", "极高")),
        [0x51] = new("24.5 英寸分辨率", 2, Writable: false, Choices: new Dictionary<int, string>
            { [16] = "2368 × 1332", [17] = "1920 × 1080" }.ToImmutableSortedDictionary()),
        [0x59] = new("红色饱和度", 40), [0x5A] = new("洋红饱和度", 40),
        [0x5B] = new("绿色饱和度", 40), [0x5C] = new("青色饱和度", 40),
        [0x5D] = new("蓝色饱和度", 40), [0x5E] = new("黄色饱和度", 40),
        [0x60] = new("输入源", 255, Writable: false, Choices: Inputs),
        [0x62] = new("音量", 100), [0x64] = new("耳机音量", 100),
        [0x72] = new("伽马", 6, Choices: Options("1.8", "2.0", "2.2", "2.4", "2.6", "S 曲线")),
        [0x8A] = new("饱和度", 100), [0x8C] = new("锐度", 100, 10),
        [0x90] = new("色调", 100), [0x92] = new("暗部均衡器", 10),
        [0xD6] = new("电源", 255, Writable: false),
        [0xE0] = new("画质预设", 7, Choices: PictureModes),
        [0xE2] = new("十字准星", 9, Choices: Options("关", "绿点", "红点", "绿十字", "红十字",
            "绿圆环", "红圆环", "绿方框", "红方框")),
        [0xE3] = new("游戏计时器", 7, Choices: Options("关", "10 分", "20 分", "30 分", "40 分", "50 分", "60 分")),
        [0xE4] = new("刷新率计数器", 2, Choices: Toggle),
        [0xFB] = new("屏幕保护", 2, Choices: Toggle),
        [0xFD] = new("像素位移", 4, Choices: Options("关", "低", "中", "高")),
        // Changing size invalidates the physical handle and changes Windows display topology.
        [0xFF] = new("24.5 英寸模式", 3, Writable: false, Choices: Options("关", "居中", "靠下"))
    };

    internal static IEnumerable<byte> Codes => Items.Keys;
    internal static IEnumerable<byte> Group(M10sGroup group) => group switch
    {
        M10sGroup.Basic => [0x10, 0x12],
        M10sGroup.Picture => [0x10, 0x12, 0x4E, 0x60, 0x62, 0x64, 0x72, 0x8C, 0x92, 0xE0],
        M10sGroup.Color => [0x14, 0x16, 0x18, 0x1A, 0x59, 0x5A, 0x5B, 0x5C, 0x5D, 0x5E, 0x8A, 0x90],
        M10sGroup.Gaming => [0x4D, 0x4F, 0xE2, 0xE3, 0xE4],
        M10sGroup.Audio => [0x62, 0x64],
        M10sGroup.Display => [0x51, 0x60, 0xD6, 0xFB, 0xFD, 0xFF],
        _ => throw new ArgumentOutOfRangeException(nameof(group))
    };

    internal static bool CanPreview(DisplaySample sample) =>
        sample.Ddc.Any(r => r is { Code: 0x51, Parameter: true, Value: 16, Maximum: 2, Error: null }) &&
        sample.Ddc.Any(r => r is { Code: 0xFF, Parameter: true, Value: 0 or 1, Maximum: 3, Error: null } &&
            SizeMatches(sample.Output, r.Value.Value));

    internal static bool SizeMatches(Output output, int mode) =>
        (output.Width, output.Height) == (mode == 1 ? (2368, 1332) : (2560, 1440));

    public static IReadOnlyDictionary<int, string>? Labels(byte code) => Items.GetValueOrDefault(code)?.Choices;

    internal static bool CanSet(byte code, int value) => Items.TryGetValue(code, out var item) &&
        item.Writable && (item.Choices?.ContainsKey(value) ??
            (value >= 0 && value <= item.ReportedMax && value % item.Step == 0));

    internal static Vcp? Control(Reading reading, bool approved)
    {
        if (!Items.TryGetValue(reading.Code, out var item) || reading.Value is not int value ||
            reading.Error != null) return null;
        bool allow = approved && reading.Parameter == true && reading.Maximum == item.ReportedMax &&
            CanSet(reading.Code, value);
        int max = Math.Max(item.Choices?.Keys.Last() ?? item.ReportedMax, value);
        return new(reading.Code, item.Label, value, new(0, max, item.Step),
            allow ? Access.ReadWrite : Access.Read, Options: item.Choices is null ? [] : [.. item.Choices.Keys]);
    }
}
