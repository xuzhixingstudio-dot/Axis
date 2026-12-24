using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.UI;

// Pure pointer editing rules: only requests the hardware can store are ever built.
internal static class PointerTuning
{
    public const double MaxOffset = 280, MinSpeed = .1, MaxSpeed = 6, MinGap = 2;
    public const int MaxAngle = 44, MinLift = 2, MaxLift = 26;

    /// <summary>Shapes of the three fixed modes. They are drawn as a guide and seed a custom curve; the firmware owns the real ones.</summary>
    public static ImmutableArray<SensitivityNode> Shape(SensitivityStyle style) => style switch
    {
        SensitivityStyle.Natural => [new(0, 1), new(11, 1.45), new(20, 1.5), new(35, 1.5), new(100, 1.5)],
        SensitivityStyle.Jump => [new(0, 1), new(9, 1), new(21, 1.5), new(24, 1.5), new(100, 1.5)],
        _ => [new(0, 1), new(20, 1.1), new(40, 1.2), new(70, 1.35), new(100, 1.5)]
    };

    public static bool Valid(ImmutableArray<SensitivityNode> nodes) => !nodes.IsDefault && nodes.Length is >= 3 and <= 5 && nodes[0].Offset == 0 &&
        nodes.All(n => n.Speed is >= MinSpeed and <= MaxSpeed && n.Offset is >= 0 and <= MaxOffset) &&
        nodes.Zip(nodes.Skip(1)).All(p => p.Second.Offset - p.First.Offset >= MinGap);

    /// <summary>Reduce a 250-point curve read from the device to editable nodes, so editing starts from what is stored.</summary>
    public static ImmutableArray<SensitivityNode> Nodes(SensitivityCurve? curve)
    {
        if (curve == null) return Shape(SensitivityStyle.Classic);
        if (Valid(curve.Nodes)) return curve.Nodes;
        if (curve.Mode != SensitivityStyle.Custom || curve.Samples.IsDefault || curve.Samples.Length < 2) return Shape(curve.Mode);
        // The curve holds its last value after the final node. Stop where it stops changing.
        int last = curve.Samples.Length - 1;
        while (last > 8 && Math.Abs(curve.Samples[last - 1] - curve.Samples[^1]) < .0005f) last--;
        return [.. Enumerable.Range(0, 5).Select(i => last * i / 4)
            .Select(x => new SensitivityNode(x, Math.Clamp(Math.Round(curve.Samples[x], 2), MinSpeed, MaxSpeed)))];
    }

    /// <summary>Move one node without crossing its neighbours. The first node stays at zero speed offset.</summary>
    public static ImmutableArray<SensitivityNode> Move(ImmutableArray<SensitivityNode> nodes, int index, double offset, double speed)
    {
        double low = index == 0 ? 0 : nodes[index - 1].Offset + MinGap;
        double high = index == 0 ? 0 : index == nodes.Length - 1 ? MaxOffset : nodes[index + 1].Offset - MinGap;
        return nodes.SetItem(index, new(Math.Clamp(Math.Round(offset), low, Math.Max(low, high)), Math.Clamp(Math.Round(speed, 2), MinSpeed, MaxSpeed)));
    }

    /// <summary>Five nodes at most: split the widest gap. Three at least: drop the node before the last.</summary>
    public static ImmutableArray<SensitivityNode> Add(ImmutableArray<SensitivityNode> nodes)
    {
        if (nodes.Length >= 5) return nodes;
        int i = Enumerable.Range(1, nodes.Length - 1).MaxBy(n => nodes[n].Offset - nodes[n - 1].Offset);
        var (a, b) = (nodes[i - 1], nodes[i]);
        return b.Offset - a.Offset < 2 * MinGap ? nodes
            : nodes.Insert(i, new(Math.Round((a.Offset + b.Offset) / 2), Math.Round((a.Speed + b.Speed) / 2, 2)));
    }
    public static ImmutableArray<SensitivityNode> Remove(ImmutableArray<SensitivityNode> nodes) => nodes.Length <= 3 ? nodes : nodes.RemoveAt(nodes.Length - 2);

    // Fixed modes carry no samples. Switching off repeats the stored mode and nodes; a live reading has no nodes.
    public static SensitivityCurve Request(SensitivityCurve stored, SensitivityStyle style, ImmutableArray<SensitivityNode> nodes) =>
        style == SensitivityStyle.Custom ? new(true, style, []) { Nodes = nodes } : new(true, style, []);
    public static SensitivityCurve Off(SensitivityCurve stored) => new(false, stored.Mode, []) { Nodes = stored.Nodes };

    /// <summary>Monotone cubic through the nodes, matching how the driver samples a custom curve.</summary>
    public static double Speed(ImmutableArray<SensitivityNode> n, double x) =>
        MonotoneCubic.At(n.Select(p => p.Offset).ToArray(), n.Select(p => p.Speed).ToArray(), x);

    // Tracking: the firmware ignores inactive fields, so they are carried over unchanged.
    public static SensorTracking Enable(SensorTracking t, bool on) => t with { Enabled = on };
    public static SensorTracking Asymmetric(SensorTracking t, bool on) => t with { Enabled = true, Asymmetric = on };
    public static SensorTracking Distance(SensorTracking t, int distance) => t with { Enabled = true, Distance = Math.Clamp(distance, 1, 3) };
    /// <summary>Landing always stays below lift, whichever of the two moved.</summary>
    public static SensorTracking Lift(SensorTracking t, int lift)
    {
        lift = Math.Clamp(lift, MinLift, MaxLift);
        return t with { Enabled = true, Asymmetric = true, Lift = lift, Landing = Math.Min(t.Landing, lift - 1) };
    }
    public static SensorTracking Landing(SensorTracking t, int landing)
    {
        landing = Math.Clamp(landing, 1, MaxLift - 1);
        return t with { Enabled = true, Asymmetric = true, Landing = landing, Lift = Math.Max(t.Lift, landing + 1) };
    }

    /// <summary>The policy takes over from the desktop rate, so the mouse must already run at it.</summary>
    public static string? CheckPolling(PollingSettings s, int? currentHz) => s.GameHz < s.DesktopHz ? Loc.GamePollingCannotBeLowerThanDesktop.Text :
        currentHz == null ? Loc.ReadFailed.Text : currentHz != s.DesktopHz ? Loc.SetCurrentPollingToTheDesktopRate.Format(s.DesktopHz) : null;

    public static string? CheckBinding(PointerBinding b, PointerPro? pro = null) => b switch
    {
        _ when !b.ValidKeyFields() => Loc.ChooseAKey.Text,
        _ when pro != null && b.RemovesLastClick(pro) => Loc.ShortcutLastClick.Text,
        { Button: PointerButton.Left, Shift: false } when pro == null && b is not { Action: ButtonAction.Mouse, Code: 1 } => Loc.ShortcutLastClick.Text,
        { Action: ButtonAction.HyperShift, Shift: true } => Loc.TheLayerKeyMustBeOnThe.Text,
        { Action: ButtonAction.Mouse, Code: not (>= 1 and <= 5 or 9 or 10) } => Loc.ChooseAMouseAction.Text,
        { Action: ButtonAction.Media } when Media.All(m => m.Code != b.Code) => Loc.ChooseAMediaAction.Text,
        { Action: ButtonAction.DpiClutch } when b.Code is < 100 or > 50000 || b.Y is < 100 or > 50000 => Loc.TemporaryDPIRange10050000.Text,
        _ => null
    };

    public static ImmutableArray<(int Code, string Name)> Mouse =>
        [(1, Loc.PointerTuningLeftClick.Text), (2, Loc.PointerTuningRightClick.Text), (3, Loc.MiddleClick.Text), (4, Loc.Back.Text), (5, Loc.Forward.Text), (9, Loc.ScrollUp.Text), (10, Loc.ScrollDown.Text)];
    // Consumer page usages.
    public static ImmutableArray<(int Code, string Name)> Media =>
        [(0xCD, Loc.PlayPause.Text), (0xB5, Loc.NextTrack.Text), (0xB6, Loc.PreviousTrack.Text), (0xB7, Loc.Stop.Text), (0xE2, Loc.Mute.Text), (0xE9, Loc.VolumeUp.Text), (0xEA, Loc.VolumeDown.Text)];
    // Keyboard page usages 0x04–0x73, limited to keys that have a common name.
    public static ImmutableArray<(int Code, string Name)> Keys => [
        .. Enumerable.Range(0, 26).Select(i => (4 + i, ((char)('A' + i)).ToString())),
        .. Enumerable.Range(1, 9).Select(i => (29 + i, i.ToString())), (39, "0"),
        (40, "Enter"), (41, "Esc"), (42, "Backspace"), (43, "Tab"), (44, Loc.Space.Text), (45, "-"), (46, "="), (47, "["), (48, "]"), (49, "\\"),
        (51, ";"), (52, "'"), (53, "`"), (54, ","), (55, "."), (56, "/"), (57, "Caps Lock"),
        .. Enumerable.Range(1, 12).Select(i => (57 + i, $"F{i}")),
        (70, "Print Screen"), (71, "Scroll Lock"), (72, "Pause"), (73, "Insert"), (74, "Home"), (75, "Page Up"), (76, "Delete"), (77, "End"), (78, "Page Down"),
        (79, "→"), (80, "←"), (81, "↓"), (82, "↑"), .. Enumerable.Range(13, 12).Select(i => (91 + i, $"F{i}"))];

    public static ImmutableArray<(int Code, string Name)> Choices(ButtonAction action)
    {
        if (action != ButtonAction.Key) return action switch
        { ButtonAction.Mouse => Mouse, ButtonAction.Media => Media, _ => [] };
        var names = Keys.ToDictionary(k => k.Code, k => k.Name);
        return [.. Enumerable.Range(4, 252).Select(code => (code, names.TryGetValue(code, out var name)
            ? name : MacroDraft.Label((ushort)code)))];
    }

    public static IEnumerable<(KeyModifiers Bit, string Name)> Modifiers()
    {
        string[] names = ["Ctrl", "Shift", "Alt", "Win"];
        for (int i = 0; i < 8; i++)
            yield return ((KeyModifiers)(1 << i), (i < 4 ? Loc.ShortcutLeft : Loc.ShortcutRight).Format(names[i % 4]));
    }

    private static string Shortcut(PointerBinding binding)
    {
        var held = Modifiers().Where(m => binding.Modifiers.HasFlag(m.Bit)).Select(m => m.Name);
        var key = Keys.FirstOrDefault(k => k.Code == binding.Code).Name ?? MacroDraft.Label((ushort)binding.Code);
        return string.Join(" + ", held.Append(key));
    }

    public static string Describe(PointerBinding? b) => b switch
    {
        null => Loc.Pending.Text,
        { Action: ButtonAction.Key } => Shortcut(b),
        { Action: ButtonAction.DpiClutch } => Loc.TemporaryDPI.Format(b.Code, b.Y),
        _ when Choices(b.Action) is { IsEmpty: false } list => list.FirstOrDefault(c => c.Code == b.Code).Name ?? $"{ConsoleLabels.Action(b.Action)} {b.Code}",
        _ => ConsoleLabels.Action(b.Action)
    };
}
