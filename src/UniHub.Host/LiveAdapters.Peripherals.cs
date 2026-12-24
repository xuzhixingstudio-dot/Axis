#if HIDPP_PROBE || VIA_PROBE
using System.Collections.Immutable;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using UniHub.Host.Inventory;
using Endpoint = UniHub.Host.Inventory.Endpoint;
using UniHub.Ipc;
using UniHub.Shared;
#if HIDPP_PROBE
using Hidpp = UniHub.Adapter.LogitechHidpp;
#endif
#if VIA_PROBE
using Via = UniHub.Adapter.QmkVia;
#endif

namespace UniHub.Host;

internal static partial class LiveAdapters
{
    static partial void AddPeripheralSource(ref IReadOnlyPeripheralSource? source) =>
        source = new PeripheralSource();
}

internal sealed partial class PeripheralSource : IGuardedPeripheralSource
{
    private Func<string, string, bool> admitted = (_, _) => false;
    private Func<CancellationToken> currentPoll = () => default;
    public void BindGuard(Func<string, string, bool> canRead, Func<CancellationToken> poll) =>
        (admitted, currentPoll) = (canRead, poll);
    private readonly Dictionary<string, Connection> connections = [];
    private bool first = true;

    // These path-bearing objects never cross the Host boundary.
    private sealed record Port(string Path, Endpoint Endpoint, long Arrival);
    private sealed record Candidate(string Key, string Vendor, string? Name, Port[] Ports,
        DeviceCategory? Category, HidSummary Summary);

    private sealed class Connection(Candidate candidate)
    {
        public Port[] Ports { get; } = candidate.Ports;
#if HIDPP_PROBE
        public Hidpp.ReadOnlyReceiver? Receiver { get; set; }
#endif
#if VIA_PROBE
        public Via.Snapshot? Keyboard { get; set; }
        public long RefreshAt { get; set; }
#endif
    }

    // LiveReadOnlyHubClient serializes calls and coalesces slow polls. No work
    // escapes Read, including on a timeout. Defer active discovery past startup.
    public ImmutableArray<Device> Read()
    {
#if HIDPP_PROBE
        lock (sourceGate)
        {
            collecting.Clear();
            try { return ScanPeripherals(); }
            finally { targets = collecting.ToImmutableDictionary(); }
        }
#else
        return ScanPeripherals();
#endif
    }

    private ImmutableArray<Device> ScanPeripherals()
    {
        var token = currentPoll();
        token.ThrowIfCancellationRequested();
        if (first) { first = false; return []; }
        if (!SessionAgent.LocalSession.Unlocked()) { connections.Clear(); return []; }
        var candidates = Scan().ToArray();
        foreach (var key in connections.Keys.Except(candidates.Select(c => c.Key)).ToArray())
            connections.Remove(key);
        var tasks = new List<Task<Device[]>>();
        foreach (var candidate in candidates)
        {
            if (!connections.TryGetValue(candidate.Key, out var connection) ||
                !candidate.Ports.SequenceEqual(connection.Ports))
                connections[candidate.Key] = connection = new(candidate);
            tasks.Add(Task.Run(() => ReadConnection(candidate, connection, token)));
        }
        return [.. Task.WhenAll(tasks).GetAwaiter().GetResult().SelectMany(devices => devices)];
    }

    private static IEnumerable<Candidate> Scan()
    {
        var entries = new List<(InventoryEntry Entry, string Path, Endpoint Endpoint)>();
        string path = "";
        // Both callbacks are synchronous for the same collection, after the
        // common blocked-device and complete PnP ancestor check.
        WindowsHid.Scan((p, _) => path = p, (e, parent, product) =>
        {
            var entry = new InventoryEntry(new(e.Vid, e.Pid), parent, product);
            if (entry.PhysicalGroupKey != null) entries.Add((entry, path, e));
        });
        foreach (var group in entries.GroupBy(x => x.Entry.PhysicalGroupKey!))
        {
            var endpoints = group.Select(x => x.Endpoint).ToArray();
            if (endpoints.Select(e => (e.Vid, e.Pid)).Distinct().Count() != 1) continue;
            var matches = group.Where(x => Vendor(x.Endpoint) != null).OrderBy(x => x.Endpoint.InputBytes).ToArray();
            if (matches.Length == 0 || matches.Select(x => Vendor(x.Endpoint)).Distinct().Count() != 1 ||
                matches.Select(x => x.Endpoint.InputBytes).Distinct().Count() != matches.Length) continue;
            var vendor = Vendor(matches[0].Endpoint)!;
            var ports = matches.Select(x => new Port(x.Path, x.Endpoint, Arrival(x.Path))).ToArray();
            if (ports.Any(p => p.Arrival <= 0)) continue;
            var summary = new HidSummary([.. endpoints.Select(e => new HidCollection(e.Interface, e.Page,
                e.Usage, e.InputBytes, e.OutputBytes, e.FeatureBytes))]);
            var categories = endpoints.Where(e => e.Page == 1 && e.Usage is 2 or 6)
                .Select(e => e.Usage == 2 ? DeviceCategory.Pointer : DeviceCategory.Keyboard).Distinct().ToArray();
            yield return new(group.Key, vendor, matches[0].Entry.Product, ports,
                categories.Length == 1 ? categories[0] : null, summary);
        }
    }

    private static string? Vendor(Endpoint e)
    {
#if HIDPP_PROBE
        if (Hidpp.Probe.Matches(e.Vid, e.Pid, e.Page, e.InputBytes, e.OutputBytes)) return "logitech";
#endif
#if VIA_PROBE
        if (Via.Probe.Matches(e.Vid, e.Pid, e.Page, e.Usage, e.InputBytes, e.OutputBytes)) return "via-raw";
#endif
        return null;
    }

    private async Task<Device[]> ReadConnection(Candidate c, Connection connection, CancellationToken token)
    {
        string id = c.Vendor + "/" + c.Key;
        var gate = new DesktopSession.PeripheralGate(c.Vendor,
            target => !token.IsCancellationRequested && admitted(c.Vendor, id) && admitted(c.Vendor, target) && SessionAgent.LocalSession.Unlocked(),
            () => c.Ports.All(p => Arrival(p.Path) == p.Arrival), () => DetectConflicts(c.Vendor));
        Device[] Metadata()
        {
#if HIDPP_PROBE
            if (c.Vendor == "logitech" && gate.Warning != null)
            {
                var paused = targets.Values.Where(t => t.Candidate.Key == c.Key &&
                    t.Candidate.Ports.SequenceEqual(c.Ports)).ToArray();
                if (paused.Length > 0)
                {
                    foreach (var target in paused)
                        collecting[target.Reading.DeviceId] = target with { Reading = target.Reading with { Conflict = true } };
                    return [.. paused.Select(t => t.Card with
                    {
                        Details = [gate.Warning], Capabilities = ImmutableDictionary<CapabilityId, Slot>.Empty
                            .Add(c.Summary.Id, new(c.Summary, Access.Read))
                    })];
                }
            }
#endif
            // A receiver alone does not identify the category of its paired
            // devices. In that case leave identification to ProtocolDiagnostics.
            if (gate.Warning is not { } warning || c.Category is not { } category) return [];
            var name = c.Name ?? "USB HID";
            return [new Device(id, c.Vendor, category, "仅识别", name,
                ImmutableDictionary<CapabilityId, Slot>.Empty.Add(c.Summary.Id, new(c.Summary, Access.Read)))
                { PhysicalGroupKey = c.Key, FriendlyName = name, Details = [warning] }];
        }
        FileStream Open(Port port) => new(port.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite,
            1, FileOptions.Asynchronous);

        try
        {
            if (!gate.Check(id)) return Metadata();
#if HIDPP_PROBE
            if (c.Vendor == "logitech")
            {
                var receiver = connection.Receiver ??= new(c.Ports[0].Endpoint.Pid);
                FileStream? Pipe(int size) => c.Ports.FirstOrDefault(p => p.Endpoint.InputBytes == size) is { } p
                    ? Open(p) : null;
                var values = await receiver.ReadAsync(slot => gate.Check(id + "/" + slot),
                    () => Pipe(7), () => Pipe(20), token).ConfigureAwait(false);
                if (gate.Warning != null) return Metadata();
                return [.. values.Select(s =>
                {
                    var name = InventoryEntry.CleanName(s.Model) ?? c.Name ?? "Logitech HID++";
                    var slots = ImmutableDictionary.CreateBuilder<CapabilityId, Slot>();
                    if (s.Power?.Battery is { } battery) slots.Add(battery.Id, new(battery, Access.Read));
                    if (s.Polling is { } rate) slots.Add(rate.Id, new(rate, Access.Read));
                    if (!s.Sensors.IsEmpty)
                    {
                        int dpi = s.Sensors[0].Current;
                        slots.Add(CapabilityId.Dpi, new(new Dpi([dpi], 0, new(dpi, dpi, 1)), Access.Read));
                    }
                    var card = new Device(id + "/" + s.DeviceIndex, c.Vendor, s.Category!.Value, "HID++ · 只读",
                        name, slots.ToImmutable()) { PhysicalGroupKey = c.Key, FriendlyName = name,
                            Details = [$"HID++ {s.Protocol} · {Hidpp.Probe.Classify(c.Ports[0].Endpoint.Pid)}"] };
                    Observe(c, receiver, card, s);
                    return card;
                })];
            }
#endif
#if VIA_PROBE
            if (c.Vendor == "via-raw")
            {
                if (Environment.TickCount64 >= connection.RefreshAt)
                {
                    connection.Keyboard = null;
                    connection.RefreshAt = Environment.TickCount64 + 60_000;
                    connection.Keyboard = await Via.ReadOnlyKeyboard.ReadAsync(() => Open(c.Ports.Single()),
                        () => gate.Check(id), token).ConfigureAwait(false);
                }
                if (connection.Keyboard is not { } state) return [];
                var name = c.Name ?? "VIA 键盘";
                var detail = $"VIA v{state.Version} · {state.Layers} 层 · 只读";
                return [new Device(id, c.Vendor, DeviceCategory.Keyboard, detail, name,
                    ImmutableDictionary<CapabilityId, Slot>.Empty.Add(c.Summary.Id, new(c.Summary, Access.Read)))
                    { PhysicalGroupKey = c.Key, FriendlyName = name, Details = [detail] }];
            }
#endif
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
            or OperationCanceledException or TimeoutException or Win32Exception or NotSupportedException)
        {
            return Metadata();
        }
        return [];
    }

    private static ImmutableArray<Conflict> DetectConflicts(string vendor)
    {
        var found = DesktopSession.DetectConflicts();
#if HIDPP_PROBE
        if (vendor == "logitech" && !found.Any(x => x.VendorKey == vendor) && MemoryManagerActive())
            return found.Add(new("OMM", vendor, "罗技软件正在管理设备，已暂停查询"));
#endif
        return found;
    }

    // Replugging the same device into the same port can reuse both the path and
    // container. Validate the current devnode's last arrival before each query.
    private static long Arrival(string path)
    {
        var instance = new PropertyKey(new("78C34FC8-104A-4ACA-9EA4-524D52996E57"), 256);
        var arrival = new PropertyKey(new("83DA6326-97A6-4088-9453-A1923F573B29"), 102);
        byte[] data = new byte[512];
        int length = data.Length;
        if (CM_Get_Device_Interface_PropertyW(path, in instance, out var type, data, ref length, 0) != 0 ||
            type != 0x12 || length is < 4 or > 512 || length % 2 != 0 ||
            CM_Locate_DevNodeW(out var node, Encoding.Unicode.GetString(data, 0, length).TrimEnd('\0'), 0) != 0)
            return 0;
        length = sizeof(long);
        return CM_Get_DevNode_PropertyW(node, in arrival, out type, out long value, ref length, 0) == 0 &&
            type == 0x10 && length == sizeof(long) ? value : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct PropertyKey(Guid format, uint id)
    {
        public readonly Guid Format = format;
        public readonly uint Id = id;
    }

    [DllImport("cfgmgr32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_Interface_PropertyW(string path, in PropertyKey key, out uint type,
        [Out] byte[] value, ref int length, uint flags);
    [DllImport("cfgmgr32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int CM_Locate_DevNodeW(out uint node, string instance, uint flags);
    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern int CM_Get_DevNode_PropertyW(uint node, in PropertyKey key, out uint type,
        out long value, ref int length, uint flags);
}
#endif
