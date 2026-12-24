namespace UniHub.UI;

internal static partial class Kit
{
    public static Element Plot(IEnumerable<double> points, double height = 54, bool nodes = false, bool zeroForbidden = false)
    {
        var color = P.Graph;
        var data = points.ToArray();
        var canvas = new Canvas { Height = height };
        canvas.SizeChanged += (_, _) =>
        {
            canvas.Children.Clear();
            var width = canvas.ActualWidth - 8;
            if (width <= 0 || data.Length < 2) return;
            if (zeroForbidden)
            {
                var band = new Border { Width = width, Height = 7, Background = B(P.Forbidden) };
                Canvas.SetLeft(band, 4); Canvas.SetTop(band, height - 7); canvas.Children.Add(band);
                canvas.Children.Add(new Microsoft.UI.Xaml.Shapes.Line
                {
                    X1 = 4, X2 = width + 4, Y1 = height - 4, Y2 = height - 4, Stroke = B(Red),
                    StrokeThickness = 1, StrokeDashArray = new() { 5, 4 }
                });
            }
            var figure = new PathFigure();
            for (int i = 0; i < data.Length; i++)
            {
                var x = 4 + width * i / (data.Length - 1);
                var y = 4 + (1 - data[i]) * (height - 8);
                if (i == 0) figure.StartPoint = new(x, y);
                else
                {
                    var mx = x - width / (2 * (data.Length - 1));
                    figure.Segments.Add(new BezierSegment
                    {
                        Point1 = new(mx, 4 + (1 - data[i - 1]) * (height - 8)),
                        Point2 = new(mx, y),
                        Point3 = new(x, y)
                    });
                }
                if (nodes || P.Dark && i == data.Length - 1)
                {
                    var dot = Dot(color, 6);
                    if (P.Dark)
                    {
                        dot.Background = B(CardFill);
                        dot.BorderThickness = new(1.5);
                        dot.BorderBrush = Rim(color);
                        Canvas.SetZIndex(dot, 1);
                    }
                    Canvas.SetLeft(dot, x - 3); Canvas.SetTop(dot, y - 3); canvas.Children.Add(dot);
                }
            }
            canvas.Children.Add(new PathShape { Data = new PathGeometry { Figures = { figure } }, Stroke = B(color), StrokeThickness = P.Dark ? 1.6 : 2 });
        };
        return canvas;
    }

    public static void EnableTrack(Element track, bool enabled)
    {
        // A slider dims itself when it is switched off. Other instruments only stop reacting.
        if (track is Rail rail) { rail.IsEnabled = enabled; return; }
        track.IsHitTestVisible = enabled;
        track.Opacity = ControlDisplay.Opacity(enabled);
    }

    public static Rail Track(double value, double min, double max, double step, Action<double> commit,
        bool island = false, bool ruler = false, Action<double>? preview = null, double? warning = null,
        string? fill = null, double? center = null) => new(value, min, max, step, ruler ? Rail.Look.Ruler : Rail.Look.Bar, island)
        { Commit = commit, Preview = preview, Warning = warning, FillColor = fill, Center = center };

    // Studio fader: the same slider standing up.
    public static Rail Fader(double value, double min, double max, Action<double> commit, Action<double>? preview = null,
        double? warning = null, bool enabled = true, double height = 176) => new(value, min, max, 1, Rail.Look.Column)
        { Commit = commit, Preview = preview, Warning = warning, IsEnabled = enabled, Height = height, HorizontalAlignment = HorizontalAlignment.Center };

    public static Element MouseArt()
    {
        var grid = new Grid { Width = 175, Height = 134 };
        void Draw(string data, string fill, string stroke, double thickness = 1.4)
        {
            var path = (PathShape)Microsoft.UI.Xaml.Markup.XamlReader.Load(
                $"<Path xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Data='{data}'/>");
            path.Fill = B(fill); path.Stroke = B(stroke); path.StrokeThickness = thickness;
            grid.Children.Add(path);
        }
        Draw("M85 5 C121 5 126 30 128 73 C131 111 117 128 85 128 C53 128 39 111 42 73 C44 30 49 5 85 5 Z", P.MouseShell, P.MouseEdge);
        Draw("M45 52 Q85 64 125 52 M85 6 L85 58", Clear, P.MouseSeam);
        Draw("M85 18 Q90 18 90 24 L90 36 Q90 42 85 42 Q80 42 80 36 L80 24 Q80 18 85 18", P.IslandFill, P.Island, 2);
        Draw("M38 50 L37 62 M37 66 L37 76", Clear, P.MouseSide, 2);
        grid.RenderTransform = new RotateTransform { Angle = 23, CenterX = 85, CenterY = 66 };
        return grid;
    }
}
