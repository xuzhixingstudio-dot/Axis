namespace UniHub.UI;

public sealed partial class MainWindow
{
    Element RotationCard(Device d, PointerPro? pro)
    {
        var stored = pro?.Rotation;
        if (stored == null) return TopBox(V(12, Heading(Loc.AngleCalibration.Text, "INPUT"), T(Loc.NotRead.Text, FBody, Slate)));
        var why = ProBlocked(d, pro, true);
        bool can = why == null;
        int degrees = stored.Degrees;
        void Set(int value) => Put(d, new SetPointerRotation(new(true, Math.Clamp(value, -PointerTuning.MaxAngle, PointerTuning.MaxAngle))));
        var readout = Num($"{degrees:+0;-0;0}°", FHero, Ink);
        var (dial, turn) = AngleDial(degrees, can, n => readout.Text = $"{n:+0;-0;0}°", Set);
        var track = Track(degrees, -PointerTuning.MaxAngle, PointerTuning.MaxAngle, 1, n => Set((int)n),
            preview: n => { readout.Text = $"{n:+0;-0;0}°"; turn((int)n); }, center: 0);
        EnableTrack(track, can);
        var card = Top(V(16, Pair(Heading(Loc.AngleCalibration.Text, "INPUT"), Switch(stored.Enabled, on => Put(d, new SetPointerRotation(new(on, degrees))), can, Loc.AngleCalibration.Text)),
            Columns(24, (0, dial), (1, V(6, T(Loc.SensorAngle.Text, FSmall, Slate), readout, Wrap(Loc.AlignHorizontalMotionWithTheScreenRange.Text, FCaption, Slate)))),
            Columns(12, (0, M("-44°", P.Muted)), (1, track), (0, M("+44°", P.Muted))),
            H(8, Btn(Loc.Zero.Text, () => Set(0), enabled: can && degrees != 0), Btn("−1°", () => Set(degrees - 1), enabled: can && degrees > -PointerTuning.MaxAngle),
                Btn("+1°", () => Set(degrees + 1), enabled: can && degrees < PointerTuning.MaxAngle))));
        if (why != null) card.Children.Add(Note(why, !UiPolicy.SleepingPointer(d)));
        else if (!stored.Enabled) card.Children.Add(Note(Loc.CurrentlyOffAdjustingTheAngleEnablesCalibration.Text));
        card.Children.Add(EvidenceNote(pro, "Rotation"));
        return TopBox(card);
    }

    // Compass limited to the sector the sensor accepts. Dragging anywhere on the dial turns the needle.
    static (Element View, Action<int> Turn) AngleDial(int degrees, bool enabled, Action<int> preview, Action<int> commit)
    {
        const double size = 236, c = size / 2, r = 104;
        var canvas = new Canvas { Width = size, Height = size, Background = B(Clear) };
        Drop(canvas, Disc(size, B(P.DialFace)), 0, 0);
        Point At(double deg, double radius) => new(c + radius * Math.Sin(deg * Math.PI / 180), c - radius * Math.Cos(deg * Math.PI / 180));
        canvas.Children.Add(Arc(c, c, r, -90 - PointerTuning.MaxAngle, -90 + PointerTuning.MaxAngle, P.DialArc, 3));
        for (int a = 0; a < 360; a += 4)
        {
            int signed = a > 180 ? a - 360 : a;
            bool inside = Math.Abs(signed) <= PointerTuning.MaxAngle, major = signed % 20 == 0;
            var (p, q) = (At(a, r - 6), At(a, r - (major ? 18 : 12)));
            canvas.Children.Add(Segment(p.X, p.Y, q.X, q.Y, inside ? major ? Ink : Slate : P.DialMinor, major && inside ? 1.6 : 1));
        }
        foreach (int a in new[] { -40, -20, 0, 20, 40 })
        {
            var label = M($"{a}", a == 0 ? Ink : Slate);
            label.Width = 30; label.TextAlignment = TextAlignment.Center;
            var p = At(a, r - 32);
            Drop(canvas, label, p.X - 15, p.Y - 9);
        }
        canvas.Children.Add(Segment(c - 58, c, c + 58, c, P.DialArc, 1, 3, 3));
        var turn = new RotateTransform { Angle = degrees, CenterX = c, CenterY = c };
        var needle = new Canvas { Width = size, Height = size, RenderTransform = turn };
        needle.Children.Add(Segment(c, c + 30, c, c - r + 2, Mint, 2.5));
        needle.Children.Add(Segment(c - 46, c, c + 46, c, Mint, 2));
        Drop(needle, Dot(Mint, 14), c - 7, c - r - 5);
        canvas.Children.Add(needle);
        Drop(canvas, Slab(34, 52, P.DialPuck, 17, P.DialPuckEdge), c - 17, c - 26);
        Drop(canvas, Slab(3, 12, Mint, 2), c - 1.5, c - 18);
        int current = degrees;
        void Show(int n) { current = n; turn.Angle = n; }
        if (enabled)
            Draggable(canvas, _ => true, p =>
            {
                double angle = Math.Atan2(p.X - c, c - p.Y) * 180 / Math.PI;
                Show((int)Math.Round(Math.Clamp(angle, -PointerTuning.MaxAngle, PointerTuning.MaxAngle)));
                preview(current);
            }, () => { if (current != degrees) commit(current); }, () => { Show(degrees); preview(degrees); });
        else canvas.Opacity = ControlDisplay.Opacity(false);
        NameOf(canvas, Loc.AngleDialNowDegrees.Format(degrees));
        return (canvas, Show);
    }

    Element TrackingPanel(Device d, PointerPro? pro)
    {
        var stored = pro?.Tracking;
        if (stored == null) return Group(Loc.SmartTracking.Text, null, T(Loc.NotRead.Text, FBody, Slate));
        var why = ProBlocked(d, pro, true);
        bool can = why == null, on = stored.Enabled, split = stored.Asymmetric;
        var value = stored;
        void Set(SensorTracking next) { if (next != stored) Put(d, new SetPointerTracking(next)); }
        var card = Group(Loc.SmartTracking.Text, Switch(on, v => Set(PointerTuning.Enable(value, v)), can, Loc.SmartTracking.Text),
            Wrap(Loc.TrackingStopsOnLiftAndResumesOn.Text, FCaption, Slate),
            Titled(Loc.LiftOff.Text, Segmented(new[] { (1, Loc.Near.Text), (2, Loc.Medium.Text), (3, Loc.Far.Text) }.Select(x => (x.Item2, x.Item1 == value.Distance,
                (Action)(() => Set(PointerTuning.Distance(value, x.Item1))))), enabled: can && on), 64),
            SwitchRow(Loc.AsymmetricLiftAndLanding.Text, Loc.SetBothHeightsLandingMustBeLower.Text, split, v => Set(PointerTuning.Asymmetric(value, v)), can && on));
        var liftText = Num(Loc.Level.Format(value.Lift), FSmall);
        var landText = Num(Loc.Level.Format(value.Landing), FSmall);
        Border liftMark = Slab(44, 3, Mint, 2), landMark = Slab(44, 3, ThemePalette.Ice, 2);
        void Place(int lift, int landing) { Canvas.SetTop(liftMark, LodY(lift) - 1); Canvas.SetTop(landMark, LodY(landing) - 1); liftText.Text = Loc.Level.Format(lift); landText.Text = Loc.Level.Format(landing); }
        Element Slot(string name, int current, int min, int max, TextBlock label, string color, Func<int, SensorTracking> next)
        {
            var track = Track(current, min, max, 1, n => Set(next((int)n)), preview: n => { var t = next((int)n); Place(t.Lift, t.Landing); }, fill: color);
            EnableTrack(track, can && on && split);
            label.MinWidth = 48; label.TextAlignment = TextAlignment.Right;
            return V(4, Pair(H(8, Dot(color, 7), T(name, FBody, Ink)), label), track, LodTicks(min, max));
        }
        var slots = V(18, Slot(Loc.LiftOffHeight.Text, value.Lift, PointerTuning.MinLift, PointerTuning.MaxLift, liftText, Mint, n => PointerTuning.Lift(value, n)),
            Slot(Loc.LandingHeight.Text, value.Landing, 1, PointerTuning.MaxLift - 1, landText, ThemePalette.Ice, n => PointerTuning.Landing(value, n)));
        card.Children.Add(Inner(Columns(14, (0, LodScale(liftMark, landMark)), (1, slots)), 12));
        Place(value.Lift, value.Landing);
        if (!(can && on && split)) card.Children.Add(Note(why ?? (!on ? Loc.EnableSmartTrackingToAdjust.Text : Loc.AsymmetricModeAllows26LevelsPerHeight.Text), why != null && !UiPolicy.SleepingPointer(d)));
        card.Children.Add(EvidenceNote(pro, "SmartTracking"));
        return card;
    }

    static double LodY(int step) => 150 - step * 5;
    // Side view: the desk at the bottom and 26 height steps above it.
    static Element LodScale(Border lift, Border landing)
    {
        var c = new Canvas { Width = 96, Height = 166 };
        Drop(c, Slab(96, 10, P.Desk, 3), 0, 152);
        for (int i = 1; i <= PointerTuning.MaxLift; i++)
            c.Children.Add(Segment(8, LodY(i), i % 5 == 0 ? 24 : 16, LodY(i), i % 5 == 0 ? Slate : P.RailTick));
        foreach (int i in new[] { 5, 15, 25 }) Drop(c, M($"{i}", P.Muted), 28, LodY(i) - 9);
        Drop(c, lift, 48, 0);
        Drop(c, landing, 48, 0);
        return c;
    }
    static Element LodTicks(int min, int max)
    {
        var c = new Canvas { Height = 8 };
        c.SizeChanged += (_, _) =>
        {
            c.Children.Clear();
            double w = c.ActualWidth - 16;
            if (w <= 0) return;
            for (int i = min; i <= max; i++)
                c.Children.Add(Segment(8 + w * (i - min) / (max - min), 0, 8 + w * (i - min) / (max - min), i % 5 == 0 ? 7 : 4, i % 5 == 0 ? Slate : P.RailTick));
        };
        return c;
    }

    static Element EvidenceNote(PointerPro? pro, string feature)
    {
        var (text, _) = ConsoleLabels.Evidence(pro?.Evidence.GetValueOrDefault(feature));
        return M(Loc.ProtocolEvidence.Text + text, P.Muted);
    }
}
