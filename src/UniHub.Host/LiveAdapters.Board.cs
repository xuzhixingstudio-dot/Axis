using UniHub.Shared;

namespace UniHub.Host;

internal static partial class LiveAdapters
{
    // Local CIM retains BIOS, PCIe and NVMe. Only the Daemon adds privileged CPU/board readings.
    static partial void AddBoardSource(ref Func<Device[]> source) => source = Motherboard;
}
