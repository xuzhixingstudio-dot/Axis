using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI.Xaml;

namespace UniHub.UI;

/// <summary>
/// Drawing surface for the three precision instruments: DPI ruler, curves and equalizer. Everything else stays XAML. If Win2D cannot
/// start, for example because its native library is missing, callers get null and draw a plain version with shapes.
/// </summary>
internal static class Precision
{
    static bool missing;

    /// <param name="paint">Session, width, height and pixels per unit. Called again whenever the control is invalidated or the device is replaced.</param>
    public static CanvasControl? Surface(Action<CanvasDrawingSession, double, double, double> paint)
    {
        if (missing) return null;
        try { return Create(paint); }
        catch (Exception e)
        {
            missing = true;
            Trace.TraceError("Win2D: " + e.Message);
            return null;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static CanvasControl Create(Action<CanvasDrawingSession, double, double, double> paint)
    {
        var sheet = new CanvasControl { IsHitTestVisible = false, ClearColor = ColorOf(Clear) };
        sheet.Draw += (s, e) => paint(e.DrawingSession, s.ActualWidth, s.ActualHeight, s.Dpi / 96d);
        // Managed handlers and the native control hold each other. Unhooking it is the documented way to let both go.
        sheet.Unloaded += (_, _) => { if (!sheet.IsLoaded) sheet.RemoveFromVisualTree(); };
        return sheet;
    }

    /// <summary>A filled bar whose long edges sit on pixel boundaries.</summary>
    public static void Upright(this CanvasDrawingSession ds, double x, double top, double bottom, Windows.UI.Color color, double scale, double thickness = 1)
    {
        double line = PixelGrid.Line(thickness, scale);
        ds.FillRectangle((float)(PixelGrid.Center(x, thickness, scale) - line / 2), (float)top, (float)line, (float)(bottom - top), color);
    }
    public static void Level(this CanvasDrawingSession ds, double y, double left, double right, Windows.UI.Color color, double scale, double thickness = 1)
    {
        double line = PixelGrid.Line(thickness, scale);
        ds.FillRectangle((float)left, (float)(PixelGrid.Center(y, thickness, scale) - line / 2), (float)(right - left), (float)line, color);
    }
}

/// <summary>
/// The 81 marks of the DPI ruler. Marks passed by the knob are lit, and the ones next to it stand up. That crest follows the knob with
/// a little drag, like a finger over a detent wheel. The value itself is never delayed.
/// </summary>
internal sealed class RulerMarks
{
    public const int Count = 81;
    const double Lag = 48, Reach = 15, Lift = 6, Head = 4;

    readonly CanvasControl? sheet;
    readonly double width;
    readonly bool island;
    double shown, target;
    long last;
    public Element View { get; }

    public RulerMarks(double width, bool island, double at)
    {
        (this.width, this.island, shown, target) = (width, island, at, at);
        sheet = Precision.Surface(Paint);
        View = sheet ?? Plain();
        View.Width = width + 16;
        View.Height = 36;
        View.Unloaded += (_, _) => CompositionTarget.Rendering -= Step;
    }

    static double Length(int i) => i % 10 == 0 ? 22 : i % 5 == 0 ? 15 : 9;
    string Color(int i, double at)
    {
        if (i * width / 80 <= at * width + .5) return island ? P.IslandFill : P.Fill;
        if (!island) return i % 10 == 0 ? Slate : P.Muted;
        if (!P.Dark) return i % 10 == 0 ? P.IslandTick : P.IslandTrack;
        return i % 10 == 0 ? P.IslandSecondary : P.IslandTick;
    }

    void Paint(CanvasDrawingSession ds, double w, double h, double scale)
    {
        for (int i = 0; i < Count; i++)
        {
            double x = i * width / 80, away = (x - shown * width) / Reach;
            double length = Length(i) + Lift * Math.Exp(-away * away / 2);
            ds.Upright(8.5 + x, Head, Head + Math.Round(length * scale) / scale, ColorOf(Color(i, shown)), scale);
        }
    }

    Element Plain()
    {
        var canvas = new Canvas();
        for (int i = 0; i < Count; i++) Drop(canvas, Slab(1, Length(i), Color(i, 0)), 8 + i * width / 80, Head);
        return canvas;
    }

    public void Follow(double fraction)
    {
        target = fraction;
        if (sheet == null || Math.Abs(target - shown) < 1e-6) return;
        CompositionTarget.Rendering -= Step;
        // Not on screen yet, or no longer: the next first paint shows the final state.
        if (!sheet.IsLoaded) { shown = target; return; }
        if (Motion.Quiet) { shown = target; sheet.Invalidate(); return; }
        last = Stopwatch.GetTimestamp();
        CompositionTarget.Rendering += Step;
    }

    void Step(object? sender, object args)
    {
        if (!sheet!.IsLoaded) { CompositionTarget.Rendering -= Step; return; }
        double ms = Stopwatch.GetElapsedTime(last).TotalMilliseconds;
        last = Stopwatch.GetTimestamp();
        shown += (target - shown) * (1 - Math.Exp(-ms / Lag));
        if (Math.Abs(target - shown) * width < .3) { shown = target; CompositionTarget.Rendering -= Step; }
        sheet.Invalidate();
    }
}
