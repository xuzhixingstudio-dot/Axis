using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using UniHub.UI;

namespace UniHub.Core.Tests;

/// <summary>Curves, pixel alignment and the two window layouts. The numbers behind the Win2D instruments, without Win2D.</summary>
public sealed class PrecisionTests
{
    static readonly double[] Lanes = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9];
    static readonly double[] Rising = [-9, -7, -4, -1, 0, 2, 5, 7, 8, 12];

    [Fact]
    public void ARisingEqualizerCurveNeverFlattensAtANode()
    {
        // The old easing had slope zero at every node and looked like stairs.
        Assert.All(MonotoneCubic.Tangents(Lanes, Rising), m => Assert.True(m > .4, $"{m}"));
        for (int i = 0; i < Lanes.Length; i++) Assert.Equal(Rising[i], MonotoneCubic.At(Lanes, Rising, i), 9);
        for (int i = 1; i < Lanes.Length - 1; i++)
            Assert.True(MonotoneCubic.At(Lanes, Rising, i + .05) - MonotoneCubic.At(Lanes, Rising, i - .05) > .04);
    }

    [Fact]
    public void TheCurveKeepsTheShapeOfItsNodes()
    {
        var random = new Random(20261223);
        for (int run = 0; run < 300; run++)
        {
            int n = random.Next(2, 11);
            var x = new double[n];
            var y = new double[n];
            for (int i = 0; i < n; i++) (x[i], y[i]) = ((i == 0 ? 0 : x[i - 1]) + 1 + random.NextDouble() * 20, random.Next(-12, 13));
            var slope = MonotoneCubic.Tangents(x, y);
            for (int i = 1; i < n; i++)
            {
                double prior = y[i - 1], third = (x[i] - x[i - 1]) / 3;
                for (int k = 1; k <= 20; k++)
                {
                    double t = k / 20d, at = x[i - 1] + (x[i] - x[i - 1]) * t, value = MonotoneCubic.At(x, y, at);
                    // Between two nodes it stays between their values and runs one way only.
                    Assert.InRange(value, Math.Min(y[i - 1], y[i]) - 1e-9, Math.Max(y[i - 1], y[i]) + 1e-9);
                    Assert.True((value - prior) * Math.Sign(y[i] - y[i - 1]) >= -1e-9);
                    prior = value;
                    // The Bézier that is drawn is the curve that is read, not an approximation of it.
                    double a = y[i - 1], b = a + slope[i - 1] * third, d = y[i], c = d - slope[i] * third, u = 1 - t;
                    Assert.Equal(value, u * u * u * a + 3 * u * u * t * b + 3 * u * t * t * c + t * t * t * d, 9);
                }
            }
            Assert.Equal((y[0], y[^1]), (MonotoneCubic.At(x, y, x[0] - 5), MonotoneCubic.At(x, y, x[^1] + 5)));
        }
        Assert.Equal(5, MonotoneCubic.At([0, 10], [0, 10], 5), 9);
    }

    [Fact]
    public void TheFanPlotReadsWhatTheControllerWillDo()
    {
        ImmutableArray<FanPoint> points = [new(35, 40), new(55, 42), new(72, 80), new(85, 100)];
        double[] x = [.. points.Select(p => (double)p.Celsius)], y = [.. points.Select(p => (double)p.DutyPercent)];
        Assert.Equal(40, Straight.At(x, y, 30));
        Assert.Equal(100, Straight.At(x, y, 90));
        for (int c = 35; c <= 85; c++)
        {
            int i = Enumerable.Range(1, points.Length - 1).First(n => c <= points[n].Celsius);
            var (a, b) = (points[i - 1], points[i]);
            // The same straight interpolation as FanResponse and the watchdog.
            Assert.Equal(a.DutyPercent + (double)(c - a.Celsius) / (b.Celsius - a.Celsius) * (b.DutyPercent - a.DutyPercent), Straight.At(x, y, c), 9);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(1.75)]
    [InlineData(2)]
    public void HairlinesAndRulerMarksSitOnWholePixels(double scale)
    {
        static void Whole(double pixels) => Assert.Equal(Math.Round(pixels), pixels, 6);
        double line = PixelGrid.Line(1, scale);
        Whole(line * scale);
        for (double at = 0; at < 40; at += .37)
        {
            double center = PixelGrid.Center(at, 1, scale);
            Whole((center - line / 2) * scale);
            Assert.True(Math.Abs(center - at) * scale <= .5 + 1e-9);
        }
        foreach (double width in new[] { 420d, 611.3, 768, 1200 })
        {
            double pitch = PixelGrid.Pitch(width, 81, scale, LayoutPlan.RulerPitch);
            Whole(pitch * scale);
            Assert.InRange(80 * pitch, 1, Math.Min(width, 80 * LayoutPlan.RulerPitch) + 1e-6);
            // Equal gaps on the glass, not only on paper: 81 marks, 80 identical distances.
            var marks = Enumerable.Range(0, 81).Select(i => Math.Round(PixelGrid.Center(8.5 + i * pitch, 1, scale) * scale, 6)).ToArray();
            Assert.Single(marks.Zip(marks.Skip(1), (a, b) => Math.Round(b - a, 4)).Distinct());
        }
    }

    [Fact]
    public void PlotCoordinatesGoBothWays()
    {
        var area = new PlotArea(46, 38, 18, 28, 30, 90, 0, 100);
        Assert.Equal((46, 782), (area.X(30, 800), area.X(90, 800)));
        Assert.Equal((38, 302), (area.Y(100, 330), area.Y(0, 330)));
        foreach (double v in new[] { 31, 55.5, 88 }) { Assert.Equal(v, area.AtX(area.X(v, 943), 943), 9); Assert.Equal(v, area.AtY(area.Y(v, 330), 330), 9); }
    }

    [Theory]
    [InlineData(1440, false, 380)]
    [InlineData(1230, false, 380)]
    [InlineData(1707, false, 380)]
    [InlineData(2048, true, 440)]
    [InlineData(2560, true, 440)]
    [InlineData(3840, true, 440)]
    public void BothLayoutsFitTheirWindow(double width, bool wide, double inspector)
    {
        var plan = LayoutPlan.For(width);
        Assert.Equal((wide, inspector), (plan.Wide, plan.Inspector));
        Assert.True(plan.Body(width) + 2 * plan.Gutter <= width);
        Assert.InRange(plan.Body(width), 1, plan.Content);
        // The instrument always gets the larger share.
        Assert.True(plan.Stage(width) > plan.Inspector * 1.9, $"{plan.Stage(width)}");
        if (width >= 2560) Assert.True((width - plan.Body(width)) / 2 >= 200);
    }

    [Fact]
    public void SlidersStopAtAComfortableTravel()
    {
        Assert.Equal(480, LayoutPlan.Slider);
        Assert.True(80 * LayoutPlan.RulerPitch <= 800);
        static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
        string Source(string file) => File.ReadAllText(Path.Combine(Here(), "../../src/UniHub.UI", file));
        // One rule in one place: the slider knows its longest travel, and the column that holds it obeys.
        Assert.Contains("look == Look.Bar ? LayoutPlan.Slider", Source("Controls.cs"));
        Assert.Contains("MaxWidth = e is Rail { Longest: var most } ? most", Source("Kit.cs"));
        Assert.Contains("new(plan.Inspector)", Source("Focus.cs"));
    }

    [Fact]
    public void TheInterfaceDependsOnSharedAndTheDrawingLibraryOnly()
    {
        static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
        var project = XDocument.Load(Path.Combine(Here(), "../../src/UniHub.UI/UniHub.UI.csproj"));
        Assert.Equal(["../UniHub.Shared/UniHub.Shared.csproj"], project.Descendants("ProjectReference").Select(e => (string?)e.Attribute("Include")));
        Assert.Equal(["Microsoft.Graphics.Win2D", "Microsoft.Web.WebView2", "Microsoft.WindowsAppSDK.WinUI"], project.Descendants("PackageReference").Select(e => (string?)e.Attribute("Include")).Order());
        // Only named to keep its assets out.
        Assert.Equal("all", (string?)project.Descendants("PackageReference").Single(e => (string?)e.Attribute("Include") == "Microsoft.Web.WebView2").Attribute("ExcludeAssets"));
        // Win2D stays with the instruments that need it.
        var users = Directory.GetFiles(Path.Combine(Here(), "../../src/UniHub.UI"), "*.cs").Where(f => File.ReadAllText(f).Contains("using Microsoft.Graphics.Canvas")).Select(Path.GetFileName).Order();
        Assert.Equal(["CurvePlate.cs", "Precision.cs"], users);
    }
}
