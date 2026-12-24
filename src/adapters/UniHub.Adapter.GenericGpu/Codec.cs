using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.Adapter.GenericGpu;

public static class Codec
{
    // D3DKMT_ADAPTER_PERFDATA. Conservative display bounds, not thermal limits.
    public static Telemetry? Decode(uint temperature, uint fanRpm, uint power)
    {
        var metrics = ImmutableArray.CreateBuilder<Metric>();
        if (temperature is > 0 and <= 1500)
            metrics.Add(new("temperature", "显卡温度", temperature / 10m, "°C", 1));
        if (fanRpm is > 0 and <= 30000)
            metrics.Add(new("fanRpm", "风扇转速", fanRpm, "RPM", 0));
        if (power is > 0 and <= 1000)
            metrics.Add(new("powerPercent", "功耗百分比", power / 10m, "%", 1));
        return metrics.Count == 0 ? null : new("D3DKMT", metrics.ToImmutable());
    }
}
