using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.MockSandbox;

internal static partial class Catalog
{
    internal static Device Monitor(int brightness)
    {
        Vcp[] values =
        [
            new(0x10, "亮度", brightness, new(0, 100, 1), Access.ReadWrite),
            new(0x12, "对比度", 70, new(0, 100, 1), Access.ReadWrite),
            new(0x60, "输入源", 15, new(15, 18, 1), Access.ReadWrite, Options: [15, 17, 18]),
            new(0x62, "音量", 25, new(0, 100, 1), Access.ReadWrite),
            new(0x14, "色温", 5, new(1, 12, 1), Access.Read),
            new(0x16, "红增益", 100, new(0,100,1), Access.ReadWrite),
            new(0x18, "绿增益", 100, new(0,100,1), Access.ReadWrite),
            new(0x1A, "蓝增益", 100, new(0,100,1), Access.ReadWrite),
            new(0xE0, "画质预设", 0, new(0,11,1), Access.ReadWrite, Options: [0,1,2,3,5,8,10,11]),
            new(0xFF, "24.5 英寸模式", 0, new(0,1,1), Access.Read),
            .. Enum.GetValues<DisplayTuning>().Where(t => t != DisplayTuning.Volume).Select(t =>
                new Vcp((byte)t, t.ToString(), 0, new(0, t switch
                {
                    DisplayTuning.LowLatency or DisplayTuning.RefreshCounter or DisplayTuning.ScreenSaver => 1,
                    DisplayTuning.BrightnessStability => 2, DisplayTuning.AntiFlicker or DisplayTuning.PixelShift => 3,
                    DisplayTuning.Gamma => 5, DisplayTuning.GameTimer => 6, DisplayTuning.Crosshair => 8,
                    DisplayTuning.BlackEqualizer => 10, >= DisplayTuning.Red and <= DisplayTuning.Yellow => 40, _ => 100
                }, t == DisplayTuning.Sharpness ? 10 : 1), Access.ReadWrite)),
            new(0xD6, "电源", 1, new(1, 5, 1), Access.Read)
        ];
        return Device("monitor", "sony", DeviceCategory.Display, "主显示器 · DDC/CI", "Sony INZONE M10S OLED",
            Writeable(new DisplayDdc(values.ToImmutableDictionary(v => v.Code)) { SupportsSizePreview = true }), Firmware("M10S.04"));
    }

    private static Device Audio()
    {
        Endpoint[] endpoints =
        [
            new("speaker", "Genelec 9320A · 监听音箱", 48, false, 80) { DefaultSwitchRestriction = "Windows" },
            new("interface", "Neumann MT 48", 55, false),
            new("mic", "耳机麦克风", 65, false) { Capture = true, LinkedDevice = "headset" },
            new("game", "INZONE H9 II Game", 52, false),
            new("chat", "INZONE H9 II Chat", 42, false),
            new("hdmi", "NVIDIA HDMI", 40, false)
        ];
        return Device("audio", "windows", DeviceCategory.Session, "Windows 音频跳线盘", "WASAPI · IPolicyConfig", Writeable(Profiles()),
            Writeable(new AudioRouting(endpoints.ToImmutableDictionary(e => e.Id), "interface", true)));
    }

    private static Layout Only(string primary, bool hdr = false) =>
        new(primary, new[] { "desktop", "tv", "virtual" }.ToImmutableDictionary(id => id,
            id => new ScreenState(id == primary, id == primary && hdr)));

    private static Device Displays() => Device("displays", "windows", DeviceCategory.Session,
        "Windows 显示拓扑与 HDR", "DisplayConfig · Advanced Color", Writeable(new DisplayTopology([
            new("desktop", "M10S OLED", 2560, 1440, 480, true),
            new("tv", "LG OLED TV", 3840, 2160, 120, true),
            new("virtual", "GameViewer · 远程虚拟屏", 2560, 1440, 120, false)
        ], Only("desktop"))));

    private static ImmutableArray<Scene> Scenes() =>
    [
        new("fps", "竞技射击 · FPS", [
            new("mouse", new SetPollingRate(8000)),
            new("he", new SetPollingRate(8000)),
            new("headset", new SetAnc(AncMode.NoiseCancel)),
            new("audio", new PatchEndpoint("game", MakeDefault: true)),
            new("monitor", new SetVcp(0x10, 95))
        ], Competitive: true),
        new("studio", "监听混音 · Studio", [
            new("audio", new PatchEndpoint("speaker", 45, false, true)),
            new("monitor", new SetVcp(0x10, 60)),
            new("he", new LightsOff())
        ]),
        new("oled", "客厅影院 · OLED", [
            new("displays", new SetLayout(Only("tv", true))),
            new("audio", new PatchEndpoint("hdmi", MakeDefault: true)),
            new("system", new WakeTv())
        ]),
        new("stealth", "远程串流 · Stealth", [
            new("displays", new SetLayout(Only("virtual"))),
            new("audio", new PatchEndpoint("speaker", Muted: true)),
            new("he", new LightsOff()),
            new("mechanical", new LightsOff())
        ])
    ];
}
