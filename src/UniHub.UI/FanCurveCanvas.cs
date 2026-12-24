using Microsoft.UI.Xaml.Shapes;

namespace UniHub.UI;

public sealed partial class MainWindow
{
    readonly Dictionary<string, int> selectedChannels = [];

    static string SourceName(string source) => source switch
    {
        "CPU Tctl" => Loc.CPUCoreTctl.Text, "CPU" => Loc.CPUSocket.Text, "System" => Loc.System.Text, "VRM MOS" => Loc.VRM.Text, "PCH" => Loc.ChipsetPCH.Text, "GPU" => Loc.GPUCore.Text, _ => source
    };
    Metric? SourceReading(string source)
    {
        var owner = Devices.FirstOrDefault(d => d.Find<Telemetry>() != null && d.Category == (source == "GPU" ? DeviceCategory.Gpu : DeviceCategory.System));
        return source switch
        {
            "GPU" => Pick(owner, "core"), "VRM MOS" => Pick(owner, "vrm"), "PCH" => Pick(owner, "pch"),
            "CPU" => Pick(owner, "board.cpu"), "System" => Pick(owner, "board.system"), _ => Pick(owner, "cpu.tctl", "tctl")
        };
    }

    // Curve instrument: the plate redraws on edits, the temperature cursor rides above it on a spring.
    Element CurveCard(Device device, int index, FanChannel channel)
    {
        bool gpu = device.Category == DeviceCategory.Gpu, enabled = FanEditable(device, index);
        int min = Floor(channel);
        var draft = DraftFor(device, index, channel);
        var points = draft.Points;
        double height = plan.Wide ? 440 : 330;
        FanPoint[] held = [];
        var plate = new CurvePlate(new(46, 38, 18, 28, 30, 90, 0, 100), height)
        {
            Nodes = () => [.. points.Select(p => new Point(p.Celsius, p.DutyPercent))],
            // The watchdog and the driver go straight from node to node, so the plot does too.
            Spline = false,
            Columns = [.. Enumerable.Range(3, 7).Select(c => (c * 10d, $"{c * 10}°"))],
            Rows = [.. Enumerable.Range(0, 6).Select(n => (n * 20d, $"{n * 20}%"))],
            InForce = () => channel.FollowsTemperature && !draft.Dirty,
            Zone = channel.ZeroForbidden ? (40, Loc.PumpLimit40.Text) : null,
            Read = (_, at) => $"{at.X:0}° · {at.Y:0}%",
            Move = enabled ? (i, to) => points[i] = CurveDraft.Move(points, i, (int)Math.Round(to.X), (int)Math.Round(to.Y), min) : null,
            KeyStep = new(1, 1), CommitEachKey = true,
            Spoken = () => FanName(device, channel, index) + Loc.CoolingCurve.Text + string.Join("，", points.Select(p => Loc.Degrees.Format(p.Celsius, p.DutyPercent))),
            Grab = () => held = [.. points],
            Commit = () => { if (!points.SequenceEqual(held)) draft.Touch(); },
            Cancel = () => { points.Clear(); points.AddRange(held); }
        };
        var chips = H(8);

        // Cursor parts live as long as the card.
        double top = plate.Y(100), bottom = plate.Y(0);
        var cursorLine = new Border { Width = 1, Height = bottom - top, Background = B(Amber) };
        var cursorDot = new Ellipse { Width = 12, Height = 12, Fill = B(CardFill), Stroke = B(Amber), StrokeThickness = 2.5 };
        var cursorText = T("", FCaption, P.OnWarning, true, true);
        var cursorTag = new Border { Background = B(Amber), CornerRadius = new(10), Padding = new(9, 2, 9, 3), Width = 144, Child = cursorText };
        cursorText.HorizontalAlignment = HorizontalAlignment.Center;
        Drop(plate.Above, cursorLine, 0, top);
        Drop(plate.Above, cursorDot, -6, -6);
        Drop(plate.Above, cursorTag, 0, 4);
        Element[] cursor = [cursorLine, cursorDot, cursorTag];
        foreach (var part in cursor) Motion.Movable(part);
        bool placed = false;
        void Cursor()
        {
            var reading = SourceReading(draft.Source);
            bool show = reading != null && plate.Ready;
            foreach (var part in cursor) part.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show) return;
            double c = Math.Clamp((double)reading!.Value, 30, 90), x = plate.X(c), duty = plate.At(c);
            Spring? spring = placed && !plate.Held ? MotionSpec.Glide : null;
            placed = true;
            Motion.Move(cursorLine, Math.Round(x), 0, spring);
            Motion.Move(cursorDot, x, plate.Y(duty), spring);
            Motion.Move(cursorTag, Math.Clamp(x - cursorTag.Width / 2, 4, plate.ActualWidth - cursorTag.Width - 4), 0, spring);
            var label = channel.FollowsTemperature && !draft.Dirty ? "" : Loc.Draft.Text + " ";
            cursorText.Text = $"{reading.Value:F1}°C · {label}{duty:0}%";
        }
        void Chips()
        {
            chips.Children.Clear();
            foreach (var p in points) chips.Children.Add(Pill($"{p.Celsius}°  ·  {p.DutyPercent}%", Ink));
        }
        plate.Drawn += () => { Chips(); Cursor(); };
        binder.Each(Cursor);

        string Caption() => points.Count == 3 ? Loc.AddPoint.Text : Loc.RemovePoint3.Text;
        var caption = T(Caption(), FSmall, Ink, true);
        var apply = Btn(Loc.ApplyCurve.Text, () => ApplyCurve(device, index), P.Accent, P.OnAccent, enabled: false);
        var revert = Btn(Loc.ResetCurveDraft.Text, () => { draft.Reset(); Refresh(settled: device.Id); }, enabled: false);
        void Buttons() => (apply.IsEnabled, revert.IsEnabled) = draft.Buttons(enabled, channel.FollowsTemperature);
        var toggle = Btn(caption, () =>
        {
            if (points.Count == 4) points.RemoveAt(2);
            else
            {
                int i = Enumerable.Range(1, 2).MaxBy(i => points[i].Celsius - points[i - 1].Celsius);
                var (a, b) = (points[i - 1], points[i]);
                if (b.Celsius - a.Celsius < 2) { Notify(Loc.SpaceThePointsFartherApart.Text); return; }
                points.Insert(i, new((a.Celsius + b.Celsius) / 2, (a.DutyPercent + b.DutyPercent) / 2));
            }
            caption.Text = Caption();
            draft.Touch();
        }, enabled: enabled);
        void Edited() { caption.Text = Caption(); plate.Refresh(); Buttons(); }
        plate.Loaded += (_, _) => { draft.Changed -= Edited; draft.Changed += Edited; Buttons(); };
        plate.Unloaded += (_, _) => draft.Changed -= Edited;
        Buttons();

        var frame = Sunk(plate, new(8, 6, 12, 4));
        var note = Reading(() => draft.Dirty ? Loc.Draft.Text : ModeOf(Channel(device.Id, index)) == FanMode.Curve ? Loc.CurveActive.Text : Loc.CurrentlyApplyingActivatesTheCurve.Format(FanState(Channel(device.Id, index))), FCaption, Slate, false);
        var view = V(12, Pair(H(12, Heading(channel.Name, "THERMAL"), note), chips), frame,
            Pair(Wrap(gpu ? Loc.DragPointsOrUseArrowsForFine.Text : Loc.DragPointsOrUseArrowsToAdjust.Text, FCaption, Slate), H(8, toggle, revert, apply)));
        if (!enabled) view.Children.Add(Note(Loc.ReadOnlyChannelPreviewOnly.Text));
        return Box(view, pad: 20);
    }
}
