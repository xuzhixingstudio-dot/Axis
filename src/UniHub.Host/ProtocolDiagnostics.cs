using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using System.Collections.Immutable;
using UniHub.Core.Protocols;
using UniHub.Ipc;
using UniHub.Shared;

namespace UniHub.Host;

// The only boundary for raw PnP metadata. Neither the parent instance nor the
// untrusted bus description is retained in snapshots, report data or cache keys.
internal sealed class InventoryEntry
{
    internal HardwareFingerprint Fingerprint { get; }
    internal string? PhysicalGroupKey { get; }
    internal string? Product { get; }
    internal bool Hid => Fingerprint is { Nvml: false, Vid: not null, Pid: not null };

    internal InventoryEntry(HardwareFingerprint fingerprint, string? parent = null, string? product = null)
    {
        Fingerprint = fingerprint;
        if (!Hid) return;
        if (!string.IsNullOrWhiteSpace(parent))
        {
            var identity = parent.Trim().ToUpperInvariant();
            PhysicalGroupKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)).AsSpan(0, 16));
            var instance = identity[(identity.LastIndexOf('\\') + 1)..];
            if (instance.Length > 0 && product?.Contains(instance, StringComparison.OrdinalIgnoreCase) == true)
                return;
        }
        Product = CleanName(product);
    }

    internal static string? CleanName(string? value) => HardwareReport.CleanName(value);
}

// Serialized by UnifiedLiveHubClient. Only the interactive process touches the user's files.
internal sealed class ProtocolDiagnostics(DevicePackLoader loader, Func<IEnumerable<InventoryEntry>> scan,
    string? reportDirectory = null) : IProtocolDiagnostics
{
    internal ProtocolDiagnostics(DevicePackLoader loader, Func<IEnumerable<HardwareFingerprint>> scan,
        string? reportDirectory = null) : this(loader, () => scan().Select(f => new InventoryEntry(f)), reportDirectory) { }

    private PackLoadReport? report;
    private ProtocolMatcher? matcher;
    private HardwareFingerprint[] inventory = [], matched = [];
    private ProtocolOverview? overview;
    private bool incomplete;
    private readonly Lock gate = new();

    private sealed record Candidate(string? Group, HardwareFingerprint Fingerprint, string Name, int Interfaces);
    private Dictionary<Candidate, UnmatchedDevice> pending = [];
    private readonly Dictionary<string, HardwareFingerprint> selections = new(StringComparer.Ordinal);

    private void ClearSelections()
    {
        pending.Clear();
        selections.Clear();
        overview = null;
    }

    public HardwareReportDraft? Prepare(PrepareHardwareReport request)
    {
        lock (gate)
        {
            if (matcher == null || request.Keys.IsDefaultOrEmpty || request.Keys.Length > selections.Count)
                return null;
            HashSet<string> seen = new(StringComparer.Ordinal);
            List<HardwareFingerprint> chosen = [];
            foreach (var key in request.Keys)
            {
                if (key == null || !seen.Add(key) || !selections.TryGetValue(key, out var fingerprint)) return null;
                chosen.Add(fingerprint);
            }
            return HardwareReport.Create(chosen, matcher, request.Model);
        }
    }

    internal Device[] ReadCards()
    {
        // Never hold the diagnostics lock across a native scan. The source has a timeout.
        InventoryEntry[] fresh;
        try { fresh = scan().ToArray(); }
        catch
        {
            lock (gate) { ClearSelections(); incomplete = true; inventory = []; }
            throw;
        }
        lock (gate)
        {
            report ??= loader.Load();
            matcher ??= new(report);
            incomplete = false;
            return Project(fresh, matcher, out inventory);
        }
    }

    // Only metadata from the existing HID scan. No report streams or driver write handlers.
    private static bool Compatible(HardwareFingerprint f, ProtocolMatch match)
    {
        if (f is not { Vid: { } vid, Pid: { } pid, UsagePage: { } page, InputLength: { } input,
                        OutputLength: { } output }) return true;
        return match.Rule?.ProtocolFamily switch
        {
#if HIDPP_PROBE
            "hidpp2" => Adapter.LogitechHidpp.Probe.Matches(vid, pid, page, input, output),
#endif
#if VIA_PROBE
            "via-raw" => f.Usage is { } usage && Adapter.QmkVia.Probe.Matches(vid, pid, page, usage, input, output),
#endif
            _ => true
        };
    }

    // Match each collection separately. Keep all of them for the card, but count and
    // export just the strongest representative of each physical device.
    private Device[] Project(InventoryEntry[] entries, ProtocolMatcher matcher,
        out HardwareFingerprint[] representatives)
    {
        Dictionary<Candidate, UnmatchedDevice> next = [];
        List<Device> cards = [];
        List<HardwareFingerprint> devices = [];
        // No parent or container evidence: retain the legacy VID/PID bucket and ID,
        // without inventing a physical key or attaching it to a known parent.
        foreach (var group in entries.Where(e => e.Hid)
            .GroupBy(e => (e.Fingerprint.Vid, e.Fingerprint.Pid, e.PhysicalGroupKey)))
        {
            var (vid, pid, key) = group.Key;
            var collections = group.Select(e => e.Fingerprint).OrderBy(f => f.Interface)
                .ThenBy(f => f.UsagePage).ThenBy(f => f.Usage).ThenByDescending(f => f.InputLength).ToArray();
            var best = collections.Select(f => (Device: f, Match: matcher.Match(f)))
                .Where(pair => Compatible(pair.Device, pair.Match))
                .OrderByDescending(pair => pair.Match.Kind).FirstOrDefault();
            devices.Add(best.Device ?? collections[0]);
            // Dedicated bindings own these collections. Packs never supply a write handler.
            if ((vid, pid) is (0x1532, 0x00E5 or 0x00E6) or (0x0B05, 0x1C7D or 0x1ACE)
                or (0x054C, 0x0FA8 or 0x0DF2) or (0x0DB0, 0x0076 or 0x84DF)
                or (0x1A2C, 0x151D) or (0x2207, 0x0019)) continue;
            if (best.Match?.Rule is not { } rule)
            {
                if ((vid, pid) is (0x0451, 0xACE1) or (0x3679, 0x0001) or (0x18D1, 0xD002)) continue;
                var nameHint = group.Select(e => e.Product).OfType<string>().Order(StringComparer.Ordinal).FirstOrDefault();
                var candidate = new Candidate(key, best.Device ?? collections[0], nameHint ?? "HID",
                    collections.Select(f => f.Interface).Distinct().Count());
                next[candidate] = pending.GetValueOrDefault(candidate) ??
                    new(Guid.NewGuid().ToString("N"), candidate.Name, "HID", candidate.Interfaces, $"{vid:X4}:{pid:X4}");
                continue;
            }
            string product = $"{vid:X4}:{pid:X4}";
            var family = rule.ProtocolFamily;
            var category = family switch
            {
                "via-raw" or "hid-io-65" => DeviceCategory.Keyboard,
                "hid-feature-90" => DeviceCategory.Pointer,
                _ => DeviceCategory.Deck
            };
            var name = FriendlyName(vid, pid, rule, group.Select(e => e.Product).OfType<string>());
            var summary = new HidSummary([.. collections.Select(f => new HidCollection((int?)f.Interface ?? -1,
                f.UsagePage ?? 0, f.Usage ?? 0, f.InputLength ?? 0, f.OutputLength ?? 0, f.FeatureLength ?? 0))]);
            var id = "protocol/" + product + (key == null ? "" : "/" + key);
            cards.Add(HardwareReads.Device(id, vid == 0x046D ? "logitech" : vid == 0x1B1C ? "corsair" : family,
                category, $"仅识别 · {family}", name, new Slot(summary, Access.Read)) with
            {
                FriendlyName = name, PhysicalGroupKey = key,
                Details = [product, $"{best.Match.Kind} · {family} · 仅识别协议，未开放读取或控制"]
            });
        }
        devices.AddRange(entries.Where(e => !e.Hid).Select(e => e.Fingerprint));
        if (!pending.Keys.SequenceEqual(next.Keys))
        {
            ClearSelections();
            pending = next;
        }
        representatives = [.. devices];
        return [.. cards];
    }

    private static string FriendlyName(ushort? vid, ushort? pid, DeviceRule rule, IEnumerable<string> products)
    {
        var product = products.Where(p => p.ToUpperInvariant() is not ("USB RECEIVER" or "RECEIVER" or
            "USB INPUT DEVICE" or "HID DEVICE" or "USB DEVICE" or "USB COMPOSITE DEVICE"))
            .Order(StringComparer.Ordinal).FirstOrDefault();
        if (product != null) return product;
        if (InventoryEntry.CleanName(rule.Model) is { } model) return model;
        return (vid, pid, rule.ProtocolFamily) switch
        {
#if HIDPP_PROBE
            (0x046D, { } id, "hidpp2") when Adapter.LogitechHidpp.Probe.Classify(id) != Adapter.LogitechHidpp.Link.Usb
                => "Logitech Receiver",
#endif
            (0x046D, _, _) => "Logitech 外设",
            (_, _, "via-raw") => "VIA 键盘",
            (_, _, "hid-io-65") => "USB 键盘",
            (_, _, "hid-feature-90") => "USB 鼠标",
            (_, _, "usb-audio") => "USB 音频设备",
            (_, _, "lamp-array" or "hid-ff00-761") => "灯光控制器",
            _ => "USB 外设"
        };
    }

    public ProtocolOverview Inspect(HubSnapshot snapshot, bool reload)
    {
        lock (gate) return InspectCore(snapshot, reload);
    }

    private ProtocolOverview InspectCore(HubSnapshot snapshot, bool reload)
    {
        if (report == null || reload)
        {
            report = loader.Load();
            matcher = new(report);
            ClearSelections();
            incomplete = snapshot.GlobalMaintenance || snapshot.MaintenanceVendors.Count != 0 ||
                snapshot.Devices.Values.Any(d => d.Handle != HandleState.Acquired);
            if (incomplete) inventory = [];
            else
            {
                try { Project(scan().ToArray(), matcher, out inventory); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception)
                { incomplete = true; inventory = []; }
            }
        }
        var fingerprints = inventory.Where(f => !f.Nvml ||
            snapshot.Devices.Values.Any(d => d.Category == DeviceCategory.Gpu && d.Label == "NVML")).ToList();
        foreach (var device in snapshot.Devices.Values.Where(d => d.Connected && d.Handle == HandleState.Acquired))
        {
            if (device.Find<DisplayTopology>() is { } topology)
                foreach (var output in topology.Outputs)
                    if (output.Id.Split('#') is [_, { Length: 7 } product, ..])
                        fingerprints.Add(new(DisplayEdid: product));
            if (device.Find<Telemetry>()?.Metrics.FirstOrDefault(m => m.Key == "board.chip")
                is { Value: > 0 and <= ushort.MaxValue } chip)
                fingerprints.Add(new(ChipId: (ushort)chip.Value));
        }
        bool paused = snapshot.GlobalMaintenance || snapshot.MaintenanceVendors.Count != 0;
        if (paused) ClearSelections();
        if (overview != null && fingerprints.SequenceEqual(matched) && overview.InventoryIncomplete == incomplete)
            return overview;
        selections.Clear();
        foreach (var (candidate, device) in pending) selections.Add(device.Key, candidate.Fingerprint);
        matched = [.. fingerprints];
        var matches = matched.Select(matcher!.Match).ToArray();
        return overview = new([.. report.Packs.Select(p => new ProtocolPackStatus(p.Id, p.Source == PackSource.User,
                p.Rules.Length, matches.Count(m => m.Pack == p)))],
            [.. report.Diagnostics.Select(d => d.FileName.Length == 0 ? d.Source.ToString() : d.FileName)],
            matches.Count(m => m.Kind == MatchKind.Exact), matches.Count(m => m.Kind == MatchKind.Family),
            matches.Count(m => m.Kind == MatchKind.Unknown), incomplete) { Unmatched = pending.Values.ToImmutableArray() };
    }

    public string Export()
    {
        var json = HardwareFingerprintExporter.Export(matched, matcher ?? throw new InvalidOperationException());
        string directory = reportDirectory ?? Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData), "UniHub", "reports");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, $"axis-hardware-report-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json");
        string temp = path + ".tmp";
        var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
            using (var writer = new StreamWriter(stream)) writer.Write(json);
            File.Move(temp, path);
            return path;
        }
        catch { File.Delete(temp); throw; }
    }
}
