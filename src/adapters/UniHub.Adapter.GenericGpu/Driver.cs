using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.Adapter.GenericGpu;

public sealed record Reading(string Key, string VendorKey, string Model, Telemetry Telemetry);

public sealed class Driver
{
    private readonly IKmt kmt;
    public Driver() : this(new Kmt()) { }
    internal Driver(IKmt kmt) => this.kmt = kmt;

    public DeviceCategory Category => DeviceCategory.Gpu;
    public Access Access => Access.Read;

    public ImmutableArray<Reading> Read()
    {
        var adapters = new AdapterInfo[64];
        var readings = ImmutableArray.CreateBuilder<Reading>();
        var seen = new HashSet<(ulong, uint)>();
        try
        {
            int count = kmt.Enumerate(adapters);
            foreach (var adapter in adapters.AsSpan(0, count))
            {
                if (adapter.Handle == 0 || adapter.Luid == 0) continue;
                uint physicalCount = kmt.Count(adapter.Handle);
                if (physicalCount > 32) continue;
                for (uint index = 0; index < physicalCount; index++)
                {
                    var ids = kmt.Identity(adapter.Handle, index);
                    if (ids.Index != index || !Probe.Matches(ids.Vendor, ids.Device)) continue;
                    var sample = kmt.Performance(adapter.Handle, index);
                    if (sample.Index != index ||
                        Codec.Decode(sample.Temperature, sample.FanRpm, sample.Power) is not { } telemetry ||
                        !seen.Add((adapter.Luid, index))) continue;

                    // Independent of NVML ordinals. Linked adapters share a LUID.
                    var vendor = ids.Vendor == 0x1002 ? "amd" : "intel";
                    var name = vendor == "amd" ? "AMD" : "Intel";
                    readings.Add(new($"gpu/{vendor}/{adapter.Luid:x16}/{index}", vendor,
                        $"{name} GPU ({ids.Vendor:X4}:{ids.Device:X4})", telemetry));
                }
            }
        }
        finally
        {
            // Enumeration opens the entire batch, including skipped and unvisited devices.
            var closed = new HashSet<uint>();
            bool failed = false;
            foreach (var adapter in adapters)
                if (adapter.Handle != 0 && closed.Add(adapter.Handle))
                    failed |= kmt.Close(adapter.Handle) != 0;
            if (failed) throw new InvalidOperationException("D3DKMTCloseAdapter failed.");
        }
        return readings.ToImmutable();
    }
}
