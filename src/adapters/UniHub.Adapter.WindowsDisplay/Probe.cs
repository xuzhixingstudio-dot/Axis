using System.Runtime.Versioning;

namespace UniHub.Adapter.WindowsDisplay;

[SupportedOSPlatform("windows")]
public sealed class Probe
{
    public string[] ReadVirtualAdapters() => VirtualAdapters.Read();
    public Output[] ReadTopology() => DisplayConfig.Read();

    public DisplaySample[] Read()
    {
        var outputs = ReadTopology();
        return outputs.Select(o => new DisplaySample(o,
            Codec.CanProbe(o, outputs) ? PhysicalMonitor.ReadAll(o.Source, Codec.IsM10s(o)) : [])).ToArray();
    }
}
