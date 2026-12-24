using System.ComponentModel;
using UniHub.Core.Protocols;
using UniHub.Ipc;
using UniHub.Shared;

namespace UniHub.Host;

// Serialized by UnifiedLiveHubClient. Only the interactive process touches the user's files.
internal sealed class ProtocolDiagnostics(DevicePackLoader loader, Func<IEnumerable<HardwareFingerprint>> scan,
    string? reportDirectory = null) : IProtocolDiagnostics
{
    private PackLoadReport? report;
    private ProtocolMatcher? matcher;
    private HardwareFingerprint[] inventory = [], matched = [];
    private ProtocolOverview? overview;
    private bool incomplete;
    private readonly Lock gate = new();

    internal Device[] ReadCards()
    {
        // Never hold the diagnostics lock across a native scan. The source has a timeout.
        var fresh = scan().ToArray();
        lock (gate)
        {
            report ??= loader.Load();
            matcher ??= new(report);
            inventory = fresh;
            incomplete = false;
            return Cards(inventory, matcher);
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

    internal static Device[] Cards(IEnumerable<HardwareFingerprint> inventory, ProtocolMatcher matcher)
    {
        List<Device> cards = [];
        foreach (var group in inventory.Where(f => !f.Nvml && f.Vid != null && f.Pid != null)
            .GroupBy(f => (f.Vid, f.Pid)))
        {
            var (vid, pid) = group.Key;
            // Dedicated bindings own these collections. Packs never supply a write handler.
            if ((vid, pid) is (0x1532, 0x00E5 or 0x00E6) or (0x0B05, 0x1C7D or 0x1ACE)
                or (0x054C, 0x0FA8 or 0x0DF2) or (0x0DB0, 0x0076 or 0x84DF)
                or (0x1A2C, 0x151D) or (0x2207, 0x0019)) continue;
            var match = group.Select(f => (Device: f, Match: matcher.Match(f)))
                .Where(pair => Compatible(pair.Device, pair.Match))
                .Select(pair => pair.Match).OrderByDescending(m => m.Kind).FirstOrDefault();
            if (match?.Rule is not { } rule || match.Kind == MatchKind.Unknown) continue;
            string product = $"{vid:X4}:{pid:X4}";
            var family = rule.ProtocolFamily;
            var category = family switch
            {
                "via-raw" or "hid-io-65" => DeviceCategory.Keyboard,
                "hidpp2" or "hid-feature-90" => DeviceCategory.Pointer,
                _ => DeviceCategory.Deck
            };
            var summary = new HidSummary([.. group.Select(f => new HidCollection((int?)f.Interface ?? -1,
                f.UsagePage ?? 0, f.Usage ?? 0, f.InputLength ?? 0, f.OutputLength ?? 0, f.FeatureLength ?? 0))]);
            cards.Add(HardwareReads.Device("protocol/" + product, vid == 0x046D ? "logitech" : vid == 0x1B1C ? "corsair" : family,
                category, $"{family} · 已识别 · 只读", rule.Model ?? $"{family} · {product}", new Slot(summary, Access.Read))
                with { Details = [product, $"{match.Kind} · {family} · 仅识别协议，未开放写入"] });
        }
        return [.. cards];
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
            overview = null;
            incomplete = snapshot.GlobalMaintenance || snapshot.MaintenanceVendors.Count != 0 ||
                snapshot.Devices.Values.Any(d => d.Handle != HandleState.Acquired);
            if (incomplete) inventory = [];
            else
            {
                try { inventory = scan().ToArray(); }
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
        if (overview != null && fingerprints.SequenceEqual(matched)) return overview;
        matched = [.. fingerprints];
        var matches = matched.Select(matcher!.Match).ToArray();
        return overview = new([.. report.Packs.Select(p => new ProtocolPackStatus(p.Id, p.Source == PackSource.User,
                p.Rules.Length, matches.Count(m => m.Pack == p)))],
            [.. report.Diagnostics.Select(d => d.FileName.Length == 0 ? d.Source.ToString() : d.FileName)],
            matches.Count(m => m.Kind == MatchKind.Exact), matches.Count(m => m.Kind == MatchKind.Family),
            matches.Count(m => m.Kind == MatchKind.Unknown), incomplete);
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
