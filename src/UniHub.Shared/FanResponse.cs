using System.Collections.Immutable;

namespace UniHub.Shared;

public sealed class FanResponse(ImmutableArray<FanPoint> points, FanTiming? timing = null)
{
    private uint? accepted;
    private long since;
    private int pending;
    private readonly FanTiming curve = timing ?? new();

    public uint Evaluate(uint temperature, TimeProvider clock)
    {
        // Bypass both deadband and delay at the last point.
        if (accepted == null || temperature >= points[^1].Celsius)
        {
            accepted = temperature;
            pending = 0;
        }
        else
        {
            int delta = (int)temperature - (int)accepted.Value;
            int direction = delta >= curve.RiseC ? 1 : delta <= -curve.FallC ? -1 : 0;
            if (direction != pending)
            {
                pending = direction;
                since = clock.GetTimestamp();
            }
            if (direction != 0 && clock.GetElapsedTime(since).TotalMilliseconds >=
                (direction > 0 ? curve.StepUpMs : curve.StepDownMs))
            {
                accepted = temperature;
                pending = 0;
            }
        }

        var t = (int)accepted.Value;
        if (t <= points[0].Celsius) return (uint)points[0].DutyPercent;
        for (int i = 1; i < points.Length; i++)
        {
            var a = points[i - 1];
            var b = points[i];
            if (t > b.Celsius) continue;
            var fraction = (double)(t - a.Celsius) / (b.Celsius - a.Celsius);
            return (uint)Math.Round(a.DutyPercent + fraction * (b.DutyPercent - a.DutyPercent));
        }
        return (uint)points[^1].DutyPercent;
    }
}
