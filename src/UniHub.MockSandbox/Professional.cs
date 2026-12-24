using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.MockSandbox;

internal static partial class Catalog
{
    private static KeyboardMatrix Matrix()
    {
        static MatrixKey Key(ushort id, string label, int row, int column, int x, int width, bool fn) =>
            new(id, label, row, column, (width + 8) / 46m, 1.4m, .2m, .2m, .15m, .15m, true, false,
                id, fn ? id : null, fn, x / 46m, false);
        ImmutableArray<MatrixKey> keys =
        [
            Key(110, "Esc", 0, 0, 0, 38, false),
            Key(112, "F1", 0, 1, 56, 38, true),
            Key(113, "F2", 0, 2, 102, 38, true),
            Key(114, "F3", 0, 3, 148, 38, true),
            Key(115, "F4", 0, 4, 194, 38, true),
            Key(116, "F5", 0, 5, 252, 38, false),
            Key(117, "F6", 0, 6, 298, 38, false),
            Key(118, "F7", 0, 7, 344, 38, false),
            Key(119, "F8", 0, 8, 390, 38, false),
            Key(120, "F9", 0, 9, 448, 38, false),
            Key(121, "F10", 0, 10, 494, 38, false),
            Key(122, "F11", 0, 11, 540, 38, false),
            Key(123, "F12", 0, 12, 586, 38, false),
            Key(80, "Home", 0, 13, 644, 38, true),
            Key(81, "End", 0, 14, 690, 38, true),
            Key(1, "`", 1, 0, 0, 38, true),
            Key(2, "1", 1, 1, 46, 38, false),
            Key(3, "2", 1, 2, 92, 38, false),
            Key(4, "3", 1, 3, 138, 38, false),
            Key(5, "4", 1, 4, 184, 38, false),
            Key(6, "5", 1, 5, 230, 38, false),
            Key(7, "6", 1, 6, 276, 38, false),
            Key(8, "7", 1, 7, 322, 38, true),
            Key(9, "8", 1, 8, 368, 38, true),
            Key(10, "9", 1, 9, 414, 38, true),
            Key(11, "0", 1, 10, 460, 38, true),
            Key(12, "-", 1, 11, 506, 38, true),
            Key(13, "=", 1, 12, 552, 38, true),
            Key(15, "Backspace", 1, 13, 598, 84, true),
            Key(75, "Insert", 1, 14, 690, 38, false),
            Key(16, "Tab", 2, 0, 0, 54, true),
            Key(17, "Q", 2, 1, 62, 38, true),
            Key(18, "W", 2, 2, 108, 38, true),
            Key(19, "E", 2, 3, 154, 38, true),
            Key(20, "R", 2, 4, 200, 38, true),
            Key(21, "T", 2, 5, 246, 38, true),
            Key(22, "Y", 2, 6, 292, 38, true),
            Key(23, "U", 2, 7, 338, 38, true),
            Key(24, "I", 2, 8, 384, 38, true),
            Key(25, "O", 2, 9, 430, 38, true),
            Key(26, "P", 2, 10, 476, 38, false),
            Key(27, "[", 2, 11, 522, 38, false),
            Key(28, "]", 2, 12, 568, 38, false),
            Key(29, "\\", 2, 13, 614, 68, true),
            Key(76, "Delete", 2, 14, 690, 38, false),
            Key(30, "Caps", 3, 0, 0, 74, false),
            Key(31, "A", 3, 1, 82, 38, true),
            Key(32, "S", 3, 2, 128, 38, true),
            Key(33, "D", 3, 3, 174, 38, true),
            Key(34, "F", 3, 4, 220, 38, true),
            Key(35, "G", 3, 5, 266, 38, true),
            Key(36, "H", 3, 6, 312, 38, true),
            Key(37, "J", 3, 7, 358, 38, true),
            Key(38, "K", 3, 8, 404, 38, true),
            Key(39, "L", 3, 9, 450, 38, true),
            Key(40, ";", 3, 10, 496, 38, true),
            Key(41, "'", 3, 11, 542, 38, true),
            Key(43, "Enter", 3, 12, 588, 94, true),
            Key(85, "PageUp", 3, 13, 690, 38, true),
            Key(44, "Shift", 4, 0, 0, 97, false),
            Key(46, "Z", 4, 1, 105, 38, true),
            Key(47, "X", 4, 2, 151, 38, true),
            Key(48, "C", 4, 3, 197, 38, true),
            Key(49, "V", 4, 4, 243, 38, true),
            Key(50, "B", 4, 5, 289, 38, true),
            Key(51, "N", 4, 6, 335, 38, true),
            Key(52, "M", 4, 7, 381, 38, true),
            Key(53, ",", 4, 8, 427, 38, true),
            Key(54, ".", 4, 9, 473, 38, true),
            Key(55, "/", 4, 10, 519, 38, true),
            Key(57, "Shift", 4, 11, 565, 71, false),
            Key(83, "↑", 4, 12, 644, 38, false),
            Key(86, "PageDown", 4, 13, 690, 38, true),
            Key(58, "Ctrl", 5, 0, 0, 51, false),
            Key(59, "Win", 5, 1, 59, 51, false),
            Key(60, "Alt", 5, 2, 118, 51, false),
            Key(61, "Space", 5, 3, 177, 275, true),
            Key(62, "Alt", 5, 4, 460, 38, false),
            Key(159, "Fn", 5, 5, 506, 38, false),
            Key(211, "Copilot", 5, 6, 552, 38, false),
            Key(79, "←", 5, 7, 598, 38, false),
            Key(84, "↓", 5, 8, 644, 38, false),
            Key(89, "→", 5, 9, 690, 38, false),
        ];
        ImmutableArray<byte>[] speeds = [[30,255], [42,30,15], [62,31,18], [22,15,8], [85,62,35,60],
            [120,100,80], [25,15,10], [20,15,12], [12,10,7], [27,20,14]];
        return new(keys, KeyboardEffect.Static, [.. Enum.GetValues<KeyboardEffect>().Select((e,i) =>
            new EffectBank(e, speeds[i][0], 0, i is 0 or 2 or 4 ? false : null, 0xA9C9FF, 85, speeds[i]))],
            new(0, 15, Enum.GetValues<Swipe>().ToImmutableDictionary(s => s, s => 80 + (int)s)), new(1, 7), 1);
    }

    private static PointerPro Pointer() => new("1.02", true, "Green", new(true, -3), new(true, true, 2, 15, 11),
        new(true, SensitivityStyle.Custom, [.. Enumerable.Range(0,250).Select(i => 1 + i / 500f)])
            { Nodes = [new(0,1), new(50,1.25), new(100,1.5)] },
        [.. from b in Enum.GetValues<PointerButton>() from shift in new[] { false, true }
            select new PointerBinding(b, shift, b == PointerButton.BottomDpi ? ButtonAction.DpiCycleUp : ButtonAction.Mouse, (int)b)],
        new(false, 1000, 8000), new[] { "Rotation", "SmartTracking", "DynamicSensitivity", "Buttons", "HyperShift" }
            .ToImmutableDictionary(k => k, _ => "Mock"), true);

    private static GameAudio Profiles()
    {
        ImmutableArray<EqProfile> presets = [
            new("Flat", EqPreset.Flat, [0,0,0,0,0,0,0,0,0,0]),
            new("FPS-1", EqPreset.Fps1, [-6,-2,2,3,2,0,2,3,1,-2]),
            new("FPS-2", EqPreset.Fps2, [-6,-3,-1,0,1,2,3,1,-1,-3]),
            new("Bass Boost", EqPreset.BassBoost, [12,12,8,0,0,0,0,0,0,0])];
        return new("mic", 65, false, true, true, "Windows Sonic", [31.5m,63,125,250,500,1000,2000,4000,8000,16000],
            presets, presets[0], [new("cs2", PicturePreset.FpsPro, AncMode.NoiseCancel, 50, presets[1])]);
    }

    private static IEnumerable<Device> Accessories()
    {
        yield return Device("memory", "msi", DeviceCategory.System, "DDR5", "4 × 48 GB",
            Writeable(new Lighting("Mock", "四条在线", true, false)
            {
                Memory = new(4, true, true, "静态", 0x10B981)
                    { Modules = [.. Enumerable.Range(1,4).Select(i => new DimmLight(i, "静态", 0x10B981, 2))] }
            }));
        yield return Device("ulanzi", "ulanzi", DeviceCategory.Deck, "按键台", "D200",
            Writeable(new DeckControls("SharedRead", [new(0, DeckOperation.DarkRoom)], 14)),
            Read(new HidSummary([new(0,12,1,1025,1025,0),new(1,1,6,9,2,0)])));
        yield return Device("lx800", "lx800", DeviceCategory.Deck, "水冷副屏", "LX800",
            Read(new HidSummary([new(0,0xFF06,1,441,441,0),new(1,0xFF06,1,17,1025,0)])));
        yield return Device("dashboard-iii", "msi", DeviceCategory.Deck, "主板副屏", "Dashboard III",
            Read(new HidSummary([new(-1,0xFF0A,10,64,1024,0)])));
        yield return Device("tv", "lg", DeviceCategory.Display, "客厅", "LG OLED TV",
            Writeable(new DisplayNetworkControl("Active", false, 1)
            {
                Volume = 24, Muted = false, Inputs = [.. Enumerable.Range(1,4).Select(i => new ScreenInput($"HDMI_{i}", $"HDMI {i}", null))]
            }));
    }
}
