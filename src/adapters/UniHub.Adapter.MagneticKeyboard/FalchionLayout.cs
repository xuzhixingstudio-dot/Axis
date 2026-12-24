using System.Collections.Immutable;

namespace UniHub.Adapter.MagneticKeyboard;

public sealed record FalchionKeyPosition(int Row, int Column, int X, int Width, string Code, string Label,
    byte? HidUsage, ushort Index, ushort? FnIndex, bool FnAssignable, int Height = 38)
{
    public decimal WidthUnits => (Width + 8) / 46m;
}

public static class FalchionLayout
{
    // Gear Link 7293 U2 and $2. Coordinates are in the vendor's 46-unit pitch.
    // Fn and Copilot have no single keyboard-page usage on Windows.
    public static ImmutableArray<FalchionKeyPosition> Ansi { get; } =
    [
        new(0, 0, 0, 38, "Escape", "Esc", 41, 110, 40814, false),
        new(0, 1, 56, 38, "F1", "F1", 58, 112, 40816, true),
        new(0, 2, 102, 38, "F2", "F2", 59, 113, 40817, true),
        new(0, 3, 148, 38, "F3", "F3", 60, 114, 40818, true),
        new(0, 4, 194, 38, "F4", "F4", 61, 115, 40819, true),
        new(0, 5, 252, 38, "F5", "F5", 62, 116, 40820, false),
        new(0, 6, 298, 38, "F6", "F6", 63, 117, 40821, false),
        new(0, 7, 344, 38, "F7", "F7", 64, 118, 40822, false),
        new(0, 8, 390, 38, "F8", "F8", 65, 119, 40823, false),
        new(0, 9, 448, 38, "F9", "F9", 66, 120, 40824, false),
        new(0, 10, 494, 38, "F10", "F10", 67, 121, 40825, false),
        new(0, 11, 540, 38, "F11", "F11", 68, 122, 40826, false),
        new(0, 12, 586, 38, "F12", "F12", 69, 123, 40827, false),
        new(0, 13, 644, 38, "Home", "Home", 74, 80, 40784, true),
        new(0, 14, 690, 38, "End", "End", 77, 81, 40785, true),
        new(1, 0, 0, 38, "Backquote", "`", 53, 1, 40705, true),
        new(1, 1, 46, 38, "Digit1", "1", 30, 2, 40706, false),
        new(1, 2, 92, 38, "Digit2", "2", 31, 3, 40707, false),
        new(1, 3, 138, 38, "Digit3", "3", 32, 4, 40708, false),
        new(1, 4, 184, 38, "Digit4", "4", 33, 5, 40709, false),
        new(1, 5, 230, 38, "Digit5", "5", 34, 6, 40710, false),
        new(1, 6, 276, 38, "Digit6", "6", 35, 7, 40711, false),
        new(1, 7, 322, 38, "Digit7", "7", 36, 8, 40712, true),
        new(1, 8, 368, 38, "Digit8", "8", 37, 9, 40713, true),
        new(1, 9, 414, 38, "Digit9", "9", 38, 10, 40714, true),
        new(1, 10, 460, 38, "Digit0", "0", 39, 11, 40715, true),
        new(1, 11, 506, 38, "Minus", "-", 45, 12, 40716, true),
        new(1, 12, 552, 38, "Equal", "=", 46, 13, 40717, true),
        new(1, 13, 598, 84, "Backspace", "Backspace", 42, 15, 40719, true),
        new(1, 14, 690, 38, "Insert", "Insert", 73, 75, 40779, false),
        new(2, 0, 0, 54, "Tab", "Tab", 43, 16, 40720, true),
        new(2, 1, 62, 38, "KeyQ", "Q", 20, 17, 40721, true),
        new(2, 2, 108, 38, "KeyW", "W", 26, 18, 40722, true),
        new(2, 3, 154, 38, "KeyE", "E", 8, 19, 40723, true),
        new(2, 4, 200, 38, "KeyR", "R", 21, 20, 40724, true),
        new(2, 5, 246, 38, "KeyT", "T", 23, 21, 40725, true),
        new(2, 6, 292, 38, "KeyY", "Y", 28, 22, 40726, true),
        new(2, 7, 338, 38, "KeyU", "U", 24, 23, 40727, true),
        new(2, 8, 384, 38, "KeyI", "I", 12, 24, 40728, true),
        new(2, 9, 430, 38, "KeyO", "O", 18, 25, 40729, true),
        new(2, 10, 476, 38, "KeyP", "P", 19, 26, 40730, false),
        new(2, 11, 522, 38, "BracketLeft", "[", 47, 27, 40731, false),
        new(2, 12, 568, 38, "BracketRight", "]", 48, 28, 40732, false),
        new(2, 13, 614, 68, "Backslash", "\\", 49, 29, 40733, true),
        new(2, 14, 690, 38, "Delete", "Delete", 76, 76, 40780, false),
        new(3, 0, 0, 74, "CapsLock", "Caps", 57, 30, 40734, false),
        new(3, 1, 82, 38, "KeyA", "A", 4, 31, 40735, true),
        new(3, 2, 128, 38, "KeyS", "S", 22, 32, 40736, true),
        new(3, 3, 174, 38, "KeyD", "D", 7, 33, 40737, true),
        new(3, 4, 220, 38, "KeyF", "F", 9, 34, 40738, true),
        new(3, 5, 266, 38, "KeyG", "G", 10, 35, 40739, true),
        new(3, 6, 312, 38, "KeyH", "H", 11, 36, 40740, true),
        new(3, 7, 358, 38, "KeyJ", "J", 13, 37, 40741, true),
        new(3, 8, 404, 38, "KeyK", "K", 14, 38, 40742, true),
        new(3, 9, 450, 38, "KeyL", "L", 15, 39, 40743, true),
        new(3, 10, 496, 38, "Semicolon", ";", 51, 40, 40744, true),
        new(3, 11, 542, 38, "Quote", "'", 52, 41, 40745, true),
        new(3, 12, 588, 94, "Enter", "Enter", 40, 43, 40747, true),
        new(3, 13, 690, 38, "PageUp", "PageUp", 75, 85, 40789, true),
        new(4, 0, 0, 97, "ShiftLeft", "Shift", 225, 44, 40748, false),
        new(4, 1, 105, 38, "KeyZ", "Z", 29, 46, 40750, true),
        new(4, 2, 151, 38, "KeyX", "X", 27, 47, 40751, true),
        new(4, 3, 197, 38, "KeyC", "C", 6, 48, 40752, true),
        new(4, 4, 243, 38, "KeyV", "V", 25, 49, 40753, true),
        new(4, 5, 289, 38, "KeyB", "B", 5, 50, 40754, true),
        new(4, 6, 335, 38, "KeyN", "N", 17, 51, 40755, true),
        new(4, 7, 381, 38, "KeyM", "M", 16, 52, 40756, true),
        new(4, 8, 427, 38, "Comma", ",", 54, 53, 40757, true),
        new(4, 9, 473, 38, "Period", ".", 55, 54, 40758, true),
        new(4, 10, 519, 38, "Slash", "/", 56, 55, 40759, true),
        new(4, 11, 565, 71, "ShiftRight", "Shift", 229, 57, 40761, false),
        new(4, 12, 644, 38, "ArrowUp", "↑", 82, 83, 40787, false),
        new(4, 13, 690, 38, "PageDown", "PageDown", 78, 86, 40790, true),
        new(5, 0, 0, 51, "ControlLeft", "Ctrl", 224, 58, 40762, false),
        new(5, 1, 59, 51, "MetaLeft", "Win", 227, 59, 40763, false),
        new(5, 2, 118, 51, "AltLeft", "Alt", 226, 60, 40764, false),
        new(5, 3, 177, 275, "Space", "Space", 44, 61, 40765, true),
        new(5, 4, 460, 38, "AltRight", "Alt", 230, 62, 40766, false),
        new(5, 5, 506, 38, "FN", "Fn", null, 159, 40863, false),
        new(5, 6, 552, 38, "Copilot", "Copilot", null, 211, null, false),
        new(5, 7, 598, 38, "ArrowLeft", "←", 80, 79, 40783, false),
        new(5, 8, 644, 38, "ArrowDown", "↓", 81, 84, 40788, false),
        new(5, 9, 690, 38, "ArrowRight", "→", 79, 89, 40793, false),
    ];

    public static ImmutableArray<FalchionKeyPosition> Iso { get; } = BuildIso();

    private static ImmutableArray<FalchionKeyPosition> BuildIso()
    {
        var keys = ImmutableArray.CreateBuilder<FalchionKeyPosition>();
        foreach (var key in Ansi)
        {
            switch (key.Code)
            {
                case "Backslash":
                    keys.Add(new(2, 13, 612, 72, "Enter", "Enter", 40, 43, 40747, true, 86));
                    break;
                case "Enter":
                    keys.Add(new(3, 12, 588, 38, "UK_HashTilde", "#", 50, 42, 40746, true));
                    break;
                case "ShiftLeft":
                    keys.Add(key with { Width = 51 });
                    keys.Add(new(4, 1, 59, 38, "IntlBackslash", "\\", 100, 45, 40749, true));
                    break;
                default:
                    keys.Add(key.Row == 4 ? key with { Column = key.Column + 1 } : key);
                    break;
            }
        }
        return keys.ToImmutable();
    }
}
