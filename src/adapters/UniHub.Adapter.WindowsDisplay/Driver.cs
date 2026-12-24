using System.Collections.Immutable;
using System.Runtime.Versioning;
using UniHub.Shared;
using UniHub.Transport;

namespace UniHub.Adapter.WindowsDisplay;

public sealed class Driver(Func<Output[]> topology, Func<DisplaySample[]> sample,
    Func<string, byte, int, Reading?> writeAndRead) : IReadOnlySource<DisplayTopology>
{
    private readonly Lock sync = new();
    private readonly Dictionary<string, DdcSession> sessions = [];

    [SupportedOSPlatform("windows")]
    public Driver() : this(new Probe().ReadTopology, new Probe().Read, PhysicalMonitor.WriteAndRead) { }

    public DisplayTopology Read() => Codec.Topology(topology());

    // A new probe may refresh values and approvals, but cannot clear a failed verification.
    public DdcSession OpenDdc(string id, IReadOnlyDictionary<byte, ImmutableArray<int>>? approved = null)
    {
        lock (sync)
        {
            if (!sessions.TryGetValue(id, out var session))
                sessions[id] = session = new DdcSession(id, writeAndRead);
            session.Refresh(sample, approved ?? ImmutableDictionary<byte, ImmutableArray<int>>.Empty);
            return session;
        }
    }
}

public sealed class DdcSession : IReadOnlySource<DisplayDdc>
{
    private readonly Lock sync = new();
    private readonly string id;
    private readonly Func<string, byte, int, Reading?> writeAndRead;
    private int? readError;
    private bool nativeMenu, supportsSizePreview;
    private ImmutableDictionary<byte, ImmutableDictionary<int, string>> choices =
        ImmutableDictionary<byte, ImmutableDictionary<int, string>>.Empty;
    private readonly Dictionary<byte, string> warnings = [];
    private ImmutableDictionary<byte, Vcp> items = ImmutableDictionary<byte, Vcp>.Empty;

    internal DdcSession(string id, Func<string, byte, int, Reading?> writeAndRead)
    {
        this.writeAndRead = writeAndRead;
        this.id = id;
    }

    internal void Refresh(Func<DisplaySample[]> sample, IReadOnlyDictionary<byte, ImmutableArray<int>> approved)
    {
        lock (sync)
        {
            items = ImmutableDictionary<byte, Vcp>.Empty;
            choices = choices.Clear();
            readError = null;
            nativeMenu = supportsSizePreview = false;
            var displays = sample();
            var current = displays.SingleOrDefault(s => s.Output.Id == id);
            if (current == null || !Codec.CanProbe(current.Output, displays.Select(s => s.Output).ToArray())) return;
            nativeMenu = Codec.IsM10s(current.Output) && current.Ddc.Any(r => r.Parameter.HasValue);
            supportsSizePreview = nativeMenu && M10sMenu.CanPreview(current);
            foreach (var reading in current.Ddc)
            {
                readError ??= reading.Error;
                bool allow = approved.TryGetValue(reading.Code, out var options);
                var control = nativeMenu
                    ? M10sMenu.Control(reading, allow && (reading.Code != 0xE0 || current.Output.HdrEnabled == false))
                    : Codec.Control(reading, allow, options);
                if (control is not Vcp item) continue;
                if (nativeMenu && allow && !item.Options.IsEmpty)
                {
                    ImmutableArray<int> approvedOptions = options.IsDefault ? [] : [.. item.Options.Intersect(options)];
                    item = item with
                    {
                        Options = approvedOptions,
                        Access = approvedOptions.Contains(item.Value) ? item.Access : Access.Read
                    };
                }
                var labels = nativeMenu ? M10sMenu.Labels(item.Code) : M10sDdc.Presets.GetValueOrDefault(item.Code);
                if (labels != null) choices = choices.Add(item.Code, labels.ToImmutableDictionary());
                items = items.Add(item.Code, warnings.ContainsKey(item.Code) ? Locked(item) : item);
            }
        }
    }

    public DisplayDdc Read()
    {
        lock (sync) return new(items)
        {
            ReadError = readError, Diagnostics = [.. warnings.Values],
            SupportsSizePreview = supportsSizePreview,
            Choices = choices
        };
    }

    internal void Verified(Vcp item)
    {
        lock (sync)
        {
            if (item.Access != Access.ReadWrite || item.Health != Health.Healthy) return;
            warnings.Remove(item.Code);
            items = items.SetItem(item.Code, item);
        }
    }

    private static string Warning(SetVcp patch, int? observed) =>
        $"VCP 0x{patch.Code:X2} 回读未确认，目标 {patch.Value}，实际 {observed?.ToString() ?? "未知"}。请手动复验后重试或重连。";

    internal void Mismatch(SetVcp patch)
    {
        lock (sync)
        {
            var item = items.GetValueOrDefault(patch.Code);
            warnings[patch.Code] = Warning(patch, item?.Value);
            if (item != null) items = items.SetItem(item.Code, Locked(item));
        }
    }

    private static Vcp Locked(Vcp item) => item with { Health = Health.Degraded, Access = Access.Read };

    public Outcome Apply(SetVcp patch)
    {
        lock (sync)
        {
            if (!items.TryGetValue(patch.Code, out var item)) return Outcome.NotFound;
            if (item.Access == Access.Read || item.Health != Health.Healthy) return Outcome.Locked;
            if (!item.Range.Contains(patch.Value) || (!item.Options.IsEmpty && !item.Options.Contains(patch.Value)))
                return Outcome.Invalid;

            // Fail closed even when the transport throws after sending the write.
            warnings[item.Code] = Warning(patch, null);
            items = items.SetItem(item.Code, Locked(item));
            var actual = writeAndRead(id, item.Code, patch.Value);
            if (actual?.Code != item.Code || actual.Error != null || actual.Value != patch.Value ||
                nativeMenu && M10sMenu.Control(actual, true)?.Access != Access.ReadWrite ||
                !nativeMenu && item.Code is 0x10 or 0x12 && (actual.Parameter == false || actual.Maximum != item.Range.Max))
            {
                if (actual?.Error is int error) readError = error;
                if (actual?.Code == item.Code && actual.Error == null && actual.Value is int observed)
                {
                    warnings[item.Code] = Warning(patch, observed);
                    items = items.SetItem(item.Code, Locked(item) with { Value = observed });
                }
                return Outcome.ReadbackMismatch;
            }
            warnings.Remove(item.Code);
            items = items.SetItem(item.Code, item with { Value = patch.Value });
            return Outcome.Applied;
        }
    }
}
