using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.UI;

// Immutable arrays and dictionaries compare by identity and every pull builds new ones. Compare by content,
// or a page with an unchanged keyboard would be rebuilt on each poll and drop whatever the user is dragging.
internal static class CapabilityEquality
{
    static bool Seq<T>(ImmutableArray<T> a, ImmutableArray<T> b) =>
        a.IsDefaultOrEmpty ? b.IsDefaultOrEmpty : !b.IsDefaultOrEmpty && a.AsSpan().SequenceEqual(b.AsSpan());
    static bool Map<K, V>(ImmutableDictionary<K, V> a, ImmutableDictionary<K, V> b) where K : notnull =>
        a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var v) && EqualityComparer<V>.Default.Equals(p.Value, v));
    static bool All<T>(ImmutableArray<T> a, ImmutableArray<T> b, Func<T, T, bool> same) =>
        a.IsDefaultOrEmpty ? b.IsDefaultOrEmpty : !b.IsDefaultOrEmpty && a.Length == b.Length && a.Zip(b).All(p => same(p.First, p.Second));

    /// <summary>Null when the pair is not one of the professional capabilities and needs another rule.</summary>
    public static bool? Same(Capability before, Capability after) => (before, after) switch
    {
        (KeyboardMatrix a, KeyboardMatrix b) => a.CurrentEffect == b.CurrentEffect && a.Profile == b.Profile && a.SideLever == b.SideLever &&
            a.TouchBar.Mode == b.TouchBar.Mode && a.TouchBar.EnabledMask == b.TouchBar.EnabledMask && Map(a.TouchBar.SwipeBindings, b.TouchBar.SwipeBindings) &&
            Seq(a.Keys, b.Keys) && All(a.Effects, b.Effects, (x, y) => x with { Speeds = y.Speeds } == y && Seq(x.Speeds, y.Speeds)),
        (PointerPro a, PointerPro b) => a.ReceiverFirmware == b.ReceiverFirmware && a.WirelessConnected == b.WirelessConnected && a.Quality == b.Quality &&
            a.Rotation == b.Rotation && a.Tracking == b.Tracking && a.Polling == b.Polling && a.Editable == b.Editable && a.Warning == b.Warning &&
            Curve(a.Sensitivity, b.Sensitivity) && Bindings(a.Buttons, b.Buttons) && Map(a.Evidence, b.Evidence),
        (GameAudio a, GameAudio b) => a.MicrophoneId == b.MicrophoneId && a.Gain == b.Gain && a.Muted == b.Muted && a.StreamApo == b.StreamApo &&
            a.EndpointApo == b.EndpointApo && a.SpatialFormat == b.SpatialFormat && a.ExportJson == b.ExportJson && Seq(a.Frequencies, b.Frequencies) &&
            All(a.Presets, b.Presets, Profile) && Profile(a.Selected, b.Selected) &&
            All(a.Rules, b.Rules, (x, y) => x with { Profile = y.Profile } == y && Profile(x.Profile, y.Profile)),
        (Lighting a, Lighting b) => a with { Memory = b.Memory } == b && (a.Memory, b.Memory) switch
        {
            (null, null) => true,
            ({ } x, { } y) => x with { Modules = y.Modules } == y && Seq(x.Modules, y.Modules),
            _ => false
        },
        (DeckControls a, DeckControls b) => a.Connection == b.Connection && a.KeyCount == b.KeyCount && Seq(a.Bindings, b.Bindings),
        (HidSummary a, HidSummary b) => Seq(a.Collections, b.Collections),
        (DisplayNetworkControl a, DisplayNetworkControl b) => a with { Inputs = b.Inputs } == b && Seq(a.Inputs, b.Inputs),
        _ => null
    };

    public static bool Profile(EqProfile? a, EqProfile? b) => a is null || b is null ? a is null && b is null
        : a with { Gains = b.Gains } == b && Seq(a.Gains, b.Gains);
    static bool Curve(SensitivityCurve? a, SensitivityCurve? b) => a is null || b is null ? a is null && b is null
        : a.Enabled == b.Enabled && a.Mode == b.Mode && Seq(a.Samples, b.Samples) && Seq(a.Nodes, b.Nodes);
    // Button order follows a hash table in the live reader, so only membership counts.
    static bool Bindings(ImmutableArray<PointerBinding> a, ImmutableArray<PointerBinding> b) =>
        a.IsDefaultOrEmpty ? b.IsDefaultOrEmpty : !b.IsDefaultOrEmpty && a.Length == b.Length && a.All(b.Contains);
}
