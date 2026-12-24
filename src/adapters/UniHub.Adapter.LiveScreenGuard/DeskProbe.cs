using UniHub.Shared;

namespace UniHub.Adapter.LiveScreenGuard;

// Report lengths include the report ID. Never expose the HID path or consume key events.
public readonly record struct DeskInterface(ushort Vid, ushort Pid, int Interface, ushort Page,
    ushort Usage, int InputBytes, int OutputBytes, int FeatureBytes);

public enum DeskStatus { Offline, Incomplete, Online }

public sealed record DeskDevice(string Id, string Model, ushort Vid, ushort Pid,
    DeskStatus Status, IReadOnlyList<DeskInterface> Interfaces)
{
    public Access Access => Access.Read;

    // Only the in-memory preview is available. Key events require a separate explicit subscription.
    public Driver? CreatePreview() => Status == DeskStatus.Online && (Vid, Pid) != (0x2207, 0x0019)
        ? new Driver(Vid, Pid) : null;
}

public static class DeskProbe
{
    // Link the same zero-access, ancestor-filtered metadata reader as the host.
    public static IReadOnlyList<DeskDevice> Scan() =>
        Snapshot(UniHub.Host.Inventory.WindowsHid.Scan().Select(e => new DeskInterface(
            e.Vid, e.Pid, e.Interface, e.Page, e.Usage, e.InputBytes, e.OutputBytes, e.FeatureBytes)));

    public static IReadOnlyList<DeskDevice> Snapshot(IEnumerable<DeskInterface> interfaces)
    {
        var byId = interfaces.ToLookup(e => (e.Vid, e.Pid));

        DeskDevice Device(string id, string model, params DeskInterface[] expected)
        {
            var key = (expected[0].Vid, expected[0].Pid);
            var found = byId[key].OrderBy(e => e.Interface).ToArray();
            // An ambiguous or partial collection is diagnostic only.
            var status = found.Length == 0 ? DeskStatus.Offline :
                found.SequenceEqual(expected) ? DeskStatus.Online : DeskStatus.Incomplete;
            return new(id, model, key.Vid, key.Pid, status, Array.AsReadOnly(found));
        }

        DeskDevice[] candidates =
        [
            Device("lx800", "TCOMAS LX800",
                new(0x1A2C, 0x151D, 0, 0xFF06, 1, 441, 441, 0),
                new(0x1A2C, 0x151D, 1, 0xFF06, 1, 17, 1025, 0)),
            Device("dashboard-iii", "MSI Dynamic Dashboard III · 3.99″",
                new DeskInterface(0x0DB0, 0x84DF, -1, 0xFF0A, 0x000A, 64, 1024, 0)),
            Device("ulanzi", "Ulanzi 按键台",
                new(0x2207, 0x0019, 0, 0x000C, 1, 1025, 1025, 0),
                new(0x2207, 0x0019, 1, 0x0001, 6, 9, 2, 0))
        ];
        return candidates.Where(d => d.Interfaces.Count != 0).ToArray();
    }
}
