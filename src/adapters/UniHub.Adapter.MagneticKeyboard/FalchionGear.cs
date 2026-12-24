using System.Collections.Immutable;
using UniHub.Shared;
using static UniHub.Adapter.MagneticKeyboard.GearCodec;

namespace UniHub.Adapter.MagneticKeyboard;

public sealed class FalchionConfiguration
{
    public FalchionStatus Status { get; }
    public ImmutableArray<FalchionKeySettings> Keys { get; }
    public ImmutableArray<ushort> GlobalRapidKeys { get; }
    public ImmutableDictionary<FalchionEffect, FalchionLight> Lights { get; }
    public ImmutableDictionary<FalchionEffect, bool> Analog { get; }
    internal Dictionary<string, byte[]> Reports { get; }

    internal FalchionConfiguration(FalchionStatus status, ImmutableArray<FalchionKeySettings> keys,
        ImmutableArray<ushort> globalRapidKeys, ImmutableDictionary<FalchionEffect, FalchionLight> lights,
        ImmutableDictionary<FalchionEffect, bool> analog, Dictionary<string, byte[]> reports)
    {
        Status = status;
        Keys = keys;
        GlobalRapidKeys = globalRapidKeys;
        Lights = lights;
        Analog = analog;
        Reports = reports;
    }

    internal bool Matches(Dictionary<string, byte[]> expected) => Reports.Count == expected.Count &&
        expected.All(kv => Reports.TryGetValue(kv.Key, out var bytes) && bytes.AsSpan().SequenceEqual(kv.Value));
}

public enum FalchionGesture : byte { Forward = 193, Backward = 194, DoubleTap = 198 }
public enum FalchionPanelKind { Touch, Lever }

public abstract record FalchionEdit
{
    public sealed record Actuation(ushort Index, decimal Mm) : FalchionEdit;
    public sealed record Zones(ushort? Index, decimal TopMm, decimal BottomMm) : FalchionEdit;
    public sealed record Rapid(ushort Index, bool Enabled, bool Continuous, bool Independent,
        decimal PressMm, decimal ReleaseMm) : FalchionEdit;
    public sealed record Remap(ushort Index, bool Fn, ushort Target) : FalchionEdit;
    public sealed record Mode(FalchionPanelKind Panel, byte Index) : FalchionEdit;
    public sealed record Enable(FalchionPanelKind Panel, byte Index, bool Enabled) : FalchionEdit;
    public sealed record Gesture(FalchionGesture Source, ushort Target) : FalchionEdit;
    public sealed record Lighting(FalchionLight Light) : FalchionEdit;
    public sealed record StaticAnalog(bool Enabled) : FalchionEdit;
    /// <summary>Device WDL flag only. Does not change Windows preferences.</summary>
    public sealed record DeviceDynamicLighting(bool Enabled) : FalchionEdit;
    public sealed record DisableSpeedTap : FalchionEdit;
}

public sealed record FalchionEditResult(Outcome Outcome, FalchionEdit Target, FalchionConfiguration? Actual);

public sealed record FalchionBatchResult(Outcome Outcome, FalchionConfiguration? Actual);

public sealed partial class Driver
{
    /// <summary>Explicit detail request only. Includes both layers and all ten effect banks.</summary>
    public FalchionConfiguration? ReadConfiguration()
    {
        lock (gate)
            return SettingsAccess == Access.ReadWrite ? FalchionSession.WithDevice(s => s.ScanConfiguration()) : null;
    }

    /// <summary>Apply confirmed key edits to one verified profile. Unchanged banks retain the baseline.</summary>
    public FalchionBatchResult ApplyBatch(FalchionConfiguration baseline, IReadOnlyList<FalchionEdit> edits, bool confirmed,
        CancellationToken cancellationToken = default)
    {
        lock (gate)
        {
            if (SettingsAccess != Access.ReadWrite) return new(Outcome.Locked, null);
            if (!confirmed) return new(Outcome.ConfirmationRequired, null);
            var targets = edits.ToArray();
            return FalchionSession.WithDevice(s => s.ApplyBatch(baseline, targets, cancellationToken))
                ?? new FalchionBatchResult(Outcome.Disconnected, null);
        }
    }

    public FalchionEditResult ApplyConfiguration(FalchionConfiguration baseline, FalchionEdit target, bool confirmed)
    {
        lock (gate)
        {
            if (SettingsAccess != Access.ReadWrite ||
                target is FalchionEdit.Lighting or FalchionEdit.StaticAnalog or FalchionEdit.DeviceDynamicLighting &&
                Device.Lighting != LightingOwner.Unclaimed)
                return new(Outcome.Locked, target, null);
            if (!confirmed) return new(Outcome.ConfirmationRequired, target, null);
            return FalchionSession.WithDevice(s => s.Edit(baseline, target))
                ?? new FalchionEditResult(Outcome.Disconnected, target, null);
        }
    }
}

internal sealed partial class FalchionSession
{
    internal FalchionConfiguration ScanConfiguration() => ReadConfiguration(exchange);

    internal static FalchionConfiguration ReadConfiguration(Func<byte[], byte[]?> fetch)
    {
        var reports = new Dictionary<string, byte[]>();
        byte[] Get(byte[] request)
        {
            var key = Convert.ToHexString(request);
            if (!reports.TryGetValue(key, out var r))
            {
                r = Validate(request, fetch(request));
                reports.Add(key, r);
            }
            return r;
        }

        var values = Enum.GetValues<FalchionQuery>().ToDictionary(q => q, q => Get(FalchionCodec.Get(q)));
        var status = FalchionCodec.Decode(values);
        var layout = status.Layout switch
        {
            1 => FalchionLayout.Ansi,
            2 => FalchionLayout.Iso,
            _ => throw new InvalidDataException("该配列尚无对应的物理键位表。")
        };
        var rapid = status.GlobalRapid;
        if (rapid.KeyCount > layout.Length || rapid.KeyPages != (rapid.KeyCount + 7) / 8)
            throw new InvalidDataException("RT 键表长度与页数不符。");
        var global = ImmutableArray.CreateBuilder<ushort>();
        for (int i = 0; i < rapid.KeyPages; i++)
        {
            var page = Get(Frame(0x25, 0x23, (ushort)(i << 8)));
            for (int j = 0; j < 8 && global.Count < rapid.KeyCount; j++)
            {
                var id = Word(page, 5 + 2 * j);
                if (global.Contains(id) || !layout.Any(k => k.Index == id)) throw new InvalidDataException();
                global.Add(id);
            }
        }

        var lights = Enum.GetValues<FalchionEffect>().ToImmutableDictionary(e => e, e => FalchionLight.Decode(e, Get));
        var analog = new[] { FalchionEffect.Static, FalchionEffect.ColorCycle, FalchionEffect.Rainbow }
            .ToImmutableDictionary(e => e, e => Get(Frame(0x25, 3, 0, (byte)e))[5] switch
            {
                0 => false, 1 => true, _ => throw new InvalidDataException()
            });

        var keys = ImmutableArray.CreateBuilder<FalchionKeySettings>();
        foreach (var key in layout)
        {
            var binding = ReadBinding(Get(KeyGet(2, key.Index)));
            var ap = Word(Get(KeyGet(4, key.Index)), 5);
            var rt = Get(KeyGet(6, key.Index));
            var zones = Get(KeyGet(9, key.Index));
            var fn = key.FnIndex is ushort id ? ReadBinding(Get(KeyGet(2, id))) : null;
            if (ap is < 10 or > 350 || zones[5] > 50 || zones[6] > 50 || rt[9] > 1)
                throw new InvalidDataException("逐键磁轴配置越界。");
            keys.Add(new(key, binding, fn, ap / 100m, zones[6] / 100m, zones[5] / 100m,
                FalchionCodec.Rapid(rt, false) with { Continuous = rt[9] == 1 }));
        }
        var profile = FalchionCodec.Get(FalchionQuery.Profile);
        if (!Validate(profile, fetch(profile)).AsSpan().SequenceEqual(values[FalchionQuery.Profile]))
            throw new InvalidDataException("读取时配置槽或灯效已变化。");
        return new(status, keys.ToImmutable(), global.ToImmutable(), lights, analog, reports);
    }

    internal FalchionBatchResult ApplyBatch(FalchionConfiguration baseline, FalchionEdit[] edits,
        CancellationToken cancellationToken = default) => Execute(baseline, edits, batch: true, cancellationToken);

    internal FalchionEditResult Edit(FalchionConfiguration baseline, FalchionEdit edit)
    {
        var result = Execute(baseline, [edit], batch: false);
        return new(result.Outcome, edit, result.Actual);
    }

    private FalchionBatchResult Execute(FalchionConfiguration baseline, FalchionEdit[] edits, bool batch,
        CancellationToken cancellationToken = default)
    {
        bool attempted = false;
        try
        {
            var (writes, expected) = batch ? FalchionPlan.Batch(baseline, edits) : Single(baseline, edits[0]);
            if (writes == null) return new(Outcome.Locked, null);
            var current = ScanConfiguration();
            if (!current.Matches(baseline.Reports)) return new(Outcome.Locked, current);
            if (current.Matches(expected)) return new(Outcome.Applied, current);

            bool acknowledged = true;
            int sent = 0;
            foreach (var frame in writes)
            {
                // Stop only between complete commands. Always verify the prefix already sent.
                if (cancellationToken.IsCancellationRequested)
                {
                    if (sent == 0) return new(Outcome.Partial, current);
                    var prefix = FalchionPlan.Batch(baseline, edits, sent).Expected;
                    var observed = ReadAffected(baseline, current, prefix);
                    return new(observed.Matches(prefix) ? Outcome.Partial : Outcome.ReadbackMismatch, observed);
                }
                attempted = true;
                sent++;
                try { acknowledged = frame.AsSpan().SequenceEqual(exchange(frame)); }
                catch (Exception e) when (e is IOException or OperationCanceledException) { acknowledged = false; }
                if (!acknowledged) break;
            }

            var actual = batch ? ReadAffected(baseline, current, expected) : ScanConfiguration();
            return new(acknowledged && actual.Matches(expected) ? Outcome.Applied : Outcome.ReadbackMismatch, actual);
        }
        catch (ArgumentException) when (!attempted) { return new(Outcome.Invalid, null); }
        catch (Exception e) when (e is IOException or OperationCanceledException or InvalidDataException or UnauthorizedAccessException)
        {
            return new(attempted ? Outcome.ReadbackMismatch : Outcome.Locked, null);
        }
    }

    private static (byte[][]?, Dictionary<string, byte[]>) Single(FalchionConfiguration baseline, FalchionEdit edit)
    {
        var plan = new FalchionPlan(baseline);
        var writes = plan.Encode(edit);
        return (writes.Length == 0 ? null : writes, plan.Expected);
    }

    private FalchionConfiguration ReadAffected(FalchionConfiguration baseline, FalchionConfiguration current,
        Dictionary<string, byte[]> expected)
    {
        // Patch clones every touched report, including mirrored bindings and global RT.
        // Keep both profile checks live and reuse only untouched rows from the fresh baseline.
        var verify = expected.Where(p => !ReferenceEquals(baseline.Reports[p.Key], p.Value))
            .Select(p => p.Key).ToHashSet();
        foreach (var query in new[] { FalchionQuery.Profile, FalchionQuery.Connection, FalchionQuery.SoftwareMode })
            verify.Add(Convert.ToHexString(FalchionCodec.Get(query)));
        return ReadConfiguration(request =>
        {
            var key = Convert.ToHexString(request);
            return verify.Contains(key) || !current.Reports.TryGetValue(key, out var row) ? exchange(request) : row;
        });
    }
}
