using Microsoft.UI.Xaml.Shapes;

namespace UniHub.UI;

/// <summary>Temperature history. The shapes are created once and take new points with every sample.</summary>
internal sealed class Trend
{
    readonly Canvas canvas = new() { Background = B(Clear) };
    readonly Polyline line = new() { Stroke = B(P.Graph), StrokeThickness = 1.8, StrokeLineJoin = PenLineJoin.Round };
    readonly Polygon area = new()
    {
        Fill = new LinearGradientBrush
        {
            StartPoint = new(.5, 0), EndPoint = new(.5, 1),
            GradientStops = { new() { Color = ColorOf(P.TrendArea), Offset = 0 }, new() { Color = ColorOf(P.TrendAreaEnd), Offset = 1 } }
        }
    };
    readonly Border now = Dot(Mint, 7);
    readonly TextBlock high = M("", P.Muted), low = M("", P.Muted);
    readonly Func<IReadOnlyList<double>> samples;
    readonly int capacity;
    (int Count, double Last) drawn;
    public Element View => canvas;

    public Trend(Func<IReadOnlyList<double>> samples, double height, int capacity)
    {
        (this.samples, this.capacity) = (samples, capacity);
        canvas.Height = height;
        foreach (var e in new Element[] { area, line, now, high, low }) canvas.Children.Add(e);
        canvas.SizeChanged += (_, _) => Draw();
    }

    public void Update()
    {
        var list = samples();
        var next = (list.Count, list.Count == 0 ? 0 : list[^1]);
        // A full window keeps its length, so an unchanged count still means a new sample arrived when it is full.
        if (next == drawn && list.Count < capacity) return;
        drawn = next;
        Draw();
    }

    void Draw()
    {
        var list = samples();
        double w = canvas.ActualWidth - 34, h = canvas.Height;
        bool ready = list.Count > 1 && w > 20;
        foreach (var e in new Element[] { area, line, now, high, low }) e.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        if (!ready) return;
        double min = list.Min(), max = list.Max(), mid = (min + max) / 2, span = Math.Max(6, max - min) * 1.15;
        double X(int i) => w - (list.Count - 1 - i) * w / (capacity - 1);
        double Y(double v) => h / 2 - (v - mid) / span * (h - 10);
        var points = new PointCollection();
        var filled = new PointCollection();
        for (int i = 0; i < list.Count; i++) { points.Add(new(X(i), Y(list[i]))); filled.Add(new(X(i), Y(list[i]))); }
        filled.Add(new(w, h));
        filled.Add(new(X(0), h));
        line.Points = points;
        area.Points = filled;
        Canvas.SetLeft(now, w - 3.5);
        Canvas.SetTop(now, Y(list[^1]) - 3.5);
        high.Text = $"{max:0}°";
        low.Text = $"{min:0}°";
        Canvas.SetLeft(high, w + 10);
        Canvas.SetTop(high, 0);
        Canvas.SetLeft(low, w + 10);
        Canvas.SetTop(low, h - 18);
    }
}
