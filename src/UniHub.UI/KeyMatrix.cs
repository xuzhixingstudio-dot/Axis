using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.UI;

/// <summary>What a keycap advertises: its own trigger point, rapid trigger, a changed binding.</summary>
internal readonly record struct KeyMarks(bool OwnActuation, bool Rapid, bool Remapped);

/// <summary>Shared reading of a selection. Mixed is set when the selected keys disagree.</summary>
internal readonly record struct KeyReading(decimal Value, bool Mixed);

// Pure keyboard editing rules. No WinUI types, so the portable test project compiles this file directly.
internal static class KeyMatrix
{
    public const decimal MinActuation = .10m, MaxActuation = 3.50m, MaxDeadzone = .50m, MinRapid = .01m, MaxRapid = 2.50m;

    /// <summary>The trigger point most keys share. Ties go to the smaller value so the answer is stable.</summary>
    public static decimal CommonActuation(IEnumerable<MatrixKey> keys) =>
        keys.GroupBy(k => k.ActuationMm).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).FirstOrDefault()?.Key ?? 0;

    public static KeyMarks Marks(MatrixKey key, decimal common) => new(key.ActuationMm != common, key.RapidEnabled,
        key.NormalKey is { } normal && normal != key.KeyId);

    public static KeyReading Read(IReadOnlyList<MatrixKey> keys, Func<MatrixKey, decimal> value) =>
        keys.Count == 0 ? default : new(value(keys[0]), keys.Any(k => value(k) != value(keys[0])));

    public static ImmutableHashSet<ushort> Wasd(KeyboardMatrix matrix) =>
        [.. matrix.Keys.Where(k => k.Label is "W" or "A" or "S" or "D").Select(k => k.KeyId)];

    /// <summary>Plain click selects one key, or clears it when it is the only one. Ctrl + click toggles membership.</summary>
    public static ImmutableHashSet<ushort> Click(ImmutableHashSet<ushort> selection, ushort key, bool extend) =>
        extend ? selection.Contains(key) ? selection.Remove(key) : selection.Add(key)
            : selection.Count == 1 && selection.Contains(key) ? [] : [key];

    /// <summary>An empty selection addresses the whole board.</summary>
    public static ImmutableArray<MatrixKey> Targets(KeyboardMatrix matrix, ImmutableHashSet<ushort> selection) =>
        selection.IsEmpty ? matrix.Keys : [.. matrix.Keys.Where(k => selection.Contains(k.KeyId))];

    // The trigger point has to stay inside the live part of the stroke, on every addressed key.
    static bool Travels(decimal point, decimal top, decimal bottom) =>
        point is >= MinActuation and <= MaxActuation && point > top && point <= MaxActuation - bottom;

    public static string? CheckActuation(IEnumerable<MatrixKey> keys, decimal mm) =>
        keys.All(k => Travels(mm, k.TopDeadzoneMm, k.BottomDeadzoneMm)) ? null : Loc.ActuationMustBeBelowTheTopDead.Text;

    // Null keeps what each key already stores, so a mixed selection only changes what was actually edited.
    public static string? CheckDeadzone(IEnumerable<MatrixKey> keys, decimal? top, decimal? bottom) =>
        top is < 0 or > MaxDeadzone || bottom is < 0 or > MaxDeadzone ? Loc.DeadZoneRange0050Mm.Text :
        keys.All(k => Travels(k.ActuationMm, SetKeyDeadzone.Step(top ?? k.TopDeadzoneMm), SetKeyDeadzone.Step(bottom ?? k.BottomDeadzoneMm)))
            ? null : Loc.DeadZoneOverlapsSomeActuationPoints.Text;

    // Only keys whose stored value differs are written, so a retry resumes where a stopped batch ended.
    public static ImmutableArray<Patch> Actuation(IEnumerable<MatrixKey> keys, decimal mm) =>
        [.. keys.Where(k => k.ActuationMm != mm).Select(k => new SetKeyActuation(k.KeyId, mm, true))];

    public static ImmutableArray<Patch> Deadzone(IEnumerable<MatrixKey> keys, decimal? top, decimal? bottom) =>
        [.. from k in keys
            let t = SetKeyDeadzone.Step(top ?? k.TopDeadzoneMm)
            let b = SetKeyDeadzone.Step(bottom ?? k.BottomDeadzoneMm)
            where k.TopDeadzoneMm != t || k.BottomDeadzoneMm != b
            select new SetKeyDeadzone(k.KeyId, t, b, true)];

    /// <summary>With one shared sensitivity the hardware stores a single number, so release always follows press.</summary>
    public static ImmutableArray<Patch> Rapid(IEnumerable<MatrixKey> keys, bool? enabled, bool? continuous, bool? independent, decimal? press, decimal? release) =>
        [.. from k in keys
            let split = independent ?? k.Independent
            let p = Math.Clamp(press ?? k.RapidPressMm, MinRapid, MaxRapid)
            let next = new SetKeyRapidTrigger(k.KeyId, enabled ?? k.RapidEnabled, continuous ?? k.ContinuousRt, split, p,
                split ? Math.Clamp(release ?? k.RapidReleaseMm, MinRapid, MaxRapid) : p, true)
            where next != new SetKeyRapidTrigger(k.KeyId, k.RapidEnabled, k.ContinuousRt, k.Independent, k.RapidPressMm, k.RapidReleaseMm, true)
            select next];

    // Codes the panel itself uses for gestures. Everything else is addressed by a physical key.
    static (ushort Code, string Name)[] Special => [(0, Loc.NoAction.Text), (488, Loc.WheelUp.Text), (489, Loc.WheelDown.Text)];

    static bool Modifier(string label) => label is "Shift" or "Ctrl" or "Alt" or "Win";
    public static string Name(KeyboardMatrix matrix, MatrixKey key)
    {
        if (!Modifier(key.Label)) return key.Label;
        var twins = matrix.Keys.Where(k => k.Label == key.Label).OrderBy(k => k.XUnits).ToArray();
        return twins.Length < 2 ? key.Label : (twins[0].KeyId == key.KeyId ? Loc.KeyMatrixLeft.Text : Loc.KeyMatrixRight.Text) + key.Label;
    }

    /// <summary>Null means the firmware holds something other than a plain key there.</summary>
    public static string TargetName(KeyboardMatrix matrix, int? code) => code switch
    {
        null => Loc.AdvancedMapping.Text,
        _ when Special.FirstOrDefault(s => s.Code == code) is { Name: { } name } => name,
        _ when matrix.Keys.FirstOrDefault(k => k.KeyId == code) is { } key => Name(matrix, key),
        _ => Loc.SpecialFunction.Format(code)
    };

    static int Group(MatrixKey key) => key.Label switch
    {
        [>= 'A' and <= 'Z'] => 0,
        [_] when key.Row is > 0 and < 5 && key.Label[0] < 0x2190 => 1,
        ['F', >= '0' and <= '9', ..] => 2,
        _ => 3
    };

    /// <summary>Assignable targets in the order the picker shows them. The layer key itself is never a target.</summary>
    public static ImmutableArray<(string Group, ImmutableArray<(ushort Code, string Name)> Items)> TargetGroups(KeyboardMatrix matrix)
    {
        string[] names = [Loc.Letters.Text, Loc.NumbersSymbols.Text, Loc.FunctionKeys.Text, Loc.Navigation.Text];
        var groups = matrix.Keys.Where(k => k.Label != "Fn").GroupBy(Group).ToDictionary(g => g.Key);
        return [.. names.Select((name, i) => (name, groups.TryGetValue(i, out var g)
                ? g.OrderBy(k => i == 0 ? k.Label : "").ThenBy(k => k.Row).ThenBy(k => k.XUnits)
                    .Select(k => (k.KeyId, Name(matrix, k))).ToImmutableArray() : [])),
            (Loc.Other.Text, [.. Special])];
    }

    public static int TouchModes(TouchBar bar) => Modes(bar.EnabledMask, bar.Mode, 4);
    public static int LeverModes(SideLever lever) => Modes(lever.EnabledMask, lever.Mode, 2);
    static int Modes(int mask, int current, int least) =>
        Math.Clamp(Math.Max(least, Math.Max(current + 1, 32 - System.Numerics.BitOperations.LeadingZeroCount((uint)mask))), least, 8);

    /// <summary>The active mode and the last remaining one always stay enabled.</summary>
    public static bool CanToggle(int mask, int current, int index) =>
        (mask & 1 << index) == 0 || index != current && System.Numerics.BitOperations.PopCount((uint)mask) > 1;

    // Speed codes are frame intervals: the smaller the number, the faster the effect. 255 marks "not applicable".
    public static ImmutableArray<(byte Code, string Name)> Speeds(EffectBank bank)
    {
        if (bank.Effect == KeyboardEffect.Static || bank.Speeds.IsDefault) return [];
        var codes = bank.Speeds.Where(s => s != 255).Distinct().OrderDescending().ToArray();
        string[] names = codes.Length switch { 3 => [Loc.Slow.Text, Loc.Medium.Text, Loc.Fast.Text], 4 => [Loc.Slow.Text, Loc.MediumSlow.Text, Loc.MediumFast.Text, Loc.Fast.Text], _ => [.. codes.Select((_, i) => Loc.Level.Format(i + 1))] };
        return codes.Length < 2 ? [] : [.. codes.Select((c, i) => (c, names[i]))];
    }

    /// <summary>Only effects that travel across the board carry a direction, and 255 means the firmware ignores it.</summary>
    public static bool HasDirection(EffectBank bank) =>
        bank.Direction != 255 && bank.Effect is KeyboardEffect.Rainbow or KeyboardEffect.Ripple or KeyboardEffect.Quicksand;
}
