using System.Text.RegularExpressions;
using Windows.UI;
namespace UniHub.UI;

// The enclosing ScrollViewer owns the wheel even when a selector has focus.
internal sealed class ScrollSafeComboBox : ComboBox
{
    public ScrollSafeComboBox()
    {
        Style = ControlStyles.Get("Picker");
        ItemContainerStyle = ControlStyles.Get("PickerItem");
        CornerRadius = new(10);
        RequestedTheme = WindowTheme.Requested;
        WindowTheme.Dress(this);
    }
    protected override void OnPointerWheelChanged(Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (IsDropDownOpen) base.OnPointerWheelChanged(e);
    }
}

internal static partial class Kit
{
    // Type constitution. Four steps only; nothing renders below 12 px.
    public const double FHero = 46, FTitle = 19, FBody = 14, FSmall = 13, FCaption = 12;
    // One face, three optical cuts: text for reading, display for large readings, mono for engineering values. The Chinese face
    // follows in every stack, so mixed lines share one baseline.
    static readonly FontFamily Sans = new("Segoe UI Variable Text, Microsoft YaHei UI"), Display = new("Segoe UI Variable Display, Microsoft YaHei UI"),
        Mono = new("Cascadia Mono, Consolas, Microsoft YaHei UI"), Symbols = new("Segoe Fluent Icons");

    public static ThemePalette P => WindowTheme.Current;
    public static string CardFill => P.Card;
    public static string Inset => P.Inset;
    public static string Ink => P.Text;
    public static string Gray => P.Muted;
    public static string Slate => P.Secondary;
    public static string Line => P.Edge;
    public static string Amber => P.Warning;
    public static string Red => P.Fault;
    public const string Mint = ThemePalette.Mint, Pine = ThemePalette.Pine, Clear = ThemePalette.Clear;
    public static Color ColorOf(string hex)
    {
        uint n = Convert.ToUInt32(hex, 16);
        return Color.FromArgb(hex.Length == 6 ? (byte)255 : (byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n);
    }
    public static Color ColorOf(uint rgb, byte alpha = 255) => Color.FromArgb(alpha, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    public static SolidColorBrush B(string color) => new(ColorOf(color));
    public static SolidColorBrush B(uint rgb, byte alpha = 255) => new(ColorOf(rgb, alpha));
    static bool Cjk(string s) => s.Any(c => c >= '\u2E80');

    public static TextBlock T(string value, double size = FBody, string? color = null, bool bold = false, bool mono = false)
    {
        bool display = ControlDisplay.IsDisplay(size);
        var text = new TextBlock
        {
            Text = Loc.Reported(value),
            FontSize = Math.Max(FCaption, size),
            Foreground = B(color ?? Ink),
            VerticalAlignment = VerticalAlignment.Center,
            FontFamily = display ? Display : mono ? Mono : Sans,
            FontWeight = bold ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis,
            CharacterSpacing = ControlDisplay.Tracking(size)
        };
        // Tabular figures keep a live reading from shivering sideways.
        if (display) Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
        return text;
    }
    /// <summary>A reading and its unit on one baseline, whatever their sizes and faces.</summary>
    public static StackPanel Baseline(double gap, params TextBlock[] parts)
    {
        foreach (var part in parts) (part.TextLineBounds, part.VerticalAlignment) = (TextLineBounds.TrimToBaseline, VerticalAlignment.Bottom);
        var line = H(gap, parts);
        // Room for what hangs below the line in the largest part.
        line.Margin = new(0, 0, 0, Math.Round(parts.Max(p => p.FontSize) * .12));
        return line;
    }
    // Caption-level secondary text. Numeric readings get tabular mono; names and Chinese stay in the text face.
    public static TextBlock M(string value, string? color = null, double size = FCaption)
        => T(value, size, color ?? Slate, false, Numeric(value));
    static bool Numeric(string s) => !Cjk(s) && s.Count(char.IsDigit) >= Math.Max(1, s.Count(char.IsLetter));
    public static TextBlock Num(string value, double size, string? color = null) => T(value, size, color ?? Ink, true, true);
    // Quiet engraved inscription for a card's English plate.
    public static TextBlock Code(string value, string? color = null)
    {
        var t = T(value.ToUpperInvariant(), FCaption, color ?? P.Muted, true);
        t.CharacterSpacing = 60;
        t.Margin = new(0, 2, 0, 0);
        return t;
    }
    public static TextBlock Wrap(string value, double size = FSmall, string? color = null)
    {
        var t = T(value, size, color ?? Slate);
        t.TextWrapping = TextWrapping.Wrap;
        t.TextTrimming = TextTrimming.None;
        return t;
    }
    public static FontIcon Icon(string glyph, double size = 16, string? color = null) => new()
    { Glyph = glyph, FontSize = size, FontFamily = Symbols, Foreground = B(color ?? Ink) };
    public static StackPanel V(double gap, params Element[] children)
    {
        var p = new StackPanel { Spacing = gap, VerticalAlignment = VerticalAlignment.Center };
        foreach (var c in children) p.Children.Add(c);
        return p;
    }
    public static StackPanel H(double gap, params Element[] children)
    {
        var p = V(gap, children); p.Orientation = Orientation.Horizontal; return p;
    }
    /// <summary>Weight 0 is as wide as its content. A slider's column stops growing at the comfortable travel.</summary>
    public static Grid Columns(double gap, params (double weight, Element element)[] items)
    {
        var g = new Grid { ColumnSpacing = gap };
        foreach (var (w, e) in items)
        {
            Grid.SetColumn(e, g.ColumnDefinitions.Count);
            g.ColumnDefinitions.Add(new() { Width = w == 0 ? GridLength.Auto : new GridLength(w, GridUnitType.Star), MaxWidth = e is Rail { Longest: var most } ? most : double.PositiveInfinity });
            g.Children.Add(e);
        }
        return g;
    }
    public static Grid WithFooter(Element content, Element footer, double gap = 16)
    {
        var grid = new Grid { RowSpacing = gap };
        grid.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
        Grid.SetRow(footer, 1);
        grid.Children.Add(content);
        grid.Children.Add(footer);
        return grid;
    }
    public static Grid Pair(Element left, Element right, double gap = 10) => Columns(gap, (1, left), (0, right));
    public static Grid Even(double gap, params Element[] items) => Columns(gap, items.Select(e => (1d, e)).ToArray());
    /// <summary>One-pixel edge, lit from above. Colors that mark a state stay flat.</summary>
    public static Brush Rim(string edge) => P.Bevel(edge) is var (top, bottom) ? Fade(top, bottom) : B(edge);
    public static LinearGradientBrush Fade(string top, string bottom, double end = 1) => new()
    {
        StartPoint = new(.5, 0), EndPoint = new(.5, 1),
        GradientStops = { new() { Color = ColorOf(top), Offset = 0 }, new() { Color = ColorOf(bottom), Offset = end } }
    };
    /// <summary>The soft shadow of a floating capsule or knob. Plain layers, so it travels with its owner and shows in captures.</summary>
    public static Grid Lift(double radius)
    {
        var shade = new Grid { IsHitTestVisible = false };
        foreach (var (spread, drop, color) in new[] { (3d, 2d, P.ShadowAir), (2, 1.5, P.ShadowBody), (1, 1, P.ShadowNear) })
            shade.Children.Add(new Border { Margin = new(-spread, drop - spread, -spread, -spread - drop), CornerRadius = new(radius + spread), Background = B(color) });
        return shade;
    }
    /// <summary>Round slider knob with its own lit rim.</summary>
    public static Grid Bead(double width, double height, double radius, Element? mark = null)
    {
        var bead = new Grid { Width = width, Height = height };
        bead.Children.Add(Lift(radius));
        bead.Children.Add(new Border { Background = B(P.Knob), CornerRadius = new(radius), BorderThickness = new(1), BorderBrush = Fade(P.KnobRim.Top, P.KnobRim.Bottom), Child = mark });
        return bead;
    }
    public static Border Box(Element child, string? color = null, double radius = 22, double pad = 22, string? stroke = null)
        => new()
        {
            Background = B(color ?? CardFill),
            CornerRadius = new(radius),
            Padding = new(pad),
            BorderBrush = Rim(stroke ?? Line),
            BorderThickness = new(1),
            Child = child
        };
    // Second-level slot inside a card.
    public static Border Inner(Element child, double pad = 16, double radius = 16) => Box(child, Inset, radius, pad, P.InsetEdge);
    // A slot that holds an instrument. The change of fill is the frame, a second line around it would only add noise.
    public static Border Sunk(Element child, Thickness padding) => new() { Child = child, Background = B(Inset), CornerRadius = new(16), Padding = padding };
    public static Border Dot(string color = Mint, double size = 7) => new()
    { Background = B(color), Width = size, Height = size, CornerRadius = new(size) };
    // Restrained status text. No pill fill: one quiet indicator per card head.
    public static Border Tag(string text, string? bg = null, string? fg = null)
        => new() { Child = T(text, FCaption, fg ?? Slate), VerticalAlignment = VerticalAlignment.Center };
    public static Border StatusLine(string text, string color)
        => new() { Child = H(7, Dot(color, 6), T(text, FCaption, Slate)), VerticalAlignment = VerticalAlignment.Center };
    public static Border Pill(string text, string? fg = null)
    {
        var b = Box(T(text, FCaption, fg ?? Slate), Inset, 10, 0, P.InsetEdge);
        b.Padding = new(10, 4, 10, 4); b.VerticalAlignment = VerticalAlignment.Center; return b;
    }
    // Three heights only: 28, 34 and 40. A tile is a whole card or key that can be clicked, and brings its own size.
    public static KitButton Btn(object label, Action click, string? bg = null, string? fg = null, double height = 34,
        double width = double.NaN, bool enabled = true, double pad = double.NaN, bool island = false, string? disabledBg = null, bool tile = false)
    {
        bg ??= Inset;
        fg ??= Ink;
        double h = tile ? height : ControlDisplay.Height(height);
        if (double.IsNaN(pad)) pad = ControlDisplay.Padding(h);
        var b = new KitButton
        {
            Content = label is string s ? T(s, ControlDisplay.Label(tile ? 34 : h), fg, true) : label,
            OnIsland = island,
            Fill = bg,
            DisabledFill = disabledBg,
            CornerRadius = new(tile ? 14 : h / 2),
            Padding = new(pad, 0, pad, 0),
            Height = h,
            Width = !tile && !double.IsNaN(width) && width == height ? h : width,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            IsEnabled = enabled
        };
        if (label is string or TextBlock) b.TextInk = fg;
        if (label is StackPanel stack)
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, string.Join(" ", stack.Children.OfType<TextBlock>().Select(t => t.Text)));
        b.Click += (_, _) => click();
        return b;
    }
    /// <summary>Small round step key: 28 px to look at, 34 px to hit.</summary>
    public static KitButton Nudge(string glyph, Action click, bool enabled, string name)
    {
        var b = Btn(Icon(glyph, 10, Slate), click, Inset, width: 34, enabled: enabled, pad: 0);
        b.Inset = 3;
        NameOf(b, name);
        return b;
    }
    public static (string Fill, string Text) ChoiceColors(bool selected, bool island) => selected
        ? island ? (P.IslandAction, P.OnIslandAction) : (P.Selected, P.OnSelected) : island ? (P.IslandInset, P.OnIslandInset) : (Inset, Slate);
    public static KitButton Choice(string label, bool selected, Action click, bool island = false, double width = double.NaN)
    {
        var b = Btn(label, click, height: 34, width: width, pad: 8, island: island);
        b.CornerRadius = new(11);
        b.Choose(selected);
        return b;
    }
    public static TextBlock SegmentLabel(string text) => T(text, FSmall, Slate, true);
    // One capsule, one sliding thumb. See Segments.
    public static Border Segmented(IEnumerable<(string Label, bool Selected, Action Click)> items, bool island = false, bool enabled = true)
    {
        var list = items.ToArray();
        return new Segments(list.Select(i => (Element)SegmentLabel(i.Label)).ToArray(), Array.FindIndex(list, i => i.Selected), i => list[i].Click(),
            island, enabled, memory: string.Join("|", list.Select(i => i.Label))).View;
    }
    // Solid round color chip. The selected chip wears a high-contrast halo.
    public static KitButton Swatch(uint rgb, bool selected, Action click, bool enabled = true, string? name = null, double size = 26, bool island = false)
    {
        var grid = new Grid { Width = size + 12, Height = size + 12 };
        var ring = new Microsoft.UI.Xaml.Shapes.Ellipse
        { Width = size + 11, Height = size + 11, Stroke = B(island ? P.IslandText : Ink), StrokeThickness = 2, Visibility = selected ? Visibility.Visible : Visibility.Collapsed };
        grid.Children.Add(ring);
        grid.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse
        {
            Width = size, Height = size, Fill = B(rgb), Stroke = B(P.SwatchEdge), StrokeThickness = 1
        });
        var b = new KitButton { Content = grid, Fill = Clear, Padding = new(0), CornerRadius = new(size), IsEnabled = enabled, Tag = ring };
        if (!enabled) grid.Opacity = ControlDisplay.Opacity(false);
        ToolTipService.SetToolTip(b, (name == null ? "" : name + "  ") + $"#{rgb:X6}");
        NameOf(b, name ?? $"#{rgb:X6}");
        b.Click += (_, _) => click();
        return b;
    }
    // The engraved word is optional and comes from one short list, so it marks an area instead of repeating the title.
    public static readonly string[] Plates = ["INPUT", "AUDIO", "DISPLAY", "LIGHT", "THERMAL", "POWER", "SENSOR", "SCENE", "SAFETY", "SYSTEM"];
    public static Element Heading(string name, string plate = "", bool island = false)
    {
        var title = T(name, FTitle, island ? P.IslandText : Ink, true);
        return !Loc.ShowPlate(name, plate) ? title : H(12, title, Code(plate, island ? P.IslandSecondary : P.Muted));
    }
    public static Element AudioRow(Element row, double padding = 0)
    {
        var box = Box(row, Inset, 12, 0, Clear);
        box.BorderThickness = new(0);
        box.Padding = new(14, padding + 1, 8, padding + 1);
        return box;
    }
    public static Border Rule() => new() { Height = 1, Background = B(Line) };
    public static string Number(Metric m) => m.Value.ToString("F" + m.Decimals);

    // Raw transport fragments stay in engineering details, never on the console face.
    static readonly Regex Raw = new(@"(\b0x[0-9A-F]+\b|\bMI_\d+|\b[0-9A-F]{4}:[0-9A-F]{4}\b|\b\d+ B\b|\bHID\b|\bGET\b|\bVCP\b|\bFF00\b)", RegexOptions.IgnoreCase);
    public static string Humanize(string text)
    {
        var parts = text.Split(new[] { "/", "·" }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !Raw.IsMatch(p)).ToArray();
        return string.Join("  ·  ", parts.Select(Loc.Reported));
    }
    public static string ShortName(Device d) => d.Category switch
    {
        DeviceCategory.Pointer or DeviceCategory.Audio => d.Model.Split(' ', 2).Last(),
        DeviceCategory.Keyboard => d.Find<RapidTrigger>() != null || d.Details.Length > 0 ? "75 HE" : Loc.Mechanical75.Text,
        DeviceCategory.Display => d.Model.Split(' ').Reverse().Skip(1).FirstOrDefault() ?? d.Model,
        DeviceCategory.Gpu => string.Join(" ", d.Model.Split(' ').TakeLast(3)),
        DeviceCategory.System => d.Model.Split(' ').ElementAtOrDefault(2) ?? d.Label,
        DeviceCategory.Session => d.Find<AudioRouting>() != null ? Loc.AudioRouting.Text : Loc.DisplayTopology.Text,
        _ => d.Model.Split(' ', 2).Last()
    };
    public static string Symbol(Device d) => d.Category switch
    {
        DeviceCategory.Pointer => "\uE962",
        DeviceCategory.Keyboard => "\uE765",
        DeviceCategory.Audio => "\uE7F6",
        DeviceCategory.Display => "\uE7F4",
        DeviceCategory.Gpu => "\uE950",
        DeviceCategory.System => "\uE964",
        DeviceCategory.Controller => "\uE7FC",
        DeviceCategory.Deck => d.Find<Lighting>() != null ? "\uE781" : "\uE7F4",
        _ => d.Find<AudioRouting>() != null ? "\uE767" : "\uE7F8"
    };
}
