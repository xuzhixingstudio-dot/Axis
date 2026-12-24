using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace UniHub.UI;

/// <summary>
/// One plot for the fan curve, the sensitivity curve and the equalizer: grid, filled curve, nodes that can be dragged or moved with the
/// arrow keys, and a coordinate line that reads the curve under the pointer. Lines are drawn with Win2D on whole pixels, labels are text.
/// </summary>
internal sealed class CurvePlate : UserControl
{
    readonly PlotArea area;
    readonly double height;
    readonly CanvasControl? sheet;
    readonly Canvas labels = new() { IsHitTestVisible = false }, plain = new() { IsHitTestVisible = false };
    readonly Border tip;
    readonly TextBlock tipText;
    readonly Grid view;
    int drag = -1, hover = -1, picked;
    double? probe;
    bool typed;

    /// <summary>Node positions in the units of the axes, from left to right.</summary>
    public required Func<IReadOnlyList<Point>> Nodes { get; init; }
    public (double At, string Text)[] Columns { get; init; } = [];
    public (double At, string Text)[] Rows { get; init; } = [];
    /// <summary>Spline through the nodes, or straight lines with eased corners. It has to match what the hardware does between two nodes.</summary>
    public bool Spline { get; init; } = true;
    public Func<string> Stroke { get; init; } = () => Mint;
    /// <summary>False while the curve is only a draft or a sketch: dashed line, faint fill.</summary>
    public Func<bool> InForce { get; init; } = () => true;
    /// <summary>Value the fill stands on.</summary>
    public double Ground { get; init; } = double.NegativeInfinity;
    public double? Datum { get; init; }
    public (double Below, string Text)? Zone { get; init; }
    /// <summary>One lane per node with a bar from the ground, for the equalizer.</summary>
    public bool Lanes { get; init; }
    public bool Handles { get; init; } = true;
    /// <summary>Text of the coordinate tag for a position on the curve. The index is that of a node, or -1.</summary>
    public required Func<int, Point, string> Read { get; init; }
    /// <summary>Moves one node to a wished position. The owner limits it.</summary>
    public Action<int, Point>? Move { get; init; }
    public Action? Grab { get; init; }
    public Action? Commit { get; init; }
    public Action? Cancel { get; init; }
    /// <summary>Arrow key step in axis units. Empty when the owner has other keys for the same job.</summary>
    public Vector2 KeyStep { get; init; }
    /// <summary>Take over every key press at once, or only when the plot is left or Enter is pressed.</summary>
    public bool CommitEachKey { get; init; }
    public Func<string>? Spoken { get; init; }
    /// <summary>Parts of the owner that lie above the curve.</summary>
    public Canvas Above { get; } = new() { IsHitTestVisible = false };
    public event Action? Drawn;

    public CurvePlate(PlotArea area, double height)
    {
        (this.area, this.height) = (area, height);
        sheet = Precision.Surface(Paint);
        tipText = T("", FCaption, P.TipText, true, true);
        tip = new Border { Child = tipText, Background = B(P.Tip), CornerRadius = new(8), Padding = new(8, 2, 8, 3), Visibility = Visibility.Collapsed };
        view = new Grid { Height = height, Background = B(Clear) };
        view.Children.Add(sheet ?? (Element)plain);
        view.Children.Add(labels);
        view.Children.Add(Above);
        Above.Children.Add(tip);
        Canvas.SetZIndex(tip, 2);
        Content = view;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        UseSystemFocusVisuals = true;
        IsTabStop = false;
        view.SizeChanged += (_, _) => { Label(); Refresh(); };
        Loaded += (_, _) => IsTabStop = Move != null && KeyStep != default;
        Hook();
    }

    public double X(double value) => area.X(value, view.ActualWidth);
    public double Y(double value) => area.Y(value, height);
    public bool Held => drag >= 0;
    public bool Ready => view.ActualWidth >= 160;
    /// <summary>Curve value at a position, the way the hardware reads it.</summary>
    public double At(double x)
    {
        var (xs, ys) = Split(Nodes());
        return Spline ? MonotoneCubic.At(xs, ys, x) : Straight.At(xs, ys, x);
    }
    static (double[] X, double[] Y) Split(IReadOnlyList<Point> nodes) => ([.. nodes.Select(n => n.X)], [.. nodes.Select(n => n.Y)]);
    double Floor => Math.Max(area.MinY, Ground);

    // Hover and focus only repaint. Labels and speech follow the nodes.
    void Repaint()
    {
        if (!Ready) return;
        if (sheet == null) Sketch(); else if (sheet.IsLoaded) sheet.Invalidate();
        ShowTip();
    }
    /// <summary>Call after the nodes changed.</summary>
    public void Refresh()
    {
        Repaint();
        if (!Ready) return;
        if (Spoken != null) NameOf(this, Spoken());
        Drawn?.Invoke();
    }

    void Label()
    {
        labels.Children.Clear();
        if (!Ready) return;
        foreach (var (at, text) in Rows)
        {
            var label = M(text, P.Muted);
            (label.Width, label.TextAlignment) = (area.Left - 8, TextAlignment.Right);
            Kit.Drop(labels, label, 0, Y(at) - 9);
        }
        double lane = Lanes ? (view.ActualWidth - area.Left - area.Right) / Columns.Length : 60;
        foreach (var (at, text) in Columns)
        {
            var label = M(text, Lanes ? Slate : P.Muted);
            (label.Width, label.TextAlignment) = (lane, TextAlignment.Center);
            Kit.Drop(labels, label, X(at) - lane / 2, height - area.Bottom + 7);
        }
        if (Zone is { } zone) Kit.Drop(labels, T(zone.Text, FCaption, Red, true), area.Left + 10, Y(zone.Below) + 6);
    }

    // ---- Drawing ----

    Vector2 Place(Point value) => new((float)X(value.X), (float)Y(value.Y));

    void Paint(CanvasDrawingSession ds, double w, double h, double scale)
    {
        if (w < 160) return;
        ds.Antialiasing = CanvasAntialiasing.Antialiased;
        var values = Nodes();
        if (values.Count < 2) return;
        double left = area.Left, right = w - area.Right, top = area.Top, bottom = h - area.Bottom;
        var nodes = values.Select(Place).ToArray();
        var grid = ColorOf(P.PlotGrid);
        if (Zone is { } zone)
        {
            var field = new Rect(left, Y(zone.Below), right - left, bottom - Y(zone.Below));
            ds.FillRectangle(field, ColorOf(P.ZoneFill));
            using (ds.CreateLayer(1, field))
                for (double k = field.X - field.Height; k < field.Right; k += 10)
                    ds.DrawLine((float)k, (float)field.Bottom, (float)(k + field.Height), (float)field.Y, ColorOf(P.ZoneHatch), 1);
            using var edge = new CanvasStrokeStyle { CustomDashStyle = [4, 3] };
            float y = (float)PixelGrid.Center(field.Y, 1, scale);
            ds.DrawLine((float)left, y, (float)right, y, ColorOf(Red), (float)PixelGrid.Line(1, scale), edge);
        }
        foreach (var (at, _) in Rows) ds.Level(Y(at), left, right, grid, scale);
        if (!Lanes) foreach (var (at, _) in Columns) ds.Upright(X(at), top, bottom, grid, scale);
        using var dash = new CanvasStrokeStyle { CustomDashStyle = [3, 3] };
        if (Datum is double datum)
        {
            float y = (float)PixelGrid.Center(Y(datum), 1, scale);
            ds.DrawLine((float)left, y, (float)right, y, ColorOf(P.PlotProbe), (float)PixelGrid.Line(1, scale), dash);
        }
        if (Lanes)
        {
            double bar = Math.Round(Math.Min(34, (right - left) / nodes.Length * .5) * scale) / scale, ground = Y(Floor);
            for (int i = 0; i < nodes.Length; i++)
            {
                float x = (float)(Math.Round((nodes[i].X - bar / 2) * scale) / scale);
                ds.FillRoundedRectangle(x, (float)top, (float)bar, (float)(bottom - top), 6, 6, ColorOf(P.PlotLane));
                float up = (float)Math.Min(nodes[i].Y, ground), tall = (float)Math.Max(2, Math.Abs(nodes[i].Y - ground));
                ds.FillRoundedRectangle(x, up, (float)bar, tall, Math.Min(4, tall / 2), Math.Min(4, tall / 2), ColorOf(i == Hot ? P.PlotBarHot : P.PlotBar));
            }
        }

        bool live = InForce();
        var color = ColorOf(Stroke());
        // Fill, from the left end of the axis to the right one. The hardware holds the first and the last value beyond the nodes.
        float ends = (float)Y(Floor);
        using (var path = new CanvasPathBuilder(ds))
        {
            path.BeginFigure((float)left, ends);
            path.AddLine((float)left, nodes[0].Y);
            path.AddLine(nodes[0]);
            Trace(path, values, nodes);
            path.AddLine((float)right, nodes[^1].Y);
            path.AddLine((float)right, ends);
            path.EndFigure(CanvasFigureLoop.Closed);
            var (strong, none) = (ColorOf(live ? P.PlotArea : P.PlotAreaIdle), ColorOf(P.PlotAreaEnd));
            float middle = (float)Math.Clamp((ends - top) / (bottom - top), 0, 1);
            // Around a ground line the fill fades towards it from both sides.
            CanvasGradientStop[] stops = middle > .99 ? [new(0, strong), new(1, none)] : [new(0, strong), new(middle, none), new(1, strong)];
            using var brush = new CanvasLinearGradientBrush(ds, stops) { StartPoint = new(0, (float)top), EndPoint = new(0, (float)bottom) };
            using var shape = CanvasGeometry.CreatePath(path);
            ds.FillGeometry(shape, brush);
        }
        ds.DrawLine((float)left, nodes[0].Y, nodes[0].X, nodes[0].Y, color, 1.5f, dash);
        ds.DrawLine(nodes[^1].X, nodes[^1].Y, (float)right, nodes[^1].Y, color, 1.5f, dash);
        using (var path = new CanvasPathBuilder(ds))
        {
            path.BeginFigure(nodes[0]);
            Trace(path, values, nodes);
            path.EndFigure(CanvasFigureLoop.Open);
            using var shape = CanvasGeometry.CreatePath(path);
            using var round = new CanvasStrokeStyle { StartCap = CanvasCapStyle.Round, EndCap = CanvasCapStyle.Round, LineJoin = CanvasLineJoin.Round };
            if (!live) round.CustomDashStyle = [3, 2];
            ds.DrawGeometry(shape, color, 2.4f, round);
        }

        // Coordinate lines of the node in hand, or of the curve under the pointer.
        if (Spot() is { } here)
        {
            var spot = Place(here);
            var line = ColorOf(P.PlotProbe);
            float thin = (float)PixelGrid.Line(1, scale), px = (float)PixelGrid.Center(spot.X, 1, scale), py = (float)PixelGrid.Center(spot.Y, 1, scale);
            ds.DrawLine(px, (float)top, px, (float)bottom, line, thin, dash);
            ds.DrawLine((float)left, py, (float)right, py, line, thin, dash);
            if (Hot < 0) { ds.FillCircle(spot, 4.5f, ColorOf(Inset)); ds.FillCircle(spot, 3, color); }
        }
        if (!Handles) return;
        for (int i = 0; i < nodes.Length; i++)
        {
            float r = i == Hot ? 9 : 7;
            ds.FillCircle(nodes[i], r, ColorOf(CardFill));
            ds.DrawCircle(nodes[i], r, ColorOf(i == Hot ? P.Text : P.ShellEdge), (float)PixelGrid.Line(1, scale));
            ds.FillCircle(nodes[i], r - 3, ColorOf(Mint));
        }
    }

    // From the first node to the last. The path already stands on the first one.
    void Trace(CanvasPathBuilder path, IReadOnlyList<Point> values, Vector2[] nodes)
    {
        if (Spline)
        {
            var (xs, ys) = Split(values);
            var slope = MonotoneCubic.Tangents(xs, ys);
            for (int i = 1; i < nodes.Length; i++)
            {
                double third = (xs[i] - xs[i - 1]) / 3;
                path.AddCubicBezier(Place(new(xs[i - 1] + third, ys[i - 1] + slope[i - 1] * third)), Place(new(xs[i] - third, ys[i] - slope[i] * third)), nodes[i]);
            }
            return;
        }
        for (int i = 1; i < nodes.Length - 1; i++)
        {
            Vector2 back = nodes[i - 1] - nodes[i], on = nodes[i + 1] - nodes[i];
            path.AddLine(nodes[i] + back * Math.Min(16, back.Length() * .4f) / Math.Max(1, back.Length()));
            path.AddQuadraticBezier(nodes[i], nodes[i] + on * Math.Min(16, on.Length() * .4f) / Math.Max(1, on.Length()));
        }
        path.AddLine(nodes[^1]);
    }

    // Without Win2D: the same values as plain shapes, so the plot can still be read and edited.
    void Sketch()
    {
        plain.Children.Clear();
        var values = Nodes();
        if (values.Count < 2) return;
        foreach (var (at, _) in Rows) plain.Children.Add(Segment(area.Left, Y(at), view.ActualWidth - area.Right, Y(at), P.PlotGrid));
        plain.Children.Add(Kit.Stroke(Enumerable.Range(0, 121).Select(i => area.MinX + (area.MaxX - area.MinX) * i / 120).Select(x => new Point(X(x), Y(At(x)))), Stroke(), 2.4));
        if (!Handles) return;
        for (int i = 0; i < values.Count; i++)
        {
            double size = i == Hot ? 18 : 14;
            Kit.Drop(plain, new Microsoft.UI.Xaml.Shapes.Ellipse { Width = size, Height = size, Fill = B(Mint), Stroke = B(CardFill), StrokeThickness = 3 }, X(values[i].X) - size / 2, Y(values[i].Y) - size / 2);
        }
    }

    // ---- Reading and editing ----

    int Hot => drag >= 0 ? drag : hover >= 0 ? hover : FocusState == FocusState.Keyboard ? Math.Min(picked, Nodes().Count - 1) : -1;
    Point? Spot() => Hot is >= 0 and var i ? Nodes()[i] : probe is double x ? new Point(x, At(x)) : null;

    void ShowTip()
    {
        // The equalizer prints every value above its lane already.
        if (Spot() is not { } at || Lanes) { tip.Visibility = Visibility.Collapsed; return; }
        tipText.Text = Read(Hot, at);
        tip.Visibility = Visibility.Visible;
        tip.Measure(new Size(400, 60));
        double wide = tip.DesiredSize.Width, y = Y(at.Y);
        Canvas.SetLeft(tip, Math.Clamp(X(at.X) - wide / 2, area.Left, Math.Max(area.Left, view.ActualWidth - area.Right - wide)));
        Canvas.SetTop(tip, y - 42 < area.Top ? y + 18 : y - 42);
    }

    int Hit(Point p)
    {
        if (Move == null) return -1;
        var nodes = Nodes();
        if (Lanes) return p.X < area.Left ? -1 : Math.Clamp((int)((p.X - area.Left) / Math.Max(1, view.ActualWidth - area.Left - area.Right) * nodes.Count), 0, nodes.Count - 1);
        int best = -1;
        double near = 18 * 18;
        for (int i = 0; i < nodes.Count; i++)
        {
            double dx = X(nodes[i].X) - p.X, dy = Y(nodes[i].Y) - p.Y;
            if (dx * dx + dy * dy <= near) (best, near) = (i, dx * dx + dy * dy);
        }
        return best;
    }

    void Hook()
    {
        Draggable(view, p =>
        {
            int hit = Hit(p);
            if (hit < 0) return false;
            drag = picked = hit;
            // The arrow keys carry on where the pointer let go.
            if (IsTabStop) Focus(FocusState.Pointer);
            Grab?.Invoke();
            return true;
        }, p => { Move!(drag, new(area.AtX(p.X, view.ActualWidth), area.AtY(p.Y, height))); Refresh(); },
        () => { drag = -1; Commit?.Invoke(); Refresh(); },
        () => { drag = -1; Cancel?.Invoke(); Refresh(); });
        view.PointerMoved += (_, e) =>
        {
            if (drag >= 0) return;
            var p = e.GetCurrentPoint(view).Position;
            double x = area.AtX(p.X, view.ActualWidth);
            var (before, was) = (hover, probe);
            hover = Hit(p);
            probe = !Lanes && x >= area.MinX && x <= area.MaxX && p.Y >= area.Top && p.Y <= height - area.Bottom ? x : null;
            if (before != hover || was != probe) Repaint();
        };
        view.PointerExited += (_, _) => { if (drag < 0 && (hover >= 0 || probe != null)) { (hover, probe) = (-1, null); Repaint(); } };
        GotFocus += (_, _) => Repaint();
        LostFocus += (_, _) => { Settle(); Repaint(); };
    }

    void Settle()
    {
        if (!typed) return;
        typed = false;
        Commit?.Invoke();
    }

    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || Move == null || KeyStep == default || drag >= 0) return;
        var nodes = Nodes();
        picked = Math.Clamp(picked, 0, nodes.Count - 1);
        switch (e.Key)
        {
            case VirtualKey.PageUp: picked = Math.Max(0, picked - 1); break;
            case VirtualKey.PageDown: picked = Math.Min(nodes.Count - 1, picked + 1); break;
            case VirtualKey.Enter when typed: Settle(); break;
            case VirtualKey.Left or VirtualKey.Right or VirtualKey.Up or VirtualKey.Down:
                var (x, y) = e.Key switch { VirtualKey.Left => (-1, 0), VirtualKey.Right => (1, 0), VirtualKey.Up => (0, 1), _ => (0, -1) };
                if (!typed) Grab?.Invoke();
                typed = true;
                Move(picked, new(nodes[picked].X + x * KeyStep.X, nodes[picked].Y + y * KeyStep.Y));
                if (CommitEachKey) Settle();
                break;
            default: return;
        }
        e.Handled = true;
        Refresh();
    }
}
