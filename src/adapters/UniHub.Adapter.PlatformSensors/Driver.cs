using UniHub.Shared;
using UniHub.Transport;

namespace UniHub.Adapter.PlatformSensors;

public sealed class Driver : IReadOnlySource<Telemetry>
{
    private long samples;

    public Telemetry Read() => (Telemetry)ReadSlot().Value;

    public Slot ReadSlot()
    {
        var sample = Probe.Capture();
        var slot = Codec.Decode(sample);
        var telemetry = (Telemetry)slot.Value;
        var count = telemetry.Samples == 0 ? Interlocked.Read(ref samples) : Interlocked.Increment(ref samples);
        return slot with { Value = telemetry with { Samples = count } };
    }
}
