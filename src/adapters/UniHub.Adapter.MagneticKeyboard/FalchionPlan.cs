using static UniHub.Adapter.MagneticKeyboard.GearCodec;

namespace UniHub.Adapter.MagneticKeyboard;

// Build the exact expected GET image before issuing any SET. The caller verifies
// every report after the edit, including the inactive banks and the other layer.
internal sealed class FalchionPlan(FalchionConfiguration baseline)
{
    internal Dictionary<string, byte[]> Expected { get; } = new(baseline.Reports);
    private FalchionStatus Status => baseline.Status;

    private byte[] Patch(byte[] query)
    {
        string id = Convert.ToHexString(query);
        return Expected[id] = Expected[id].ToArray();
    }

    private FalchionKeySettings Key(ushort id) => baseline.Keys.FirstOrDefault(k => k.Key.Index == id)
        ?? throw new ArgumentOutOfRangeException(nameof(id));

    private static void Travel(decimal point, decimal top, decimal bottom)
    {
        if (point <= top || point > 3.50m - bottom) throw new ArgumentOutOfRangeException(nameof(point));
    }

    private static bool Ordinary(FalchionKeySettings key) =>
        key.Key.Code != "FN" && key.Primary is FalchionBinding.Normal n && n.ActuationMm == key.ActuationMm;

    private bool SimpleTarget(ushort target) =>
        target is 0 or 183 or 184 or 187 or 188 or 209 or 488 or 489 or 496 or 497 or 498 ||
        baseline.Keys.Any(k => k.Key.Index == target && k.Key.Code != "FN");

    internal static (byte[][]? Writes, Dictionary<string, byte[]> Expected) Batch(
        FalchionConfiguration baseline, FalchionEdit[] edits, int? stopAfter = null)
    {
        if (edits.Length == 0 || edits.Any(e => e is not (FalchionEdit.Actuation or FalchionEdit.Rapid
            or FalchionEdit.Remap or FalchionEdit.Zones))) throw new ArgumentException(nameof(edits));

        // A subset, duplicate or unknown key can never authorize a global write.
        if (edits.Length == baseline.Keys.Length && edits[0] is FalchionEdit.Zones first &&
            edits.All(e => e is FalchionEdit.Zones z && z.Index != null && z.TopMm == first.TopMm && z.BottomMm == first.BottomMm) &&
            edits.Cast<FalchionEdit.Zones>().Select(z => z.Index!.Value).ToHashSet()
                .SetEquals(baseline.Keys.Select(k => k.Key.Index)))
        {
            var global = new FalchionPlan(baseline);
            var frames = global.Encode(first with { Index = null });
            if (frames.Length != 0) return (frames, global.Expected);
        }

        List<byte[]> writes = [];
        var image = baseline;
        foreach (var edit in edits)
        {
            // Validate against prior planned edits, e.g. travel after a dead-zone change.
            var plan = new FalchionPlan(image);
            var frames = plan.Encode(edit);
            if (frames.Length == 0) return (null, baseline.Reports);
            if (image.Matches(plan.Expected)) continue;
            writes.AddRange(frames);
            if (writes.Count == stopAfter) return ([.. writes], plan.Expected);
            image = FalchionSession.ReadConfiguration(q => plan.Expected[Convert.ToHexString(q)]);
        }
        return ([.. writes], image.Reports);
    }

    internal byte[][] Encode(FalchionEdit edit)
    {
        if (Status is not { Count: 6, Connection: 0, SoftwareMode: false, Current: >= 1 and <= 6 }) return [];
        switch (edit)
        {
            case FalchionEdit.Actuation(var index, var mm):
            {
                var key = Key(index);
                if (!Ordinary(key)) return [];
                Travel(mm, key.TopMm, key.BottomMm);
                var value = Ap(mm);
                var ap = Patch(KeyGet(4, index));
                var binding = Patch(KeyGet(2, index));
                ap[5] = binding[7] = Lo(value);
                ap[6] = binding[8] = Hi(value);
                return [Frame(0x51, 0x4F, 0, Lo(index), Hi(index), Lo(value), Hi(value))];
            }
            case FalchionEdit.Zones(var index, var top, var bottom):
            {
                if (top % .10m != 0 || bottom % .10m != 0) throw new ArgumentOutOfRangeException(nameof(top));
                var data = FalchionWrite.DeadZone(top, bottom).Request;
                void Update(FalchionKeySettings key)
                {
                    Travel(key.ActuationMm, top, bottom);
                    data.AsSpan(5, 2).CopyTo(Patch(KeyGet(9, key.Key.Index)).AsSpan(5));
                }
                if (index is ushort id)
                {
                    var key = Key(id);
                    if (!Ordinary(key)) return [];
                    Update(key);
                    return [Frame(0x51, 0x59, 0, Lo(id), Hi(id), data[5], data[6])];
                }
                if (baseline.Keys.Any(k => k.TopMm != Status.TopDeadZoneMm || k.BottomMm != Status.BottomDeadZoneMm ||
                    k.Primary is not FalchionBinding.Normal)) return [];
                foreach (var key in baseline.Keys) Update(key);
                data.AsSpan(5, 2).CopyTo(Patch(Frame(0x25, 10)).AsSpan(5));
                return [data];
            }
            case FalchionEdit.Rapid(var index, var enabled, var continuous, var independent, var press, var release):
            {
                if (!Ordinary(Key(index)) || baseline.GlobalRapidKeys.Contains(index)) return [];
                // Reference mirrors this bit into 25/22, including a per-key 51/54.
                // Do not implicitly change continuous RT for any other selection.
                if (continuous != Status.GlobalRapid.Continuous)
                {
                    if (!enabled || !Key(index).Rapid.Enabled || Status.GlobalRapid.Enabled ||
                        !baseline.GlobalRapidKeys.IsEmpty ||
                        baseline.Keys.Any(k => k.Key.Index != index && k.Rapid.Enabled)) return [];
                    Patch(Frame(0x25, 0x22))[12] = Flag(continuous);
                }
                var set = Rapid(index, new(enabled, independent, press, release, continuous, null, null));
                var rt = Patch(KeyGet(6, index));
                if (rt.AsSpan(11).ContainsAnyExcept((byte)0)) return [];
                rt[3] = Flag(independent);
                rt[5] = set[9];
                rt[7] = independent ? set[11] : set[9];
                rt[9] = Flag(continuous);
                rt[10] = Flag(enabled);
                return [set];
            }
            case FalchionEdit.Remap(var index, var fn, var target):
            {
                var key = Key(index);
                if (!Ordinary(key) || fn && (!key.Key.FnAssignable || !Status.FnMode) ||
                    (fn ? key.Fn : key.Primary) is not FalchionBinding.Normal n ||
                    !SimpleTarget(n.Target) || !SimpleTarget(target)) return [];
                var source = fn ? key.Key.FnIndex!.Value : index;
                var request = Binding(source, n with { Target = target });
                var reply = Patch(KeyGet(2, source));
                if (reply.AsSpan(9).ContainsAnyExcept((byte)0)) return [];
                request[0].AsSpan(5, 4).CopyTo(reply.AsSpan(5));
                return request;
            }
            case FalchionEdit.Enable(var panel, var index, var enabled):
                return Panel(panel, index, enabled);
            case FalchionEdit.Mode(var panel, var index):
                return Panel(panel, index, null);
            case FalchionEdit.Gesture(var gesture, var target):
            {
                if (Status.Panel.WTMode || !Enum.IsDefined(gesture) || !SimpleTarget(target)) return [];
                var reply = Patch(Frame(0x25, 0x12, 0, 3, (byte)gesture));
                if (!SimpleTarget(Word(reply, 5)) || reply.AsSpan(7).ContainsAnyExcept((byte)0)) return [];
                (reply[5], reply[6]) = (Lo(target), Hi(target));
                return [Frame(0x75, 1, 0, 3, (byte)gesture, 0, Lo(target), Hi(target))];
            }
            case FalchionEdit.DeviceDynamicLighting(var enabled):
                if (baseline.Analog.Values.Any(x => x)) return [];
                var wdl = Patch(Frame(0x12, 0x16));
                if (wdl.AsSpan(6).ContainsAnyExcept((byte)0)) return [];
                wdl[5] = Flag(enabled);
                return [DynamicLighting(enabled)];
            case FalchionEdit.StaticAnalog(var enabled):
                if (Status.DynamicLighting || Status.Effect != 0) return [];
                Patch(Frame(0x25, 3))[5] = Patch(Frame(0x25, 14))[19] = Flag(enabled);
                return [Frame(0x51, 0x2D, 0, 0, Flag(enabled))];
            case FalchionEdit.Lighting({ } light):
            {
                if (Status.DynamicLighting || Status.Effect > 9 || baseline.Analog.Values.Any(x => x)) return [];
                var frames = light.Encode();
                var original = baseline.Lights[light.Effect].Encode();
                var queries = FalchionLight.Queries(light.Effect);
                for (int i = 0; i < queries.Length; i++)
                {
                    var r = Patch(queries[i]);
                    if (!r.AsSpan(5).SequenceEqual(original[i].AsSpan(5))) return [];
                    frames[i].AsSpan(5).CopyTo(r.AsSpan(5));
                }
                Patch(Frame(0x12, 0))[10] = (byte)light.Effect;
                return frames;
            }
            case FalchionEdit.DisableSpeedTap:
                Patch(Frame(0x25, 1))[5] = 0;
                return [FalchionWrite.DisableSpeedTap().Request];
            default: throw new ArgumentOutOfRangeException(nameof(edit));
        }
    }

    private byte[][] Panel(FalchionPanelKind panel, byte index, bool? enable)
    {
        if (Status.Panel.WTMode || !Enum.IsDefined(panel)) return [];
        var touch = panel == FalchionPanelKind.Touch;
        var modes = touch ? Status.Panel.TouchModes : Status.Panel.LeverModes;
        var selected = touch ? Status.Panel.TouchMode : Status.Panel.Lever;
        if (index >= (touch ? 4 : 2)) throw new ArgumentOutOfRangeException(nameof(index));
        byte op = touch ? (byte)0x75 : (byte)0x71;
        if (enable.HasValue)
        {
            if (!enable.Value && (selected == index || modes.Count(x => x) <= 1)) return [];
            Patch(Frame(0x25, touch ? (byte)0x11 : (byte)11))[5 + index] = Flag(enable.Value);
            return [Frame(op, 0, 0, index, Flag(enable.Value))];
        }
        if (!modes[index]) return [];
        Patch(touch ? Frame(0x25, 0x10) : Frame(0x22, 1))[5] = index;
        return [Frame(op, 2, 0, index)];
    }
}
