using System.Collections.Immutable;
using UniHub.Core;
using UniHub.Shared;

namespace UniHub.MockSandbox;

internal static partial class Catalog
{
    private static Device Mouse() => Device("mouse", "razer", DeviceCategory.Pointer, "轻量竞技鼠标",
        "Razer Viper V4 Pro", Read(new Battery(84, false)),
        Writeable(new Dpi([400, 800, 1600, 3200, 6400], 1, new(100, 50000, 1))
            { YStages = [400, 800, 1600, 3200, 6400] }), Writeable(new PollingRate(1000, [125,500,1000,2000,4000,8000], "2.4 GHz")),
        Writeable(Pointer()),
        Writeable(new MouseSensor(new(1, true, false, 0, false))), Writeable(new PowerManagement(5, 15)),
        Firmware("1.03.02"), Writeable(new DeclarativeControls([
            new(ControlPolicy.DockLight, "底座充电指示灯", Primitive.EnumSelect, new ChoiceValue("charging"),
                Options: ["off", "charging", "always"]),
            new(ControlPolicy.Calibration, "表面校准度", Primitive.ReadonlyGauge, new NumberValue(96), new(0, 100, 1))
        ])));

    private static Device Headset()
    {
        int[] hz = [31, 63, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];
        ImmutableArray<EqBand> Bands(params int[] gains) =>
            [.. hz.Select((f, i) => new EqBand(f, gains[i], 1.4m))];
        var presets = new Dictionary<string, ImmutableArray<EqBand>>
        {
            ["平直"] = Bands(0, 0, 0, 0, 0, 0, 0, 0, 0, 0),
            ["脚步"] = Bands(-4, -3, -2, -1, 0, 2, 4, 3, 1, 0),
            ["人声"] = Bands(-2, -2, 0, 1, 2, 3, 2, 1, 0, 0),
            ["影院"] = Bands(4, 3, 2, 0, -1, 0, 1, 2, 3, 2)
        }.ToImmutableDictionary();
        return Device("headset", "sony", DeviceCategory.Audio, "无线降噪耳机", "Sony INZONE H9 II",
            Read(new Battery(71, false)), Writeable(new Anc(AncMode.Ambient)), Writeable(new AmbientSound(12, true)), Writeable(new AudioBalance(0)),
            Writeable(new Eq(presets["平直"], presets)), Firmware("2.01"));
    }

    private static Device Controller() => Device("pad", "sony", DeviceCategory.Controller, "精英无线手柄",
        "Sony DualSense Edge", Read(new Battery(63, true)), Writeable(new GamepadTuning(5, 5, 70)),
        Writeable(new AdaptiveTrigger(TriggerMode.Light, TriggerMode.Light)));

    private static Rgb Lighting(string bridge)
    {
        ImmutableArray<uint> palette = [0xEEE9DF, 0x9EB2BD, 0x7F9084, 0xB58D70, 0x313840];
        return new(Enum.GetValues<Zone>().ToImmutableDictionary(z => z, z => palette[(int)z]), 35, palette, bridge);
    }

    private static Device Keyboard(bool magnetic)
    {
        List<Slot> slots =
        [
            Writeable(new OnboardRemap(ImmutableDictionary<LayerKey, Key>.Empty, false)),
            Writeable(Lighting("Onboard RGB")), Writeable(new OnboardProfile(1, 5)),
            Writeable(new SwitchDebounce(5, new(1, 20, 1))), Firmware("3.02")
        ];
        if (!magnetic)
        {
            slots.Add(Read(new Battery(89, false)));
            return Device("mechanical", "generic", DeviceCategory.Keyboard, "标准 75% 机械键盘",
                "Mechanical 75% · Wireless", [.. slots]);
        }

        slots.Add(Writeable(Matrix()));
        slots.Add(Polling("USB · Wired"));
        slots.Add(Writeable(new RapidTrigger(new(false, new(1.5m, 0.15m, 0.15m, 0.05m, 0.05m),
            ImmutableDictionary<Zone, Travel>.Empty, ImmutableDictionary<Key, Travel>.Empty), true,
            "竞技预警 · 请核对赛事要求，板载 SOCD 仅允许关闭")));
        slots.Add(Writeable(new DeclarativeControls([
            new(ControlPolicy.SleepLight, "休眠灯效", Primitive.Toggle, new ToggleValue(false)),
            new(ControlPolicy.Brightness, "指示灯亮度", Primitive.NumberRange, new NumberValue(30), new(0, 100, 5)),
            new(ControlPolicy.LightingMode, "指示灯模式", Primitive.Segmented, new ChoiceValue("solid"),
                Options: ["solid", "breathing"]),
            new(ControlPolicy.Accent, "指示灯颜色", Primitive.ColorSwatch, new ColorValue(0x9EB2BD))
        ])));
        return Device("he", "asus", DeviceCategory.Keyboard, "75% 有线磁轴键盘",
            "ASUS ROG Falchion Ace 75 HE", [.. slots]);
    }
}
