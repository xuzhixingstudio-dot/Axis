using UniHub.Shared;

namespace UniHub.ThermalGuard;

// A heartbeat is one complete sample. Never fill missing readings from a previous sample.
public readonly record struct Temperatures(double? Cpu = null, double? Gpu = null, double? TSensor = null)
{
    public double? Resolve(string source) => source switch
    {
        "CPU" => Valid(Cpu),
        "GPU" => Valid(Gpu),
        "T_SENSOR" => Valid(TSensor),
        "max(CPU, GPU)" when Valid(Cpu) is double cpu && Valid(Gpu) is double gpu => Math.Max(cpu, gpu),
        _ => null
    };

    private static double? Valid(double? value) => value is >= -40 and <= 150 ? value : null;
}

internal sealed class DampedCurve(FanChannel channel, TimeProvider clock)
{
    private double? accepted;
    private int direction;
    private long since;

    public void Reset()
    {
        accepted = null;
        direction = 0;
    }

    public int Update(double temperature, long now)
    {
        // Match the sandbox policy: a sustained change of at least 3°C, 2s up / 8s down.
        if (accepted is null) accepted = temperature;
        double delta = temperature - accepted.Value;
        int next = delta >= 3 ? 1 : delta <= -3 ? -1 : 0;
        if (direction != next)
        {
            direction = next;
            since = now;
        }
        if (direction != 0 && clock.GetElapsedTime(since, now) >= TimeSpan.FromSeconds(direction > 0 ? 2 : 8))
        {
            accepted = temperature;
            direction = 0;
        }
        return Interpolate(accepted.Value);
    }

    private int Interpolate(double temperature)
    {
        var points = channel.Curve;
        if (temperature <= points[0].Celsius) return points[0].DutyPercent;
        for (int i = 1; i < points.Length; i++)
        {
            var a = points[i - 1];
            var b = points[i];
            if (temperature > b.Celsius) continue;
            double fraction = (temperature - a.Celsius) / (b.Celsius - (double)a.Celsius);
            return (int)Math.Round(a.DutyPercent + fraction * (b.DutyPercent - a.DutyPercent));
        }
        return points[^1].DutyPercent;
    }
}
