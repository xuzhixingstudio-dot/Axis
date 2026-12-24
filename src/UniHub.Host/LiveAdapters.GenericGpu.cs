#if GENERIC_GPU
using System.Collections.Immutable;
using UniHub.Ipc;
using UniHub.Adapter.GenericGpu;

namespace UniHub.Host;

internal static partial class LiveAdapters
{
    static partial void AddGpuSource(ref IReadOnlyGpuSource? source) => source = new GenericGpuSource();

    private sealed class GenericGpuSource : IReadOnlyGpuSource
    {
        private readonly Driver driver = new();

        public ImmutableArray<GpuTelemetrySnapshot> Read() =>
            [.. driver.Read().Select(r => new GpuTelemetrySnapshot(r.Key, r.VendorKey, r.Model, r.Telemetry))];
    }
}
#endif
