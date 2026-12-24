using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.Ipc;

// Snapshot probes release handles before returning. They share the normal poll,
// pause and safe-leave guards, never a LivePeripheral command binding.
public interface IReadOnlyPeripheralSource
{
    ImmutableArray<Device> Read();
}

// The ID is local to the source (without "peripheral/"). Check before opening
// and before every report, including reports sent after a poll has timed out.
public interface IGuardedPeripheralSource : IReadOnlyPeripheralSource
{
    void BindGuard(Func<string, string, bool> canRead, Func<CancellationToken> currentPoll);
}

public interface IReadOnlyGpuSource
{
    ImmutableArray<GpuTelemetrySnapshot> Read();
}

// Key is a local logical ID. For a dedicated GPU fallback, use the corresponding
// "gpu" or "gpu/N" key. Other vendors use independent keys.
public sealed record GpuTelemetrySnapshot(string Key, string VendorKey, string Model, Telemetry Reading);

public sealed record ReadOnlySources(IReadOnlyPeripheralSource? Peripherals = null, IReadOnlyGpuSource? Gpu = null)
{
    internal const string PeripheralName = "Peripheral", PeripheralPrefix = "peripheral/";
    private const string GpuPrefix = "telemetry/";

    internal IEnumerable<LiveSource> Probes()
    {
        if (Peripherals != null)
            yield return new(PeripheralName, () => [.. Peripherals.Read()
                .Where(d => d.Category is DeviceCategory.Pointer or DeviceCategory.Keyboard &&
                    d.Capabilities.Values.All(s => s.Access == Access.Read && s.Value is not (FanCurve or GpuPowerLimit)))
                .Select(d => d with { Id = PeripheralPrefix + d.Id })], Optional: true);
        if (Gpu != null)
            yield return new("GPU", () => [.. Gpu.Read().Select(g => new Device(GpuPrefix + g.Key,
                g.VendorKey, DeviceCategory.Gpu, g.Reading.Source, g.Model,
                ImmutableDictionary<CapabilityId, Slot>.Empty.Add(CapabilityId.Telemetry, new(g.Reading, Access.Read))))],
                Optional: true);
    }

    // Check the same poll, after every source has returned. Never replace a dedicated GPU.
    internal static bool Covered(string id, ImmutableDictionary<string, Device> devices) =>
        id.StartsWith(GpuPrefix, StringComparison.Ordinal) &&
        devices.GetValueOrDefault(id[GpuPrefix.Length..]) is { Category: DeviceCategory.Gpu } dedicated &&
        dedicated.VendorKey.Equals(devices[id].VendorKey, StringComparison.OrdinalIgnoreCase);
}
