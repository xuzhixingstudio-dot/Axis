using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;

namespace UniHub.UI;

/// <summary>Embedded templates for the current theme and motion setting.</summary>
internal static class ControlStyles
{
    static (bool Dark, bool Quiet, ResourceDictionary? Styles)? cache;

    public static Style? Get(string key)
    {
        bool quiet = Motion.Quiet;
        if (cache is not { } hit || hit.Dark != P.Dark || hit.Quiet != quiet)
        {
            ResourceDictionary? styles = null;
            // A template that fails to load must not take the window down. The system template is a complete fallback.
            try { styles = (ResourceDictionary)XamlReader.Load(StyleSheet.Fill(StyleSheet.Read(), StyleSheet.Tokens(P, quiet))); }
            catch (Exception e) { System.Diagnostics.Trace.TraceError("Control styles: " + e.Message); }
            cache = hit = (P.Dark, quiet, styles);
        }
        return hit.Styles != null && hit.Styles.TryGetValue(key, out var style) ? style as Style : null;
    }
}

/// <summary>The one button. Hover and press are layers over the fill, and the whole key sinks on a spring.</summary>
internal sealed class KitButton : Button
{
    string fill = Clear;
    string? hover, press, off, ink;
    double inset;
    Border? veil, sink, idle, rim, dot;
    Grid? lift;
    bool chosen, quiet;

    public KitButton()
    {
        MinWidth = 0;
        MinHeight = 0;
        BorderThickness = new(0);
        Style = ControlStyles.Get("Button");
        RegisterPropertyChangedCallback(ButtonBase.IsPressedProperty, (_, _) => Motion.Press(this, IsPressed));
        IsEnabledChanged += (_, _) => { Ink(); Dress(); };
    }

    public string Fill { get => fill; set { fill = value; Background = B(value); Dress(); } }
    /// <summary>Replaces the derived hover, press and disabled fills for buttons on dark instrument glass.</summary>
    public string? HoverFill { set { hover = value; Dress(); } }
    public string? PressFill { set { press = value; Dress(); } }
    public string? DisabledFill { set { off = value; Dress(); } }
    /// <summary>Text color of a plain label. Labels built from several parts keep their own colors.</summary>
    public string? TextInk { get => ink; set { ink = value; Ink(); } }
    public bool OnIsland { get; set; }
    /// <summary>Shrinks the visible key inside its hit area, so a 28 px key is still a 34 px target.</summary>
    public double Inset { set { inset = value; Dress(); } }

    /// <summary>Selected or not, in place: a raised capsule with a green mark, or a quiet slot. Nothing changes size, so neighbours do not move.</summary>
    public void Choose(bool on, bool quietSlot = false)
    {
        var (background, text) = ChoiceColors(on, OnIsland);
        if (fill == background && ink == text && chosen == on && quiet == quietSlot) return;
        chosen = on;
        quiet = quietSlot;
        fill = background;
        Background = B(background);
        if (Content is TextBlock) TextInk = text;
        Dress();
    }

    void Ink()
    {
        if (ink != null && Content is TextBlock text) text.Foreground = B(IsEnabled ? ink : P.DisabledText(OnIsland));
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        veil = GetTemplateChild("Veil") as Border;
        sink = GetTemplateChild("Sink") as Border;
        idle = GetTemplateChild("Off") as Border;
        rim = GetTemplateChild("Rim") as Border;
        dot = GetTemplateChild("Dot") as Border;
        lift = GetTemplateChild("Lift") as Grid;
        if (veil == null)
        {
            // System template: the same colors through its own resource names.
            Resources["ButtonBackgroundPointerOver"] = B(HoverColor);
            Resources["ButtonBackgroundPressed"] = B(PressColor);
            Resources["ButtonBackgroundDisabled"] = B(OffColor);
        }
        // Bindings can disable a button before it joins the visual tree.
        Ink();
        Dress();
    }

    bool Bare => fill == Clear;
    string HoverColor => hover ?? (Bare ? P.Veil : P.Hover(fill));
    string PressColor => press ?? (Bare ? P.Sink : P.Pressed(fill));
    string OffColor => off ?? (Bare ? Clear : P.DisabledFill(OnIsland));

    void Dress()
    {
        if (veil == null || sink == null || idle == null || rim == null) return;
        veil.Background = B(HoverColor);
        sink.Background = B(PressColor);
        idle.Background = B(OffColor);
        // Switched off, the outline stays and follows the fill that is really showing.
        bool action = IsEnabled && fill == P.IslandAction && (OnIsland || P.Dark);
        var (top, bottom) = action ? P.IslandRim
            : chosen && IsEnabled ? P.SelectedRim : P.Lip(IsEnabled ? fill : OffColor);
        rim.BorderBrush = Fade(top, bottom);
        rim.Visibility = Bare || quiet && !chosen ? Visibility.Collapsed : Visibility.Visible;
        if (dot != null)
        {
            dot.Visibility = chosen ? Visibility.Visible : Visibility.Collapsed;
            dot.Background = B(P.HeroMark);
        }
        if (lift != null)
        {
            lift.Children.Clear();
            if (chosen || action && !P.Dark) lift.Children.Add(Kit.Lift(CornerRadius.TopLeft));
        }
        if (GetTemplateChild("Face") is Element face) face.Margin = new(inset);
    }
}

/// <summary>
/// The one slider. Real <see cref="Slider"/> semantics for keyboard, focus and screen readers, with its own rail. The wheel is
/// never handled, so it always scrolls the page. A value is committed on release, and only if it changed.
/// </summary>
internal sealed class Rail : Slider
{
    public enum Look { Bar, Ruler, Column }

    readonly Look look;
    readonly double least, most, step;
    readonly bool island;
    Canvas? stage;
    Element? knob;
    Border? fillBar;
    RulerMarks? marks;
    double settled, reach, laid, start = 8;
    bool dragging, typed, quietly;

    public Action<double>? Preview { get; init; }
    public Action<double>? Commit { get; init; }
    public string? FillColor { get; init; }
    public double Longest => look == Look.Ruler ? 80 * LayoutPlan.RulerPitch + 16 : look == Look.Bar ? LayoutPlan.Slider : double.PositiveInfinity;
    public double? Center { get; init; }
    public double? Warning { get; init; }

    public Rail(double value, double min, double max, double step, Look look = Look.Bar, bool island = false)
    {
        (least, most, this.step, this.look, this.island) = (min, Math.Max(min, max), step > 0 ? step : 1, look, island);
        // The defaults are 0 to 100, so raise the ceiling before the floor.
        Maximum = Math.Max(100, most);
        Minimum = least;
        Maximum = most;
        StepFrequency = SmallChange = this.step;
        LargeChange = Math.Max(this.step, (most - least) / 10);
        IsThumbToolTipEnabled = false;
        Style = ControlStyles.Get("Rail");
        MinHeight = MinWidth = 0;
        VerticalAlignment = VerticalAlignment.Center;
        if (look == Look.Column) { Orientation = Orientation.Vertical; Width = 56; }
        else (Height, MaxWidth) = (look == Look.Ruler ? 56 : 28, Longest);
        settled = Snap(value);
        quietly = true;
        Value = settled;
        quietly = false;
        SizeChanged += (_, _) => Draw();
        IsEnabledChanged += (_, _) => Opacity = ControlDisplay.Opacity(IsEnabled);
    }

    /// <summary>True while the user holds it. Snapshots wait until it is let go.</summary>
    public bool Held => dragging || typed;

    double Snap(double v) => Math.Clamp(Math.Round(least + Math.Round((v - least) / step) * step, 6), least, most);

    /// <summary>Hardware truth. The knob springs there, which is also how a rejected value returns.</summary>
    public void Show(double value)
    {
        value = Snap(value);
        settled = value;
        if (Held || Math.Abs(value - Value) < 1e-9) return;
        quietly = true;
        Value = value;
        quietly = false;
        Place(MotionSpec.Detent);
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        stage = GetTemplateChild("Stage") as Canvas;
        Draw();
    }

    double Fraction(double v) => most <= least ? 0 : look == Look.Ruler ? Math.Log(v / least) / Math.Log(most / least) : (v - least) / (most - least);
    double Along => look == Look.Column ? ActualHeight - 20 : ActualWidth - 16;

    static Border Bar(Canvas c, double x, double y, double w, double h, string color, double r = 2)
    {
        var bar = new Border { Width = Math.Max(0, w), Height = Math.Max(0, h), Background = B(color), CornerRadius = new(r) };
        Kit.Drop(c, bar, x, y);
        return bar;
    }

    // Everything that does not move is drawn once per size.
    void Draw()
    {
        if (stage == null || Along <= 0 || Math.Abs(laid - Along) < .5) return;
        reach = laid = Along;
        stage.Children.Clear();
        fillBar = null;
        marks = null;
        double w = reach;
        if (look == Look.Ruler)
        {
            // Whole pixels between the marks. The scale ends with its last mark, and the knob travels exactly that far.
            double scale = XamlRoot?.RasterizationScale ?? 1;
            reach = 80 * PixelGrid.Pitch(w, RulerMarks.Count, scale, LayoutPlan.RulerPitch);
            start = 8 + Math.Floor((w - reach) / 2);
            w = reach;
            marks = new RulerMarks(w, island, Fraction(Math.Clamp(Value, least, most)));
            Kit.Drop(stage, marks.View, start - 8, 0);
            foreach (var n in new[] { least, 400d, 1600, 6400, 25600, most }.Distinct().Where(n => n >= least && n <= most))
            {
                var label = M(n >= 10000 ? $"{n / 1000:0.#}K" : n.ToString("N0"), island ? P.IslandSecondary : P.Muted);
                Kit.Drop(stage, label, Math.Clamp(start + w * Fraction(n) - 14, 0, start + w - 20), 37);
            }
            // Three pixels around the center of a one-pixel mark.
            knob = Bar(stage, start - 1, 0, 3, 34, island ? P.HeroMark : Mint, 1.5);
        }
        else if (look == Look.Column)
        {
            for (int i = 0; i <= 10; i++) Bar(stage, i % 5 == 0 ? 4 : 9, 10 + w * i / 10, i % 5 == 0 ? 12 : 7, 1, i % 5 == 0 ? P.Muted : P.Standby, 0);
            Bar(stage, 30, 10, 4, w, P.Track);
            fillBar = Bar(stage, 30, 10, 4, w, FillColor ?? Mint);
            if (Warning is double limit) Bar(stage, 24, 9 + w * (1 - Fraction(limit)), 16, 2, Amber, 1);
            knob = Bead(34, 14, 5, new Border { Height = 2, Width = 18, Background = B(P.KnobLine), CornerRadius = new(1) });
            Kit.Drop(stage, knob, 15, 3);
        }
        else
        {
            Bar(stage, 8, 12, w, 4, island ? P.IslandTrack : P.Track);
            if (Center is double mid) Bar(stage, 7 + w * Fraction(mid), 6, 2, 16, island ? P.IslandSecondary : P.Muted, 1);
            fillBar = Bar(stage, 8, 12, w, 4, FillColor ?? Mint);
            if (Warning is double limit)
            {
                double x = 8 + w * Fraction(limit);
                Bar(stage, x - 1, 5, 2, 18, Amber, 1);
                Bar(stage, x + 1, 12, w - (x - 8) - 1, 4, P.WarningBand);
            }
            double radius = P.Dark ? 6 : 8;
            knob = Bead(2 * radius, 2 * radius, radius);
            Kit.Drop(stage, knob, 8 - radius, 14 - radius);
        }
        Motion.Movable(knob);
        Place(null);
    }

    void Place(Spring? spring)
    {
        if (knob == null || reach <= 0) return;
        double at = reach * Fraction(Math.Clamp(Value, least, most));
        if (look == Look.Column)
        {
            Motion.Move(knob, 0, reach - at, spring);
            if (fillBar != null) Motion.Clip(fillBar, 0, reach - at, 0, 0, spring);
            return;
        }
        Motion.Move(knob, at, 0, spring);
        marks?.Follow(at / reach);
        if (fillBar == null) return;
        double from = Center is double mid ? reach * Fraction(mid) : 0;
        Motion.Clip(fillBar, Math.Min(from, at), 0, reach - Math.Max(from, at), 0, spring);
    }

    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);
        if (quietly) return;
        Place(dragging ? null : MotionSpec.Detent);
        Preview?.Invoke(Snap(newValue));
    }

    protected override void OnPointerWheelChanged(PointerRoutedEventArgs e) { }

    protected override void OnPointerPressed(PointerRoutedEventArgs e)
    {
        if (!IsEnabled || dragging) return;
        var buttons = e.GetCurrentPoint(this).Properties;
        if (!ControlDisplay.StartsSliderDrag(buttons.IsLeftButtonPressed, buttons.IsRightButtonPressed, buttons.IsMiddleButtonPressed)) return;
        if (stage == null) { base.OnPointerPressed(e); return; }
        if (!CapturePointer(e.Pointer)) return;
        dragging = true;
        typed = false;
        DragGuard.Enter();
        Focus(FocusState.Pointer);
        if (knob != null && look == Look.Bar) Motion.Scale(knob, 1.18, MotionSpec.Detent);
        Follow(e);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerRoutedEventArgs e)
    {
        if (stage == null) { base.OnPointerMoved(e); return; }
        if (dragging) { Follow(e); e.Handled = true; }
    }

    protected override void OnPointerReleased(PointerRoutedEventArgs e)
    {
        if (stage == null) { base.OnPointerReleased(e); Settle(); return; }
        if (!dragging) return;
        Follow(e);
        Release();
        ReleasePointerCapture(e.Pointer);
        e.Handled = true;
        Settle();
    }

    protected override void OnPointerCaptureLost(PointerRoutedEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (!dragging) return;
        // Taken away mid-drag, for example by another window. That is not a decision, so nothing is written.
        Release();
        Return();
    }

    protected override void OnPointerEntered(PointerRoutedEventArgs e)
    {
        base.OnPointerEntered(e);
        if (IsEnabled && !dragging && knob != null && look == Look.Bar) Motion.Scale(knob, 1.1, MotionSpec.Detent);
    }

    protected override void OnPointerExited(PointerRoutedEventArgs e)
    {
        base.OnPointerExited(e);
        if (!dragging && knob != null && look == Look.Bar) Motion.Scale(knob, 1, MotionSpec.Detent);
    }

    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        double before = Value;
        base.OnKeyDown(e);
        if (Value != before) typed = true;
    }
    protected override void OnKeyUp(KeyRoutedEventArgs e)
    {
        base.OnKeyUp(e);
        if (typed) Settle();
    }
    protected override void OnLostFocus(RoutedEventArgs e)
    {
        base.OnLostFocus(e);
        if (typed) Settle();
    }

    void Follow(PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(this).Position;
        double f = look == Look.Column ? Math.Clamp(1 - (p.Y - 10) / Math.Max(1, reach), 0, 1) : Math.Clamp((p.X - start) / Math.Max(1, reach), 0, 1);
        Value = Snap(look == Look.Ruler ? least * Math.Pow(most / least, f) : least + (most - least) * f);
    }

    void Release()
    {
        dragging = false;
        if (knob != null && look == Look.Bar) Motion.Scale(knob, 1, MotionSpec.Detent);
        DragGuard.Exit();
    }

    void Return()
    {
        quietly = true;
        Value = settled;
        quietly = false;
        Place(MotionSpec.Detent);
        Preview?.Invoke(settled);
    }

    void Settle()
    {
        typed = false;
        var value = Snap(Value);
        if (!ControlDisplay.Changed(settled, value)) return;
        settled = value;
        Commit?.Invoke(value);
    }
}

/// <summary>One sliding thumb, graphite on dark surfaces and white in the gallery.</summary>
internal sealed class Segments
{
    // A card that is rebuilt around the same choice hands its thumb position over, so the slide is never cut short.
    static readonly Dictionary<string, (int Index, long At)> Last = [];

    readonly Grid layers = new();
    readonly Grid thumb;
    readonly KitButton[] keys;
    readonly Dictionary<int, Border> points = [];
    readonly double gap;
    readonly string onText, offText, memory;
    int index;
    double cell;
    public Border View { get; }

    public Segments(IReadOnlyList<Element> labels, int selected, Action<int> pick, bool island = false, bool enabled = true,
        double height = 34, double gap = 2, string? track = null, string? trackEdge = null, string memory = "", double radius = double.NaN, bool mark = false)
    {
        this.gap = gap;
        this.memory = memory;
        index = selected;
        (onText, offText) = island ? (P.IslandText, P.IslandSecondary) : (P.OnSelected, Slate);
        double inner = height - 6, round = double.IsNaN(radius) ? inner / 2 : radius;
        thumb = new Grid { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Stretch, IsHitTestVisible = false };
        var rim = island ? P.IslandRim : P.SelectedRim;
        thumb.Children.Add(Lift(round));
        thumb.Children.Add(new Border
        {
            Background = B(island ? P.IslandAction : P.Selected), CornerRadius = new(round), BorderThickness = new(1),
            BorderBrush = Fade(rim.Top, rim.Bottom)
        });
        Motion.Movable(thumb);
        keys = labels.Select((label, i) =>
        {
            var key = new KitButton
            {
                Content = label, Fill = Clear, OnIsland = island, Height = inner, CornerRadius = new(round), Padding = new(8, 0, 8, 0), IsEnabled = enabled,
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center
            };
            key.Click += (_, _) =>
            {
                if (i == index) return;
                Select(i);
                pick(i);
            };
            if (label is TextBlock t)
            {
                NameOf(key, t.Text);
                // Anchor to the centered label, never to the bottom edge of the moving thumb.
                if (mark || island || P.Dark)
                {
                    var point = points[i] = Dot(P.HeroMark, 5);
                    point.VerticalAlignment = VerticalAlignment.Center;
                    point.HorizontalAlignment = HorizontalAlignment.Left;
                    point.Margin = new(-11, 0, 0, 0);
                    key.Content = new Grid { Children = { t, point } };
                    key.SizeChanged += (_, _) => point.Opacity = key.ActualWidth >= t.ActualWidth + 28 ? 1 : 0;
                }
            }
            return key;
        }).ToArray();
        layers.Children.Add(thumb);
        layers.Children.Add(Even(gap, keys));
        View = new Border
        {
            Child = layers, Background = B(track ?? (island ? P.IslandWell : P.Well)), BorderBrush = Rim(trackEdge ?? (island ? P.IslandInsetEdge : P.InsetEdge)),
            BorderThickness = new(1), CornerRadius = new(round + 3), Padding = new(2)
        };
        if (!enabled) thumb.Opacity = ControlDisplay.Opacity(false);
        Paint();
        int start = selected;
        if (memory != "" && Last.TryGetValue(memory, out var prior) && Environment.TickCount64 - prior.At < 700 && prior.Index < keys.Length) start = prior.Index;
        layers.SizeChanged += (_, e) =>
        {
            double next = (e.NewSize.Width - gap * (keys.Length - 1)) / Math.Max(1, keys.Length);
            bool first = cell == 0;
            if (next <= 0 || Math.Abs(next - cell) < .25) return;
            thumb.Width = cell = next;
            if (first && start >= 0 && index >= 0 && start != index) { Motion.Move(thumb, X(start), 0); Motion.Move(thumb, X(index), 0, MotionSpec.Glide); }
            else Place(false);
        };
    }

    double X(int i) => i * (cell + gap);
    void Place(bool slide)
    {
        thumb.Visibility = index < 0 ? Visibility.Collapsed : Visibility.Visible;
        if (index >= 0 && cell > 0) Motion.Move(thumb, X(index), 0, slide ? MotionSpec.Glide : null);
    }
    void Paint()
    {
        foreach (var (i, point) in points) point.Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
        for (int i = 0; i < keys.Length; i++)
            foreach (var text in Texts((Element)keys[i].Content))
                if (text.Tag is not "status") text.Foreground = B(i == index ? onText : text.Tag is string quiet && quiet != "" ? quiet : offText);
        for (int i = 0; i < keys.Length; i++)
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(keys[i], i == index ? Loc.ControlsCurrent.Text : "");
    }
    static IEnumerable<IconOrText> Texts(Element e) => e switch
    {
        TextBlock t => [new(t, null)], FontIcon f => [new(null, f)], Panel p => p.Children.OfType<Element>().SelectMany(Texts), _ => []
    };
    readonly record struct IconOrText(TextBlock? Text, FontIcon? Icon)
    {
        public object? Tag => Text?.Tag ?? Icon?.Tag;
        public Brush Foreground { set { if (Text != null) Text.Foreground = value; else Icon!.Foreground = value; } }
    }

    public void Select(int next)
    {
        if (next == index) return;
        if (memory != "") Last[memory] = (index, Environment.TickCount64);
        bool visible = index >= 0;
        index = next;
        Paint();
        Place(visible);
    }
}

/// <summary>The one switch: a knob on a spring over a track that changes color with it.</summary>
internal sealed class Toggle
{
    static readonly Dictionary<string, long> Last = [];
    readonly KitButton view;
    readonly Grid knob;
    readonly Border track;
    readonly SolidColorBrush fill, face;
    readonly string name;
    public Button View => view;
    public bool On { get; private set; }
    const double Travel = 20;

    public Toggle(bool on, Action<bool> set, bool enabled, string name)
    {
        On = on;
        this.name = name;
        fill = B(on ? Pine : P.SwitchOff);
        face = B(P.SwitchKnob(on));
        knob = new Grid { Width = 18, Height = 18, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(2, 0, 0, 0) };
        knob.Children.Add(Lift(9));
        knob.Children.Add(new Border { CornerRadius = new(9), Background = face });
        // Pressed into the surface: shaded above, lit below.
        track = new Border { Width = 44, Height = 24, CornerRadius = new(12), Background = fill, Child = knob, BorderThickness = new(1), BorderBrush = Fade(P.SwitchRim.Top, P.SwitchRim.Bottom) };
        // 34 px high target around a 24 px track.
        view = new KitButton
        {
            Content = track, Fill = Clear, HoverFill = Clear, PressFill = Clear, Height = 34, Width = 48, Padding = new(2, 0, 2, 0), CornerRadius = new(17),
            IsEnabled = enabled, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center
        };
        if (!enabled) track.Opacity = ControlDisplay.Opacity(false);
        view.IsEnabledChanged += (_, _) => track.Opacity = ControlDisplay.Opacity(view.IsEnabled);
        Motion.Movable(knob);
        // Rebuilt right after a click: finish the slide that the click started.
        bool resume = Last.TryGetValue(name, out var at) && Environment.TickCount64 - at < 500;
        Motion.Move(knob, (resume ? !on : on) ? Travel : 0, 0);
        if (resume) Motion.Move(knob, on ? Travel : 0, 0, MotionSpec.Detent);
        view.Click += (_, _) => { bool next = !On; Last[name] = Environment.TickCount64; Show(next); set(next); };
        Name();
    }

    public bool Enabled { set => view.IsEnabled = value; }
    public void Show(bool on)
    {
        if (on == On) return;
        On = on;
        Motion.Tint(fill, on ? Pine : P.SwitchOff);
        Motion.Tint(face, P.SwitchKnob(on));
        Motion.Move(knob, on ? Travel : 0, 0, MotionSpec.Detent);
        Name();
    }
    void Name() => NameOf(view, name + (On ? Loc.ControlsOn.Text : Loc.ControlsOff.Text));
}
