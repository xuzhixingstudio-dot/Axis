using Microsoft.UI.Xaml.Shapes;

namespace UniHub.UI;

// Capability-driven vector instruments. Every drawing is a fixed canvas wrapped in a Viewbox.
internal static partial class Kit
{
    public static (string Name, uint Rgb)[] LightPalette =>
        ThemePalette.Lights;

    public static uint Scale(uint rgb, double f)
    {
        f = Math.Clamp(f, 0, 1);
        uint C(int shift) => (uint)Math.Round(((rgb >> shift) & 0xFF) * f);
        return (C(16) << 16) | (C(8) << 8) | C(0);
    }
    static Windows.UI.Color Cl(uint rgb, byte a = 255) => ColorOf(rgb, a);
    static void Put(Canvas c, Element e, double x, double y) { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); c.Children.Add(e); }
    public static Border Slab(double w, double h, string fill, double r = 0, string? stroke = null) => new()
    {
        Width = w, Height = h, Background = B(fill), CornerRadius = new(r),
        BorderBrush = stroke == null ? null : Rim(stroke), BorderThickness = new(stroke == null ? 0 : 1)
    };
    public static Ellipse Disc(double size, Brush fill) => new() { Width = size, Height = size, Fill = fill };
    public static Viewbox Fit(Canvas canvas, double maxHeight)
        => new() { Child = canvas, Stretch = Stretch.Uniform, MaxHeight = maxHeight, HorizontalAlignment = HorizontalAlignment.Center };
    static RadialGradientBrush Halo(uint rgb, byte alpha) => new()
    {
        GradientStops = { new() { Color = Cl(rgb, alpha), Offset = 0 }, new() { Color = Cl(rgb, 0), Offset = 1 } }
    };

    // Wide ambient light band seen through a dark instrument window.
    public static Element LightStrip(uint? rgb, int brightness = 100, double height = 44, int segments = 0)
    {
        var grid = new Grid { Height = height };
        var window = new Border { CornerRadius = new(height / 2), Background = B(P.Glass), BorderBrush = Rim(P.GlassEdge), BorderThickness = new(1) };
        grid.Children.Add(window);
        bool lit = rgb is uint && brightness > 0;
        if (lit)
        {
            byte peak = (byte)Math.Round(70 + 150 * brightness / 100d);
            grid.Children.Add(new Border
            {
                CornerRadius = new(height / 2), Margin = new(1),
                Background = new LinearGradientBrush
                {
                    StartPoint = new(0, .5), EndPoint = new(1, .5),
                    GradientStops =
                    {
                        new() { Color = Cl(rgb!.Value, (byte)(peak / 5)), Offset = 0 },
                        new() { Color = Cl(rgb.Value, peak), Offset = .5 },
                        new() { Color = Cl(rgb.Value, (byte)(peak / 5)), Offset = 1 }
                    }
                }
            });
            grid.Children.Add(new Border
            {
                CornerRadius = new(height / 2), Margin = new(1),
                Background = new LinearGradientBrush
                {
                    StartPoint = new(.5, 0), EndPoint = new(.5, 1),
                    GradientStops = { new() { Color = ColorOf(ThemePalette.Gloss), Offset = 0 }, new() { Color = ColorOf(ThemePalette.GlossEnd), Offset = .55 } }
                }
            });
        }
        var dots = new Canvas();
        dots.SizeChanged += (_, _) =>
        {
            dots.Children.Clear();
            double w = dots.ActualWidth;
            int n = segments > 0 ? segments : Math.Max(8, (int)(w / 18));
            for (int i = 0; i < n; i++)
            {
                var d = Dot(lit ? P.LampCore : P.GlassOff, 4);
                if (lit) d.Opacity = .35 + .65 * Math.Sin(Math.PI * (i + .5) / n);
                Put(dots, d, height / 2 + (w - height) * i / Math.Max(1, n - 1) - 2, height / 2 - 2);
            }
        };
        grid.Children.Add(dots);
        return grid;
    }

    // 75% board silhouette with a top light bar that carries the body color.
    public static Element KeyboardArt(uint? rgb, int brightness, double maxHeight = 150)
    {
        var c = new Canvas { Width = 420, Height = 160 };
        bool lit = rgb is uint && brightness > 0;
        if (lit)
        {
            var glow = Disc(1, Halo(rgb!.Value, (byte)(36 + 64 * brightness / 100)));
            glow.Width = 400; glow.Height = 64;
            Put(c, glow, 10, -6);
        }
        Put(c, Slab(400, 138, P.Shell, 16, P.ShellEdge), 10, 16);
        Put(c, Slab(372, 6, lit ? $"{Scale(rgb!.Value, .35 + .65 * brightness / 100d):X6}" : P.GlassOff, 3), 24, 24);
        int[] counts = [15, 15, 15, 14, 14, 9];
        double y = 40;
        for (int row = 0; row < counts.Length; row++)
        {
            double unit = 360d / counts[row];
            for (int k = 0; k < counts[row]; k++)
            {
                double width = unit - 4;
                if (row == 5 && k == 3) width = unit * 4 - 4;
                if (row == 5 && k > 3 && k < 7) continue;
                var key = Slab(width, 14, P.ShellPart, 3, P.ShellPartEdge);
                if (lit) key.BorderBrush = B(rgb!.Value, (byte)(40 + 80 * brightness / 100));
                Put(c, key, 30 + k * unit, y);
            }
            y += 18;
        }
        return Fit(c, maxHeight);
    }

    public static Element LampMatrix(int count, uint? rgb, double maxHeight = 170)
    {
        int cols = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(count)));
        int rows = (int)Math.Ceiling(count / (double)cols);
        const double pitch = 18;
        var c = new Canvas { Width = cols * pitch + 28, Height = rows * pitch + 28 };
        Put(c, Slab(c.Width, c.Height, P.Dark ? P.Glass : P.HeroInset, 16, P.Dark ? P.GlassEdge : P.HeroInsetEdge), 0, 0);
        for (int i = 0; i < count; i++)
        {
            double x = 14 + (i % cols) * pitch, y = 14 + (i / cols) * pitch;
            if (rgb is uint color)
            {
                var halo = Disc(pitch, Halo(color, 120));
                Put(c, halo, x, y);
                var lamp = Disc(7, B(color));
                if (!P.Dark) lamp.Stroke = B(P.SwatchEdge);
                Put(c, lamp, x + pitch / 2 - 3.5, y + pitch / 2 - 3.5);
            }
            else Put(c, Disc(6, B(P.Dark ? P.GlassOff : P.HeroTrack)), x + pitch / 2 - 3, y + pitch / 2 - 3);
        }
        return Fit(c, maxHeight);
    }

    public static Element DimmArt(int count, uint? rgb, bool online, double maxHeight = 170)
    {
        var c = new Canvas { Width = count * 46 + 20, Height = 176 };
        for (int i = 0; i < count; i++)
        {
            double x = 14 + i * 46;
            if (online && rgb is uint color)
            {
                var glow = Disc(1, Halo(color, 150)); glow.Width = 44; glow.Height = 40;
                Put(c, glow, x - 6, -4);
                Put(c, Slab(32, 18, $"{color:X6}", 5), x, 10);
            }
            else Put(c, Slab(32, 18, online ? P.GlassOff : P.GlassEdge, 5), x, 10);
            Put(c, Slab(32, 120, P.DimmStick, 4, P.ShellEdge), x, 30);
            for (int k = 0; k < 4; k++) Put(c, Slab(18, 16, P.DimmChip, 2), x + 7, 44 + k * 24);
            Put(c, Slab(32, 18, P.DimmBoard, 2), x, 152);
            for (int k = 0; k < 6; k++) Put(c, Slab(2, 8, ThemePalette.Contact, 1), x + 4 + k * 5, 162);
        }
        return Fit(c, maxHeight);
    }

    public static string LedColor(IndicatorMode? mode) => mode switch
    {
        IndicatorMode.Battery => Mint,
        IndicatorMode.Connection => ThemePalette.Ice,
        IndicatorMode.Polling => ThemePalette.Honey,
        IndicatorMode.Stage => ThemePalette.Violet,
        _ => P.Standby
    };
    public static string LedName(IndicatorMode? mode) => mode switch
    {
        IndicatorMode.Off => Loc.InstrumentsOff.Text, IndicatorMode.Battery => Loc.DesktopBattery.Text, IndicatorMode.Connection => Loc.SignalQuality.Text,
        IndicatorMode.Polling => Loc.PollingRate.Text, IndicatorMode.Stage => Loc.DPIStages.Text, _ => Loc.Pending.Text
    };

    // Receiver with three physical LEDs, each glowing in the color of its assigned meaning.
    public static Element ReceiverLeds(IReadOnlyList<IndicatorMode?> modes, bool island = false)
    {
        var body = new Grid { ColumnSpacing = 0, Height = 46 };
        var shell = new Border
        {
            CornerRadius = new(23), Background = B(island ? P.IslandInset : P.Glass),
            BorderBrush = Rim(island ? P.IslandInsetEdge : P.GlassEdge), BorderThickness = new(1)
        };
        body.Children.Add(shell);
        var dots = Even(0, modes.Select(m =>
        {
            var g = new Grid { Width = 34, Height = 34, HorizontalAlignment = HorizontalAlignment.Center };
            bool on = m is not (null or IndicatorMode.Off);
            bool gallery = island && !P.Dark;
            if (on && !gallery) g.Children.Add(Disc(34, Halo(Convert.ToUInt32(LedColor(m), 16), 170)));
            var lamp = Disc(12, B(on ? LedColor(m) : island ? P.IslandTrack : P.GlassOff));
            if (gallery) lamp.Stroke = B(P.SwatchEdge);
            g.Children.Add(lamp);
            return (Element)g;
        }).ToArray());
        body.Children.Add(dots);
        var names = Even(0, modes.Select(m =>
        {
            var t = T(LedName(m), FCaption, island ? P.IslandSecondary : Slate);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            return (Element)t;
        }).ToArray());
        return V(8, body, names);
    }

    // Physical lighting zones as a row of light blocks with engraved names.
    public static Element ZoneStrip(IReadOnlyList<(string Zone, uint Rgb, bool Lit)> zones)
    {
        if (zones.Count == 0) return LightStrip(null);
        return Even(6, zones.Select(z =>
        {
            var block = new Grid { Height = 40 };
            block.Children.Add(new Border { CornerRadius = new(10), Background = B(P.Glass), BorderBrush = Rim(P.GlassEdge), BorderThickness = new(1) });
            if (z.Lit)
            {
                block.Children.Add(new Border { CornerRadius = new(9), Margin = new(1), Background = new LinearGradientBrush
                {
                    StartPoint = new(.5, 0), EndPoint = new(.5, 1),
                    GradientStops = { new() { Color = Cl(z.Rgb, 230), Offset = 0 }, new() { Color = Cl(z.Rgb, 60), Offset = 1 } }
                } });
            }
            var name = T(z.Zone, FCaption, Slate);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            return (Element)V(6, block, name);
        }).ToArray());
    }

    // Round pump-block screen. The ring carries one live reading when available.
    public static Element CoolerScreenArt(string reading, bool online)
    {
        var c = new Canvas { Width = 240, Height = 240 };
        Put(c, Slab(220, 220, P.Shell, 56, P.ShellEdge), 10, 10);
        Put(c, Disc(184, B(ThemePalette.GlassPanel)), 28, 28);
        var track = Arc(120, 120, 74, -220, 40, online ? ThemePalette.GlassRail : ThemePalette.GlassSlot, 8);
        c.Children.Add(track);
        if (online) c.Children.Add(Arc(120, 120, 74, -220, -40, Mint, 8));
        var value = T(online ? reading : Loc.Offline.Text, online ? 34 : 18, ThemePalette.GlassText, true, online);
        value.Width = 184; value.TextAlignment = TextAlignment.Center;
        Put(c, value, 28, online ? 96 : 108);
        var unit = T(online ? "CPU" : "", FCaption, ThemePalette.GlassMuted, true);
        unit.Width = 184; unit.TextAlignment = TextAlignment.Center;
        Put(c, unit, 28, 146);
        return Fit(c, 230);
    }

    public static PathShape Arc(double cx, double cy, double r, double fromDeg, double toDeg, string color, double thickness)
    {
        Point At(double deg) => new(cx + r * Math.Cos(deg * Math.PI / 180), cy + r * Math.Sin(deg * Math.PI / 180));
        var figure = new PathFigure { StartPoint = At(fromDeg) };
        figure.Segments.Add(new ArcSegment
        {
            Point = At(toDeg), Size = new(r, r), SweepDirection = SweepDirection.Clockwise, IsLargeArc = toDeg - fromDeg > 180
        });
        return new PathShape
        {
            Data = new PathGeometry { Figures = { figure } }, Stroke = B(color), StrokeThickness = thickness,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
        };
    }

    // Wide 8:3 dashboard strip with a quiet three-gauge layout.
    public static Element StripScreenArt(bool online)
    {
        var c = new Canvas { Width = 420, Height = 180 };
        Put(c, Slab(400, 160, P.Shell, 14, P.ShellEdge), 10, 10);
        Put(c, Slab(372, 132, ThemePalette.GlassPanel, 6), 24, 24);
        if (online)
        {
            for (int i = 0; i < 3; i++)
            {
                double x = 44 + i * 116;
                Put(c, Slab(96, 4, ThemePalette.GlassRail, 2), x, 120);
                Put(c, Slab(96 * (.4 + .2 * i), 4, i == 1 ? ThemePalette.Ice : Mint, 2), x, 120);
                Put(c, Slab(56, 22, ThemePalette.GlassSlot, 4), x, 66);
                Put(c, Slab(34, 6, ThemePalette.GlassRail, 3), x, 48);
            }
        }
        else
        {
            var off = T(Loc.Offline.Text, 18, ThemePalette.GlassMuted, true);
            off.Width = 372; off.TextAlignment = TextAlignment.Center;
            Put(c, off, 24, 76);
        }
        return Fit(c, 170);
    }

    public static Element KeyGridArt(int rows, int cols, bool online)
    {
        const double key = 52, gap = 12;
        var c = new Canvas { Width = cols * (key + gap) + 36, Height = rows * (key + gap) + 36 };
        Put(c, Slab(c.Width, c.Height, P.Shell, 22, P.ShellEdge), 0, 0);
        string[] glyphs = ["\uE768", "\uE769", "\uE767", "\uE74F", "\uE7F4", "\uE720", "\uE714", "\uE8B8", "\uE7FC", "\uE713"];
        for (int r = 0; r < rows; r++)
            for (int k = 0; k < cols; k++)
            {
                var cell = Slab(key, key, ThemePalette.GlassKey, 12, online ? ThemePalette.GlassKeyEdge : ThemePalette.GlassSlotEdge);
                var glyph = Icon(glyphs[(r * cols + k) % glyphs.Length], 18, online ? ThemePalette.GlassSecondary : ThemePalette.GlassFaint);
                glyph.HorizontalAlignment = HorizontalAlignment.Center; glyph.VerticalAlignment = VerticalAlignment.Center;
                cell.Child = glyph;
                Put(c, cell, 24 + k * (key + gap), 24 + r * (key + gap));
            }
        return Fit(c, 220);
    }
}

// Reference monitor preview. Picture brightness, white point and gains follow the live sliders.
internal sealed class MonitorArt
{
    readonly Border screen = new() { CornerRadius = new(3) };
    readonly Microsoft.UI.Xaml.Shapes.Ellipse sun = new() { Width = 150, Height = 150 };
    readonly Border veil = new() { CornerRadius = new(3) };
    public int Brightness = 100, Contrast = 75, Red = 100, Green = 100, Blue = 100, Temperature = 5;
    public bool Lit = true;
    public Element View { get; }

    readonly Grid picture = new();

    // With a product photograph that declares its glass, the live picture is laid into the real panel;
    // otherwise (or if the photograph fails to decode) the vector reference monitor carries it.
    public MonitorArt(string spec, DeviceAsset? asset = null)
    {
        BuildPicture(spec);
        View = asset?.Screen is Rect glass ? Photo(asset, glass) : Vector();
        Paint();
    }

    Element Photo(DeviceAsset asset, Rect glass)
    {
        const double w = 520;
        double h = Math.Round(w * asset.Height / asset.Width);
        var root = new Grid { Width = w, Height = h };
        picture.Width = 490;
        picture.Height = 280;
        var pane = new Viewbox
        {
            Stretch = Stretch.Fill, Child = picture, Width = glass.Width * w, Height = glass.Height * h,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new(glass.X * w, glass.Y * h, 0, 0)
        };
        var photo = Product(asset, w, h, () =>
        {
            root.Children.Remove(pane);
            pane.Child = null;
            picture.Width = picture.Height = double.NaN;
            return Vector();
        }, lift: .02);
        root.Children.Add(photo);
        root.Children.Add(pane);
        return new Viewbox { Child = root, Stretch = Stretch.Uniform, MaxHeight = 330 };
    }

    Element Vector()
    {
        var c = new Canvas { Width = 520, Height = 360 };
        void Put(Element e, double x, double y) { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); c.Children.Add(e); }
        var bezel = new Border
        {
            Width = 500, Height = 290, CornerRadius = new(10), Background = B(ThemePalette.GlassPanel),
            BorderBrush = Rim(P.GlassEdge), BorderThickness = new(1), Padding = new(5), Child = picture
        };
        Put(bezel, 10, 0);
        Put(new Border
        {
            Width = 56, Height = 50, Background = new LinearGradientBrush
            {
                StartPoint = new(0, .5), EndPoint = new(1, .5),
                GradientStops = { new() { Color = ColorOf(P.StandEdge), Offset = 0 }, new() { Color = ColorOf(P.StandCore), Offset = .5 }, new() { Color = ColorOf(P.StandEdge), Offset = 1 } }
            }
        }, 232, 290);
        Put(new Border { Width = 200, Height = 10, CornerRadius = new(5), Background = B(P.StandEdge) }, 160, 338);
        return new Viewbox { Child = c, Stretch = Stretch.Uniform, MaxHeight = 330 };
    }

    void BuildPicture(string spec)
    {
        screen.Child = null;
        picture.Children.Add(screen);
        var stage = new Canvas();
        Canvas.SetLeft(sun, 250); Canvas.SetTop(sun, 70); stage.Children.Add(sun);
        var far = new Microsoft.UI.Xaml.Shapes.Polygon
        {
            Points = new PointCollection { new(0, 230), new(110, 170), new(200, 205), new(320, 150), new(490, 215), new(490, 280), new(0, 280) },
            Fill = B(ThemePalette.PictureFar)
        };
        var near = new Microsoft.UI.Xaml.Shapes.Polygon
        {
            Points = new PointCollection { new(0, 255), new(150, 215), new(280, 250), new(400, 225), new(490, 245), new(490, 280), new(0, 280) },
            Fill = B(ThemePalette.PictureNear)
        };
        stage.Children.Add(far); stage.Children.Add(near);
        picture.Children.Add(stage);
        picture.Children.Add(veil);
        var tag = new Border
        {
            Background = B(ThemePalette.PictureTag), CornerRadius = new(8), Padding = new(9, 3, 9, 3),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new(12),
            Child = T(spec, FCaption, ThemePalette.PictureTagText, true)
        };
        picture.Children.Add(tag);
        picture.Clip = new RectangleGeometry { Rect = new Rect(0, 0, 490, 280) };
    }

    public void Paint()
    {
        double r = Red / 100d, g = Green / 100d, b = Blue / 100d;
        (double tr, double tg, double tb) = Temperature switch { 8 or 10 => (.86, .93, 1.0), 3 or 4 => (1.0, .9, .78), _ => (1.0, .97, .94) };
        double level = Lit ? .28 + .72 * Brightness / 100d : 0;
        double spread = .6 + .4 * Contrast / 100d;
        uint Mix(double cr, double cg, double cb, double k)
        {
            uint Ch(double v) => (uint)Math.Clamp(Math.Round(255 * v * level * k), 0, 255);
            return (Ch(cr * r * tr) << 16) | (Ch(cg * g * tg) << 8) | Ch(cb * b * tb);
        }
        screen.Background = new LinearGradientBrush
        {
            StartPoint = new(.5, 0), EndPoint = new(.5, 1),
            GradientStops =
            {
                new() { Color = ColorOf(Mix(.30, .45, .78, spread)), Offset = 0 },
                new() { Color = ColorOf(Mix(.86, .62, .52, 1)), Offset = .62 },
                new() { Color = ColorOf(Mix(.98, .78, .55, 1)), Offset = .78 },
                new() { Color = ColorOf(Mix(.05, .05, .07, 1)), Offset = 1 }
            }
        };
        sun.Fill = new RadialGradientBrush
        {
            GradientStops =
            {
                new() { Color = ColorOf(Mix(1, .95, .85, 1), (byte)(Lit ? 255 : 0)), Offset = 0 },
                new() { Color = ColorOf(Mix(1, .8, .55, 1), (byte)(Lit ? 140 : 0)), Offset = .25 },
                new() { Color = ColorOf(Mix(1, .7, .5, 1), 0), Offset = 1 }
            }
        };
        veil.Background = B(Lit ? Clear : ThemePalette.PictureOff);
    }
}
