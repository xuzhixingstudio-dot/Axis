namespace UniHub.UI;

/// <summary>
/// Shape-preserving cubic (PCHIP) with one-sided three-point ends. The curve goes through every node, never overshoots between two of
/// them, and keeps its slope on the way through instead of flattening at each node. The sampling matches what the driver stores.
/// </summary>
internal static class MonotoneCubic
{
    /// <summary>Slope at every node. One cubic Bézier per interval with handles a third of the way out draws the curve exactly.</summary>
    public static double[] Tangents(IReadOnlyList<double> x, IReadOnlyList<double> y)
    {
        int n = x.Count;
        if (n < 2) return new double[n];
        double H(int i) => x[i + 1] - x[i];
        double D(int i) => (y[i + 1] - y[i]) / H(i);
        if (n == 2) return [D(0), D(0)];
        static double End(double h, double next, double slope, double other)
        {
            double d = ((2 * h + next) * slope - h * other) / (h + next);
            return Math.Sign(d) != Math.Sign(slope) ? 0 : Math.Sign(slope) != Math.Sign(other) && Math.Abs(d) > 3 * Math.Abs(slope) ? 3 * slope : d;
        }
        var m = new double[n];
        m[0] = End(H(0), H(1), D(0), D(1));
        m[^1] = End(H(n - 2), H(n - 3), D(n - 2), D(n - 3));
        for (int i = 1; i < n - 1; i++)
        {
            double p = H(i - 1) + 2 * H(i), q = 2 * H(i - 1) + H(i);
            m[i] = D(i - 1) * D(i) <= 0 ? 0 : (p + q) / (p / D(i - 1) + q / D(i));
        }
        return m;
    }

    /// <summary>Value at a position. Flat before the first and after the last node.</summary>
    public static double At(IReadOnlyList<double> x, IReadOnlyList<double> y, double at)
    {
        if (at <= x[0]) return y[0];
        if (at >= x[^1]) return y[^1];
        var m = Tangents(x, y);
        int s = 0;
        while (s < x.Count - 2 && at >= x[s + 1]) s++;
        double h = x[s + 1] - x[s], t = (at - x[s]) / h, a = y[s], b = y[s + 1];
        return a + (b - a) * t * t * (3 - 2 * t) + h * t * (1 - t) * ((1 - t) * m[s] - t * m[s + 1]);
    }
}

/// <summary>Straight segments. This is how the thermal watchdog and the board firmware read a fan curve.</summary>
internal static class Straight
{
    public static double At(IReadOnlyList<double> x, IReadOnlyList<double> y, double at)
    {
        if (at <= x[0]) return y[0];
        for (int i = 1; i < x.Count; i++)
            if (at <= x[i]) return y[i - 1] + (y[i] - y[i - 1]) * (at - x[i - 1]) / Math.Max(1e-9, x[i] - x[i - 1]);
        return y[^1];
    }
}

/// <summary>Device pixels. A line is crisp when both of its edges fall between two pixels, at any display scale.</summary>
internal static class PixelGrid
{
    /// <summary>Thickness of a line in whole pixels, at least one.</summary>
    public static double Line(double thickness, double scale) => Math.Max(1, Math.Round(thickness * scale)) / scale;

    /// <summary>Nearest center for a line of this thickness. At 100 % a one-pixel line lands on a half: 12.5, not 12.</summary>
    public static double Center(double at, double thickness, double scale)
    {
        double pixels = Math.Max(1, Math.Round(thickness * scale));
        return (Math.Floor(at * scale - pixels / 2 + .5) + pixels / 2) / scale;
    }

    /// <summary>Distance between the marks of a scale, in whole pixels. Every gap is the same, so the scale ends where its marks end.</summary>
    public static double Pitch(double width, int marks, double scale, double most = double.PositiveInfinity) =>
        Math.Max(1, Math.Floor(Math.Min(width / (marks - 1), most) * scale + 1e-6)) / scale;
}

/// <summary>Drawing area of a plot. Turns values into positions and back.</summary>
internal readonly record struct PlotArea(double Left, double Top, double Right, double Bottom, double MinX, double MaxX, double MinY, double MaxY)
{
    public double X(double value, double width) => Left + (value - MinX) / (MaxX - MinX) * Math.Max(1, width - Left - Right);
    public double Y(double value, double height) => Top + (MaxY - value) / (MaxY - MinY) * Math.Max(1, height - Top - Bottom);
    public double AtX(double x, double width) => MinX + (x - Left) / Math.Max(1, width - Left - Right) * (MaxX - MinX);
    public double AtY(double y, double height) => MaxY - (y - Top) / Math.Max(1, height - Top - Bottom) * (MaxY - MinY);
}
