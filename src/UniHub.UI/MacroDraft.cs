using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using UniHub.Shared;
using Kind = UniHub.Shared.OnboardMacroStepKind;

namespace UniHub.UI;

// A file carries only the sequence, never a target device, slot, permission or confirmation.
internal sealed record MacroDraft(ImmutableArray<OnboardMacroStep> Steps, OnboardMacroRepeatMode RepeatMode)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter<OnboardMacroStepKind>(allowIntegerValues: false),
            new JsonStringEnumConverter<OnboardMacroRepeatMode>(allowIntegerValues: false) }
    };

    public string Export() => JsonSerializer.Serialize(this, Json);
    public static MacroDraft Import(string json, OnboardMacroCapabilities caps, int index)
    {
        var draft = JsonSerializer.Deserialize<MacroDraft>(json, Json);
        if (draft == null || !caps.Accepts(index, draft.Steps, draft.RepeatMode)) throw new JsonException();
        return draft;
    }

    public static ImmutableArray<OnboardMacroStep> Combo(IEnumerable<ushort> modifiers, ushort key)
    {
        var held = modifiers.ToArray();
        return [.. held.Select(k => KeyStep(Kind.KeyDown, k)), KeyStep(Kind.KeyTap, key),
            .. held.Reverse().Select(k => KeyStep(Kind.KeyUp, k))];
    }

    public static OnboardMacroStep KeyStep(Kind kind, ushort key) => new(kind, key, Label(key));
    public static string Label(ushort key) => Keys.FirstOrDefault(k => k.Usage == key).Caption ?? $"HID {key}";
    public static ushort Usage(int virtualKey, bool extended, uint scanCode) => virtualKey switch
    {
        16 => (ushort)(scanCode == 54 ? 229 : 225),
        17 => (ushort)(extended ? 228 : 224),
        18 => (ushort)(extended ? 230 : 226),
        13 when extended => 88,
        _ => Keys.FirstOrDefault(k => k.VirtualKey == virtualKey).Usage
    };

    public static readonly (int VirtualKey, ushort Usage, string Caption)[] Keys =
    [
        .. Enumerable.Range(0, 26).Select(i => (65 + i, (ushort)(4 + i), ((char)('A' + i)).ToString())),
        .. Enumerable.Range(0, 10).Select(i => (48 + i, (ushort)(i == 0 ? 39 : 29 + i), i.ToString())),
        .. Enumerable.Range(1, 24).Select(i => (111 + i, (ushort)((i <= 12 ? 57 : 91) + i), $"F{i}")),
        (13, 40, "Enter"), (27, 41, "Esc"), (8, 42, "Backspace"), (9, 43, "Tab"), (32, 44, "Space"),
        (189, 45, "-"), (187, 46, "="), (219, 47, "["), (221, 48, "]"), (220, 49, "\\"),
        (186, 51, ";"), (222, 52, "'"), (192, 53, "`"), (188, 54, ","), (190, 55, "."), (191, 56, "/"),
        (20, 57, "Caps Lock"), (44, 70, "PrtSc"), (145, 71, "Scroll Lock"), (19, 72, "Pause"),
        (45, 73, "Ins"), (36, 74, "Home"), (33, 75, "Page Up"), (46, 76, "Del"), (35, 77, "End"),
        (34, 78, "Page Down"), (39, 79, "→"), (37, 80, "←"), (40, 81, "↓"), (38, 82, "↑"),
        (144, 83, "Num Lock"), (111, 84, "Num /"), (106, 85, "Num *"), (109, 86, "Num -"),
        (107, 87, "Num +"), (-1, 88, "Num Enter"), (110, 99, "Num ."),
        .. Enumerable.Range(0, 10).Select(i => (96 + i, (ushort)(i == 0 ? 98 : 88 + i), $"Num {i}")),
        (162, 224, "Ctrl"), (160, 225, "Shift"), (164, 226, "Alt"), (91, 227, "Win"),
        (163, 228, "R Ctrl"), (161, 229, "R Shift"), (165, 230, "R Alt"), (92, 231, "R Win")
    ];
}

// This class sees only events forwarded by the focused recording control. A partial chord is
// discarded on focus loss or overflow, so a draft can never strand a modifier on the MCU.
internal sealed class MacroCapture(int capacity, int? delay)
{
    readonly HashSet<ushort> held = [];
    readonly List<OnboardMacroStep> steps = [];
    int complete;
    long previous;
    public int Count => steps.Count;
    public ImmutableArray<OnboardMacroStep> Finished => [.. steps.Take(complete)];

    // null uses elapsed time, 0 disables delays, positive values specify fixed milliseconds.
    public bool Append(ushort key, bool down, long nowMs)
    {
        if (key == 0 || held.Contains(key) == down) return true;
        int ms = delay ?? (int)Math.Clamp(nowMs - previous, 1, 60000);
        bool gap = steps.Count > 0 && ms > 0;
        if (steps.Count + (gap ? 2 : 1) > capacity) return false;
        if (gap) steps.Add(new(Kind.DelayMs, DelayMs: ms));
        if (down) held.Add(key); else held.Remove(key);
        steps.Add(MacroDraft.KeyStep(down ? Kind.KeyDown : Kind.KeyUp, key));
        if (held.Count == 0) complete = steps.Count;
        previous = nowMs;
        return true;
    }
}
