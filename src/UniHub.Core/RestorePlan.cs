using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.Core;

// A rollback carries values only. Access, health, handles and connection state never travel with it.
internal static class RestorePlan
{
    public static ImmutableArray<Write> Between(ImmutableDictionary<string, Device> target,
        ImmutableDictionary<string, Device> live)
    {
        var result = ImmutableArray.CreateBuilder<Write>();
        foreach (var device in target.Values.OrderBy(d => d.Id, StringComparer.Ordinal))
        foreach (var (id, slot) in device.Capabilities.OrderBy(kv => kv.Key))
        {
            if (slot.Access == Access.Read || !live[device.Id].Capabilities.TryGetValue(id, out var current)
                || ReferenceEquals(slot.Value, current.Value)) continue;
            foreach (var patch in Differences(slot.Value, current.Value)) result.Add(new(device.Id, patch));
        }
        return result.ToImmutable();
    }

    private static bool SameEntries<TKey, TValue>(ImmutableDictionary<TKey, TValue> a,
        ImmutableDictionary<TKey, TValue> b) where TKey : notnull =>
        a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out var value) &&
            EqualityComparer<TValue>.Default.Equals(pair.Value, value));

    internal static bool SameLayout(Layout a, Layout b) =>
        a.Primary == b.Primary && SameEntries(a.Screens, b.Screens);

    private static bool SameSettings(TriggerSettings a, TriggerSettings b) =>
        a.Enabled == b.Enabled && a.Default == b.Default &&
        SameEntries(a.Zones, b.Zones) && SameEntries(a.Keys, b.Keys);

    // Compare only the values each patch can restore, excluding device metadata.
    private static IEnumerable<Patch> Differences(Capability target, Capability current)
    {
        switch (target, current)
        {
            case (DisplayDdc d, DisplayDdc now):
                foreach (var v in d.Items.Values)
                    if (v.Access == Access.ReadWrite && v.Value != now.Items[v.Code].Value)
                        yield return new SetVcp(v.Code, v.Value);
                break;
            case (DeclarativeControls d, DeclarativeControls now):
                foreach (var c in d.Items)
                    if (c.Kind != Primitive.ReadonlyGauge &&
                        !now.Items.Any(item => item.OperationId == c.OperationId && item.Value == c.Value))
                        yield return new SetControl(c.OperationId, c.Value);
                break;
            case (AudioRouting a, AudioRouting now):
                foreach (var e in a.Endpoints.Values)
                {
                    var live = now.Endpoints[e.Id];
                    bool route = e.Id == a.DefaultEndpoint && e.Id != now.DefaultEndpoint;
                    if (route || e.Volume != live.Volume || e.Muted != live.Muted)
                        yield return new PatchEndpoint(e.Id, e.Volume != live.Volume ? e.Volume : null,
                            e.Muted != live.Muted ? e.Muted : null, route);
                }
                break;
            case (RapidTrigger t, RapidTrigger now):
                if (!SameSettings(t.Settings, now.Settings)) yield return new ApplyTrigger(t.Settings);
                break;
            case (DisplayTopology t, DisplayTopology now):
                if (!SameLayout(t.Layout, now.Layout)) yield return new SetLayout(t.Layout);
                break;
            case (Dpi d, Dpi now):
                if (d.ActiveIndex != now.ActiveIndex || !d.Stages.SequenceEqual(now.Stages))
                    yield return new SetDpi(d.Stages, d.ActiveIndex);
                break;
            case (PollingRate r, PollingRate now):
                if (r.Hz != now.Hz) yield return new SetPollingRate(r.Hz);
                break;
            case (Eq e, Eq now):
                if (!e.Bands.SequenceEqual(now.Bands)) yield return new SetEq(e.Bands);
                break;
            case (OnboardRemap m, OnboardRemap now):
                if (m.LockWin != now.LockWin || !SameEntries(m.Bindings, now.Bindings))
                    yield return new SetRemap(m.Bindings, m.LockWin);
                break;
            case (Rgb rgb, Rgb now):
                if (rgb.Brightness != now.Brightness || !SameEntries(rgb.Colors, now.Colors))
                    yield return new SetRgb(rgb.Colors, rgb.Brightness);
                break;
            default:
                if (target == current) yield break;
                Patch? change = target switch
                {
                    MouseSensor m => new SetSensor(m.Settings),
                    PowerManagement p => new SetPowerManagement(p.SleepMinutes, p.LowPowerPercent),
                    Anc a => new SetAnc(a.Mode),
                    AudioBalance a => new SetBalance(a.GameChat),
                    PowerPlan p => new SetPowerPlan(p.Mode, p.UsbSelectiveSuspend),
                    OnboardProfile p => new SetProfile(p.Slot),
                    SwitchDebounce d => new SetDebounce(d.Milliseconds),
                    GamepadTuning g => new SetGamepad(g.LeftDeadZone, g.RightDeadZone, g.Vibration),
                    AdaptiveTrigger t => new SetTriggers(t.Left, t.Right),
                    _ => null // one-way actions and read-only data have no inverse
                };
                if (change != null) yield return change;
                break;
        }
    }
}
