using System.Collections.Immutable;

namespace UniHub.Shared;

public enum Zone { Main, Function, Navigation, Arrows }
public enum Key
{
    Esc, F1, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12, Delete, Home, End, PageUp, PageDown,
    Grave, D1, D2, D3, D4, D5, D6, D7, D8, D9, D0, Minus, Equal, Backspace, Tab, Q, W, E, R, T, Y,
    U, I, O, P, LeftBracket, RightBracket, Backslash, CapsLock, A, S, D, F, G, H, J, K, L, Semicolon,
    Quote, Enter, LeftShift, Z, X, C, V, B, N, M, Comma, Period, Slash, RightShift, Up, LeftCtrl,
    Win, LeftAlt, Space, RightAlt, Fn, RightCtrl, Left, Down, Right
}
public sealed record Travel(decimal Actuation, decimal Press, decimal Release, decimal TopDeadZone, decimal BottomDeadZone)
{
    public static RangeSpec ActuationRange => new(0.10m, 4m, 0.05m);
    // Physical reports can be finer than the draft editor. Never relax write validation.
    public bool ValidForDisplay(bool rapid)
    {
        var sensitivity = new RangeSpec(rapid ? .01m : 0, 4, .01m);
        var zone = new RangeSpec(0, 4, .01m);
        return new RangeSpec(.10m, 4, .01m).Contains(Actuation) &&
            sensitivity.Contains(Press) && sensitivity.Contains(Release) &&
            zone.Contains(TopDeadZone) && zone.Contains(BottomDeadZone) &&
            TopDeadZone < Actuation && Actuation <= 4 - BottomDeadZone;
    }

    public bool Valid => ActuationRange.Contains(Actuation) &&
        new RangeSpec(0.05m, 4, 0.05m).Contains(Press) && new RangeSpec(0.05m, 4, 0.05m).Contains(Release) &&
        new RangeSpec(0, 4, 0.05m).Contains(TopDeadZone) && new RangeSpec(0, 4, 0.05m).Contains(BottomDeadZone) &&
        TopDeadZone < Actuation && Actuation <= 4 - BottomDeadZone;
}
public sealed record TriggerSettings(bool Enabled, Travel Default,
    ImmutableDictionary<Zone, Travel> Zones, ImmutableDictionary<Key, Travel> Keys)
{
    public bool Valid => Default.Valid && Zones.All(p => Enum.IsDefined(p.Key) && p.Value.Valid)
        && Keys.All(p => Enum.IsDefined(p.Key) && p.Value.Valid);
    public bool SameValues(TriggerSettings other) =>
        Enabled == other.Enabled && Default == other.Default &&
        Keys.Count == other.Keys.Count && Keys.All(p => other.Keys.GetValueOrDefault(p.Key) == p.Value) &&
        Zones.Count == other.Zones.Count && Zones.All(p => other.Zones.GetValueOrDefault(p.Key) == p.Value);
    public Travel For(Key key, Zone zone) => Keys.GetValueOrDefault(key, Zones.GetValueOrDefault(zone, Default));
}
public sealed record RapidTrigger(TriggerSettings Settings, bool SocdEnabled, string Warning)
    : Capability(CapabilityId.RapidTrigger);
public sealed record ApplyTrigger(TriggerSettings Settings) : Patch(CapabilityId.RapidTrigger);
public sealed record DisableSocd() : Patch(CapabilityId.RapidTrigger);

public sealed class TriggerDraft(TriggerSettings initial)
{
    private readonly Stack<TriggerSettings> history = new();
    public TriggerSettings Current { get; private set; } = initial;
    public bool CanUndo => history.Count > 0;
    public void Edit(TriggerSettings settings)
    {
        if (Current.SameValues(settings)) return;
        history.Push(Current);
        Current = settings;
    }
    public void Undo()
    {
        if (history.TryPop(out var previous)) Current = previous;
    }
    public ApplyTrigger Apply() => new(Current);
}

public readonly record struct LayerKey(int Layer, Key Key);
public sealed record OnboardRemap(ImmutableDictionary<LayerKey, Key> Bindings, bool LockWin)
    : Capability(CapabilityId.OnboardRemap);
public sealed record SetRemap(ImmutableDictionary<LayerKey, Key> Bindings, bool LockWin) : Patch(CapabilityId.OnboardRemap)
{
    public static SetRemap Defaults => new(ImmutableDictionary<LayerKey, Key>.Empty, false);
}
public sealed record StaticBrightness(int Percent) : Capability(CapabilityId.StaticBrightness)
{
    public uint? Color { get; init; }
}
public sealed record MagneticControls(int Actuation, int Sensitivity, bool SharedRapid, bool Fn)
    : Capability(CapabilityId.MagneticControls);
public enum OnboardField { Color, Actuation, Sensitivity, Fn }
public sealed record SetOnboard(OnboardField Field, int Value, bool Confirmed = false)
    : Patch(Field == OnboardField.Color ? CapabilityId.StaticBrightness : CapabilityId.MagneticControls)
{
    public string Description => Field switch
    {
        OnboardField.Color => $"本体灯色  #{Value:X6}",
        OnboardField.Actuation => $"全局触发点  {Value / 100m:F2} mm",
        OnboardField.Sensitivity => $"RT 共用灵敏度  {Value / 100m:F2} mm",
        _ => Value == 1 ? "开启 Fn 模式" : "关闭 Fn 模式"
    };
}
public sealed record SetStaticBrightness(int Percent, bool Confirmed = false) : Patch(CapabilityId.StaticBrightness);

public sealed record Rgb(ImmutableDictionary<Zone, uint> Colors, int Brightness, ImmutableArray<uint> Palette,
    string Bridge) : Capability(CapabilityId.Rgb)
{
    public ImmutableDictionary<Zone, string> ZoneLabels { get; init; } = ImmutableDictionary<Zone, string>.Empty;
}
public sealed record SetRgb(ImmutableDictionary<Zone, uint> Colors, int Brightness) : Patch(CapabilityId.Rgb);
public sealed record LightsOff(string? Zone = null) : Patch(CapabilityId.Rgb);
public sealed record OnboardProfile(int Slot, int Count) : Capability(CapabilityId.OnboardProfile);
public sealed record SetProfile(int Slot) : Patch(CapabilityId.OnboardProfile);
public sealed record SwitchDebounce(int Milliseconds, RangeSpec Range) : Capability(CapabilityId.SwitchDebounce);
public sealed record SetDebounce(int Milliseconds) : Patch(CapabilityId.SwitchDebounce);
