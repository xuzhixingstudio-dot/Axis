using System.Diagnostics;
using Microsoft.UI.Xaml.Input;
using Press = (bool Live, decimal Mm, bool Actuated, decimal Anchor, bool Reset);

namespace UniHub.UI;

internal static class SwitchPress
{
    // Only the effective sample and the most recent reversal point survive a frame.
    public static Press Sample(Press prior, Travel t, bool rapid, decimal mm, bool foreground, bool start = false)
    {
        if (!foreground || !t.ValidForDisplay(rapid) || (!prior.Live && !start)) return default;
        if (start) return (true, 0, false, 0, false);
        if (mm <= t.TopDeadZone) return (true, 0, false, 0, rapid && (prior.Actuated || prior.Reset));
        mm = Math.Min(mm, 4 - t.BottomDeadZone);
        if (!rapid) return (true, mm, mm >= t.Actuation, 0, false);
        if (prior.Actuated)
        {
            var peak = Math.Max(prior.Anchor, mm);
            return peak - mm >= t.Release ? (true, mm, false, mm, true) : (true, mm, true, peak, false);
        }
        if (prior.Reset && prior.Anchor > 0)
        {
            var trough = Math.Min(prior.Anchor, mm);
            if (mm - trough < t.Press) return (true, mm, false, trough, true);
        }
        else if (mm < t.Actuation) return (true, mm, false, 0, false);
        return (true, mm, true, mm, false);
    }
}

internal sealed class SwitchPressVisualizer
{
    readonly Canvas rail = new() { Width = 86, Height = 200, Background = B(Clear) };
    readonly TranslateTransform stem = new();
    readonly ScaleTransform spring = new() { CenterY = 164 };
    readonly Border cursor = Dot(Ink, 12), sensor = Dot(Gray, 6), led = Dot(Gray);
    readonly Border depth = Bar(4, 0, Mint, 2);
    readonly Border band = new() { Background = B(ThemePalette.TravelBand), Width = 26 };
    readonly TextBlock reading = M("0.000 mm", Ink, 18), status = T("", 12, Slate, true);
    readonly TextBlock signal = T("", 12, Slate, true), action = T(Loc.StartTest.Text, 13, P.OnAccent, true);
    readonly TextBlock actuationValue = Num("", FSmall), pressValue = Num("", FSmall), releaseValue = Num("", FSmall);
    readonly TextBlock topValue = Num("", FSmall, Slate), bottomValue = Num("", FSmall, Slate);
    readonly Border actuationLine = Bar(50, 2, Mint), topZone = Bar(26, 0, P.DeadZone), bottomZone = Bar(26, 0, P.DeadZone);
    readonly Button toggle;
    readonly TextBlock scope;
    Travel travel;
    bool rapid;
    readonly bool instant, physical;
    Windows.System.VirtualKey? held;
    readonly Func<bool> foreground;
    Press state;
    uint? pointer;
    decimal position, from, target;
    long started, listeningSince;
    public Border Card { get; }

    public SwitchPressVisualizer(string key, Travel travel, bool rapid, Func<bool> foreground, bool instant, bool physical = false)
    {
        this.physical = physical;
        this.travel = travel;
        this.rapid = rapid;
        this.foreground = foreground;
        this.instant = instant;
        toggle = Btn(action, Toggle, P.Accent, P.OnAccent, height: 28, width: 92);
        DrawScale();
        actuationValue.Foreground = pressValue.Foreground = releaseValue.Foreground = B(P.Tone);
        Values();
        // Low and wide, so the deck above it and the instrument share one screen.
        scope = T(physical ? Loc.LiveKeyTestInForeground.Text : Loc.SimulatedKey.Text + key, FCaption, P.Muted);
        var labels = Even(24, Top(V(8, Label(Loc.Actuation.Text, actuationValue, P.Tone), Label(Loc.TopDeadZone.Text, topValue), Label(Loc.BottomDeadZone.Text, bottomValue))),
            Top(V(8, Label(Loc.RTPress.Text, pressValue, P.Tone), Label(Loc.RTRelease.Text, releaseValue, P.Tone))));
        var text = V(14, Pair(H(12, T(Loc.TravelGauge.Text, 15, Ink, true), scope), reading), Rule(), labels, Rule(),
            Pair(H(10, led, status, signal), toggle), Wrap(physical ? Loc.PressIllustration.Text : Loc.StartTheTestDragTheRulerUp.Text, FCaption, P.Muted));
        Card = Box(Columns(26, (0, Section()), (0, rail), (1, text)), CardFill, 18, 14);
        rail.PointerPressed += (_, e) =>
        {
            if (!state.Live || held != null || pointer != null || !e.GetCurrentPoint(rail).Properties.IsLeftButtonPressed) return;
            if (!rail.CapturePointer(e.Pointer)) return;
            pointer = e.Pointer.PointerId;
            Animate(Depth(e));
        };
        rail.PointerMoved += (_, e) => Drag(e);
        rail.PointerReleased += (_, e) =>
        {
            if (pointer != e.Pointer.PointerId) return;
            Drag(e);
            Return(e);
            rail.ReleasePointerCapture(e.Pointer);
        };
        rail.PointerCanceled += (_, e) => Return(e);
        rail.PointerCaptureLost += (_, e) => Return(e);
        Paint(0);
    }

    static Grid Label(string name, TextBlock value, string? color = null) => Pair(T(name, FCaption, color ?? Slate), value);
    void Values()
    {
        actuationValue.Text = $"{travel.Actuation:F2} mm";
        topValue.Text = $"{travel.TopDeadZone:F2} mm";
        bottomValue.Text = $"{travel.BottomDeadZone:F2} mm";
        pressValue.Text = rapid ? $"{travel.Press:F2} mm" : Loc.Off.Text;
        releaseValue.Text = rapid ? $"{travel.Release:F2} mm" : Loc.Off.Text;
    }
    /// <summary>Another key, or new values for this one. A running detection keeps running with them.</summary>
    public void Show(string key, Travel next, bool rapidOn)
    {
        if (!physical) scope.Text = Loc.SimulatedKey.Text + key;
        if (next == travel && rapidOn == rapid) return;
        rapid = rapidOn;
        if (state.Live && !next.ValidForDisplay(rapid)) Pause();
        Preview(next);
    }

    // Also used while a slider is dragged.
    public void Preview(Travel next)
    {
        travel = next;
        Canvas.SetTop(actuationLine, Y(next.Actuation) - 1);
        topZone.Height = Y(next.TopDeadZone) - 12;
        var bottom = Y(4 - next.BottomDeadZone);
        Canvas.SetTop(bottomZone, bottom);
        bottomZone.Height = 188 - bottom;
        Values();
        Paint(position);
    }
    static string Format(decimal mm) => FormattableString.Invariant($"{mm:F3} mm");
    static double Y(decimal mm) => 12 + 44 * (double)mm;
    static void Place(Canvas c, Element item, double x, double y)
    {
        Canvas.SetLeft(item, x);
        Canvas.SetTop(item, y);
        c.Children.Add(item);
    }
    static Border Bar(double w, double h, string color, double r = 0) =>
        new() { Width = w, Height = h, Background = B(color), CornerRadius = new(r) };

    void DrawScale()
    {
        Place(rail, Bar(26, 176, Inset, 5), 46, 12);
        var bottom = Y(4 - travel.BottomDeadZone);
        topZone.Height = Y(travel.TopDeadZone) - 12;
        bottomZone.Height = 188 - bottom;
        Place(rail, topZone, 46, 12);
        Place(rail, bottomZone, 46, bottom);
        for (int i = 0; i <= 40; i++)
        {
            double y = Y(i / 10m), width = i % 10 == 0 ? 20 : i % 5 == 0 ? 13 : 6;
            Place(rail, Bar(width, 1, i % 10 == 0 ? Slate : P.RailTick), 41 - width, y);
            if (i % 10 == 0) Place(rail, M((i / 10).ToString()), 5, y - 8);
        }
        if (P.Dark) Place(rail, depth, 57, 12);
        Place(rail, band, 46, 12);
        Place(rail, actuationLine, 32, Y(travel.Actuation) - 1);
        Place(rail, cursor, 53, 6);
    }

    Canvas Section()
    {
        var c = new Canvas { Width = 174, Height = 200, HorizontalAlignment = HorizontalAlignment.Center };
        Place(c, Bar(146, 6, Inset, 3), 14, 183);
        Place(c, Bar(120, 91, P.Housing, 10), 27, 83);
        Place(c, Bar(78, 80, CardFill, 6), 48, 84);
        foreach (var x in new[] { 24, 126 })
        {
            Place(c, Bar(24, 86, P.Guide, 5), x, 83);
            Place(c, Bar(24, 8, Slate, 2), x, 90);
            Place(c, Bar(4, 46, CardFill, 2), x + 10, 107);
        }
        var moving = new Canvas { RenderTransform = stem };
        Place(moving, Bar(26, 56, P.Stem, 4), 74, 24);
        Place(moving, Bar(12, 63, P.StemCore, 3), 81, 40);
        Place(moving, Bar(18, 14, P.StemFoot, 3), 78, 96);
        Place(moving, Bar(68, 10, P.StemFoot, 3), 53, 61);
        Place(moving, Bar(138, 29, P.Cap, 9), 18, 6);
        Place(moving, Bar(120, 15, P.CapTop, 7), 27, 5);
        Place(moving, Bar(26, 2, P.CapMark, 1), 74, 11);
        Place(c, moving, 0, 0);
        var coils = new Canvas { RenderTransform = spring };
        for (int i = 0; i < 12; i++)
        {
            double y = 71 + i * 7.75, x = i % 2 == 0 ? 60 : 114;
            var segment = new PathFigure { StartPoint = new(x, y) };
            segment.Segments.Add(new BezierSegment
            {
                Point1 = new(x, y + 4), Point2 = new(174 - x, y + 4), Point3 = new(174 - x, y + 7.75)
            });
            coils.Children.Add(new PathShape { Data = new PathGeometry { Figures = { segment } },
                Stroke = B(i % 2 == 0 ? P.Spring : P.Dark ? P.StemCore : P.Base), StrokeThickness = 2.6 });
        }
        Place(c, coils, 0, 0);
        Place(c, Bar(134, 14, P.Base, 4), 20, 164);
        Place(c, Bar(30, 5, P.StemFoot, 2), 72, 159);
        Place(c, sensor, 84, 168);
        return c;
    }

    public void SetAvailable(bool available)
    {
        toggle.IsEnabled = available && travel.ValidForDisplay(rapid);
        if (!toggle.IsEnabled && state.Live) Pause();
    }

    // A single mock frame for capture. No input subscription or animation timer.
    public void ShowSample()
    {
        state = SwitchPress.Sample(default, travel, rapid, 0, true, start: true);
        state = SwitchPress.Sample(state, travel, rapid, 1.6m, true);
        Paint(state.Mm);
    }

    void Toggle()
    {
        if (state.Live) { Pause(); return; }
        listeningSince = Stopwatch.GetTimestamp();
        state = SwitchPress.Sample(default, travel, rapid, 0, foreground(), start: true);
        Paint(0);
    }

    public void CheckTimeout()
    {
        if (physical && state.Live && (!foreground() || Stopwatch.GetElapsedTime(listeningSince).TotalMinutes >= 2))
            Pause();
    }

    public void Respond(KeyRoutedEventArgs e, bool down)
    {
        if (!physical || !state.Live || pointer != null || !foreground()) return;
        if (e.Key is not (>= Windows.System.VirtualKey.A and <= Windows.System.VirtualKey.Z
            or Windows.System.VirtualKey.Space or >= Windows.System.VirtualKey.Number0 and <= Windows.System.VirtualKey.Number9))
            return;
        e.Handled = true;
        if (down && held == e.Key || !down && held != e.Key) return;
        held = down ? e.Key : null;
        Animate(down ? 4 : 0);
    }

    public void Pause()
    {
        CompositionTarget.Rendering -= Frame;
        held = null;
        state = default;
        pointer = null;
        rail.ReleasePointerCaptures();
        Paint(0);
    }

    decimal Depth(PointerRoutedEventArgs e)
    {
        var y = e.GetCurrentPoint(rail).Position.Y;
        return Math.Round((decimal)Math.Clamp((y - 12) / 44, 0, 4), 3);
    }

    void Drag(PointerRoutedEventArgs e)
    {
        if (pointer != e.Pointer.PointerId) return;
        // Follow the captured pointer directly so a fast reversal never loses the RT peak.
        CompositionTarget.Rendering -= Frame;
        Update(Depth(e));
    }

    void Return(PointerRoutedEventArgs e)
    {
        if (pointer != e.Pointer.PointerId) return;
        pointer = null;
        Animate(0);
    }

    void Animate(decimal mm)
    {
        CompositionTarget.Rendering -= Frame;
        from = position;
        target = mm;
        started = Stopwatch.GetTimestamp();
        if (instant || from == target) Update(mm);
        else CompositionTarget.Rendering += Frame;
    }

    void Frame(object? sender, object args)
    {
        var f = Math.Min(1, Stopwatch.GetElapsedTime(started).TotalMilliseconds / (pointer == null ? 145 : 55));
        if (f == 1) CompositionTarget.Rendering -= Frame;
        Update(Math.Round(target + (from - target) * (decimal)Math.Pow(1 - f, 3), 3));
    }

    void Update(decimal mm)
    {
        state = SwitchPress.Sample(state, travel, rapid, mm, foreground());
        if (state.Live) Paint(mm); else Pause();
    }

    void Paint(decimal mm)
    {
        // Physical travel spans the full stroke. Only the switch logic clamps dead zones.
        position = mm;
        double offset = (double)mm * 11;
        stem.Y = offset;
        spring.ScaleY = (93 - offset) / 93;
        if (P.Dark) depth.Height = Y(mm) - Y(0);
        Canvas.SetTop(cursor, Y(mm) - 6);
        var peak = state.Actuated ? state.Anchor : travel.Actuation;
        var reset = Math.Max(travel.TopDeadZone, peak - travel.Release);
        Canvas.SetTop(band, Y(reset));
        band.Height = rapid ? Math.Max(0, Y(peak) - Y(reset)) : 0;
        reading.Text = physical ? held?.ToString() ?? (pointer == null ? "" : Loc.Simulate.Text + Format(mm)) : Format(mm);
        var label = state.Live ? Loc.Testing.Text : Loc.Paused.Text;
        if (status.Text != label)
        {
            status.Text = label;
            led.Background = B(state.Live ? Mint : Gray);
            action.Text = state.Live ? Loc.PauseTest.Text : Loc.StartTest.Text;
        }
        var message = !travel.ValidForDisplay(rapid) ? Loc.CheckActuationAndDeadZones.Text : state.Actuated ? Loc.Activated.Text :
            state.Reset ? Loc.ResetRapidTrigger.Text : Loc.Idle.Text;
        if (signal.Text == message) return;
        signal.Text = message;
        signal.Foreground = B(state.Actuated || state.Reset ? P.Dark ? Mint : Pine : Slate);
        sensor.Background = cursor.Background = B(state.Actuated ? Mint : Slate);
    }
}
