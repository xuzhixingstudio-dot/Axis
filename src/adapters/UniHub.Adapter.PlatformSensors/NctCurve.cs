using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.Adapter.PlatformSensors;

internal enum NctSource { Cpu, System, Vrm, Pch }

// Software curve. The daemon calls Refresh to advance it. No firmware curve or source is persisted.
internal sealed record NctCurve(NctSource Source, ImmutableArray<FanPoint> Points,
    int StepUpMs = 0, int StepDownMs = 8000, int RiseC = 1, int FallC = 3)
{
    internal bool ValidFor(int minimum) =>
        Enum.IsDefined(Source) && !Points.IsDefault && Points.Length == 4 &&
        new FollowTemperature(0) { Points = Points }.ValidFor(minimum) &&
        StepUpMs is >= 0 and <= 2000 && StepDownMs is >= 0 and <= 30000 &&
        RiseC is >= 1 and <= 5 && FallC is >= 1 and <= 10;
}

internal sealed class NctCurveResponse(NctCurve curve)
{
    private int? accepted;
    private int pending;
    private long since;

    internal int Read(Nct6687PawnIoReader.Ec ec, TimeProvider clock)
    {
        ushort register = (ushort)(0x100 + 2 * (int)curve.Source);
        int whole = ec.Read(register);
        int fraction = ec.Read((ushort)(register + 1));
        if (whole is 0 or >= 125 || fraction is not (0 or 128))
            throw new IOException("Invalid curve temperature");
        return Evaluate(whole + (fraction >> 7), clock);
    }

    internal int Evaluate(int temperature, TimeProvider clock)
    {
        var points = curve.Points;
        // Bypass both deadband and delay at the last point.
        if (accepted == null || temperature >= points[^1].Celsius)
        {
            accepted = temperature;
            pending = 0;
        }
        else
        {
            int delta = temperature - accepted.Value;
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

        int t = accepted.Value;
        if (t <= points[0].Celsius) return points[0].DutyPercent;
        for (int i = 1; i < points.Length; i++)
        {
            var a = points[i - 1];
            var b = points[i];
            if (t > b.Celsius) continue;
            double f = (double)(t - a.Celsius) / (b.Celsius - a.Celsius);
            return (int)Math.Round(a.DutyPercent + f * (b.DutyPercent - a.DutyPercent));
        }
        return points[^1].DutyPercent;
    }
}
