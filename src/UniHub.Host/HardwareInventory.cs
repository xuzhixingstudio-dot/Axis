using UniHub.Core.Protocols;
using UniHub.Shared;

namespace UniHub.Host;

internal static class HardwareInventory
{
    // The exact product each live card stands for, connected or not. Packs then supply its finishes.
    internal static HardwareFingerprint? Identify(Device device) => device switch
    {
        { Id: "pointer" } => new(0x1532, 0x00E6, 3, 0x000C, 1, 91),
        { Id: "he" } => new(0x0B05, 0x1C7D, 1, 0xFF00, 1, 65),
        { Id: "headset" } => new(0x054C, 0x0FA8, 5, 0xFF04, 1, 64),
        { Id: "gpu" } when device.Model.EndsWith("RTX 5090 D", StringComparison.OrdinalIgnoreCase) => new(0x10DE, 0x2B87, Nvml: true),
        // The lighting controller is shared by many boards. Only this model has a declared finish.
        { Id: "board" } when device.Model.Contains("MEG X870E GODLIKE", StringComparison.OrdinalIgnoreCase) =>
            new(0x0DB0, 0x0076, 0, 0xFF00, 1, 761, ReportId: 80),
        _ when device.Id.StartsWith("display/", StringComparison.Ordinal) &&
            device.Id.Split('#') is [_, { Length: 7 } product, ..] => new(DisplayEdid: product),
        _ => null
    };

    internal static InventoryEntry[] Scan()
    {
        List<InventoryEntry> entries = [];
        Inventory.WindowsHid.Scan(null, (endpoint, parent, product) =>
        {
            var fingerprint = new HardwareFingerprint(endpoint.Vid, endpoint.Pid,
                endpoint.Interface < 0 ? null : (byte)endpoint.Interface, endpoint.Page, endpoint.Usage)
            {
                InputLength = (ushort)endpoint.InputBytes,
                OutputLength = (ushort)endpoint.OutputBytes,
                FeatureLength = (ushort)endpoint.FeatureBytes
            };
            entries.Add(new(fingerprint, parent, product));
        });
        foreach (var pid in Adapter.PlatformSensors.Probe.GraphicsProducts())
            entries.Add(new(new(0x10DE, pid, Nvml: true)));
        // Collapse repeated enumeration of the same collection within a physical device.
        return [.. entries.DistinctBy(e => (e.PhysicalGroupKey, e.Fingerprint, e.Product))];
    }
}
