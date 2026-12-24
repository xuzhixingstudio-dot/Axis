namespace UniHub.UI;

// Wireless mouse console: performance, sensor, bindings and receiver.
public sealed partial class MainWindow
{
    PollingSettings? pollDraft;
    ImmutableArray<SensitivityNode>? curveDraft;
    SensitivityStyle? styleDraft;
    decimal matchReference = 30, matchObserved = 30;
    int? matchDpi;
    bool shiftLayer;
    PointerButton pointerButton = PointerButton.Left;
    PointerBinding? bindingDraft;

    void ClearPointerDrafts()
    {
        pollDraft = null;
        curveDraft = null;
        styleDraft = null;
        matchDpi = null;
        bindingDraft = null;
    }

    // One sentence for every advanced control that cannot be used right now.
    string? ProBlocked(Device d, PointerPro? pro, bool read) => pro == null ? Loc.NoAdvancedSettingsAvailable.Text : Blocked(d, pro.Id) ??
        (reads.Busy(d.Id) ? Loc.Reading.Text : !read || reads.Failed(d.Id) ? UiPolicy.Pending(d) ?? Loc.ReadFailed.Text : !pro.Editable ? Loc.OnboardProfileMismatchReadOnly.Text : null);

    // Left: the mouse itself and its sensitivity curve. The numbers that belong to it live in the inspector only.
    Element PerformanceBench(Device d)
    {
        var id = d.Id;
        var facts = Card(id, () =>
        {
            var now = Now(d) ?? d;
            var body = V(16, Pair(T(Loc.DeviceStatus.Text, 15, Ink, true), LiveStatus(() => reads.Busy(d.Id) ? (Loc.ReadingAdvancedSettings.Text, Amber) : state.Devices.GetValueOrDefault(id) is not { Connected: true } ? (Loc.ReceiverOffline.Text, P.Muted) :
                    UiPolicy.Pending(Now(d) ?? d) is { } hint ? (hint, P.Muted) : reads.Failed(id) ? (Loc.ReadFailed.Text, Amber) : Cap<PointerPro>(id) is { Editable: true } ? (Loc.AdvancedSettingsEditable.Text, Mint) : (Loc.AdvancedSettingsReadOnly.Text, Amber))),
                Even(12, Fact(Loc.DesktopBattery.Text, () => Cap<Battery>(id) is { } b ? b.Percent + "%" + (b.Charging ? Loc.DesktopCharging.Text : "") : Loc.Pending.Text), Fact(Loc.WirelessLink.Text, () => UiPolicy.SleepingPointer(Now(d) ?? d) ? Loc.Asleep.Text : Cap<PointerPro>(id)?.WirelessConnected switch { true => Loc.Connected.Text, false => Loc.Disconnected.Text, _ => Loc.Pending.Text })),
                Even(12, Fact(Loc.PointerButtonsSignalQuality.Text, () => ConsoleLabels.Quality(Cap<PointerPro>(id)?.Quality)), Fact(Loc.MouseFirmware.Text, () => Cap<FirmwareHealth>(id)?.Version ?? Loc.Pending.Text)));
            if (now.Find<PointerPro>()?.Warning is { } warning) body.Children.Add(Note(warning, true));
            return Box(Columns(28, (0, Art(now, 150, 190, MouseArt, false)), (1, body)), pad: 20);
        });
        var curve = Fresh(() => SensitivityCard(Now(d) ?? d, Cap<PointerPro>(id)), id);
        return Bench(V(14, facts, curve), Inspector(Fresh(() => StagePanel(Now(d) ?? d), id), PollingPanel(d), Fresh(() => LiftPanel(Now(d) ?? d), id)));
    }
    Element Fact(string name, Func<string> read) => Inner(V(3, T(name, FCaption, Slate), Reading(read, 16)), 12, 14);

    Element StagePanel(Device d)
    {
        if (d.Find<Dpi>() is not { } dpi) return Group(Loc.DPIStages.Text, null, T(Loc.NotRead.Text, FBody, Slate));
        bool can = Blocked(d, dpi.Id) == null;
        var rows = V(6);
        for (int i = 0; i < dpi.Stages.Length; i++)
        {
            int index = i;
            var (x, y) = (Field(dpi.Stages[i], dpi, can), Field(dpi.Y(i), dpi, can));
            NameOf(x, Loc.StageX.Format(i + 1));
            NameOf(y, Loc.StageY.Format(i + 1));
            var stage = Choice($"{i + 1}", i == dpi.ActiveIndex, () => { if (index != dpi.ActiveIndex) Put(d, new SelectDpiStage(index)); }, width: 38);
            NameOf(stage, Loc.SelectStage.Format(i + 1) + (i == dpi.ActiveIndex ? Loc.Selected.Text : ""));
            stage.IsEnabled = can;
            var apply = Btn(Loc.Apply.Text, () =>
            {
                if (!double.IsInteger(x.Value) || !double.IsInteger(y.Value)) Notify(Loc.EnterAWholeDPIValue.Text);
                else if ((int)x.Value == dpi.Stages[index] && (int)y.Value == dpi.Y(index)) Notify(Loc.StageUnchanged.Format(index + 1));
                else Put(d, new SetDpiAxes(index, (int)x.Value, (int)y.Value));
            }, enabled: can, pad: 12);
            rows.Children.Add(Columns(6, (0, stage), (0, M("X", Slate)), (1, x), (0, M("Y", Slate)), (1, y), (0, apply)));
        }
        return Group(Loc.DPIStages.Text, T($"{dpi.Range.Min:N0} – {dpi.Range.Max:N0}", FCaption, Slate), rows);
    }

    Element PollingPanel(Device d)
    {
        var id = d.Id;
        return Fresh(() =>
        {
            var now = Now(d) ?? d;
            var rate = now.Find<PollingRate>();
            var group = Group(Loc.PollingRate.Text, null, rate != null ? RateStrip(now, rate) : T(Loc.NotRead.Text, FBody, Slate));
            if (now.Find<PointerPro>() is not { } pro) return group;
            var draft = pollDraft ?? pro.Polling;
            int[] steps = [125, 500, 1000, 2000, 4000, 8000];
            var why = Blocked(now, pro.Id) ?? (UiPolicy.SleepingPointer(now) ? Loc.ReceiverSleeping.Text : null) ?? PointerTuning.CheckPolling(draft, rate?.Hz);
            bool editable = Blocked(now, pro.Id) == null;
            group.Children.Add(SwitchRow(Loc.AdaptiveGamePolling.Text, Loc.UseGamePollingInFullScreenAnd.Text, pro.Polling.Enabled,
                on => { pollDraft = null; Put(d, new SetSmartPolling(draft with { Enabled = on })); }, pro.Polling.Enabled ? editable : why == null));
            Element Pick(string name, int value, Func<int, PollingSettings> next) => Titled(name, Segmented(steps.Select(hz => (Hertz(hz), hz == value,
                (Action)(() => { pollDraft = next(hz); Render(); }))), enabled: editable && !pro.Polling.Enabled), 48);
            group.Children.Add(V(6, Pick(Loc.PointerConsoleDesktop.Text, draft.DesktopHz, hz => draft with { DesktopHz = hz }), Pick(Loc.PointerConsoleGame.Text, draft.GameHz, hz => draft with { GameHz = hz })));
            if (pro.Polling.Enabled) group.Children.Add(Reading(() => state.Live?.FullscreenGame switch { true => Loc.FullScreenGameDetected.Text, false => Loc.DesktopActive.Text, _ => Loc.EnabledWaitingForForegroundStatus.Text }, FCaption, Slate, false));
            else if (why != null && !UiPolicy.SleepingPointer(now)) group.Children.Add(Note(why, !UiPolicy.SleepingPointer(d)));
            return group;
        }, id);
    }

    // The everyday lift-off choice. Separate lift and landing heights are on the feel page.
    Element LiftPanel(Device d)
    {
        var pro = d.Find<PointerPro>();
        var why = ProBlocked(d, pro, pro?.Tracking != null);
        if (pro?.Tracking is not { } stored) return Group(Loc.LiftOffDistance.Text, null, T(Loc.NotRead.Text, FBody, Slate));
        bool can = why == null;
        void Set(SensorTracking next) { if (next != stored) Put(d, new SetPointerTracking(next)); }
        var group = Group(Loc.LiftOffDistance.Text, null, SwitchRow(Loc.SmartTracking.Text, Loc.StopTrackingOnLiftAndResumeOn.Text, stored.Enabled, on => Set(PointerTuning.Enable(stored, on)), can),
            Segmented(new[] { (1, Loc.Near.Text), (2, Loc.Medium.Text), (3, Loc.Far.Text) }.Select(x => (x.Item2, x.Item1 == stored.Distance, (Action)(() => Set(PointerTuning.Distance(stored, x.Item1))))), enabled: can && stored.Enabled));
        if (why != null) group.Children.Add(Note(why, !UiPolicy.SleepingPointer(d)));
        return group;
    }

    Element FeelBench(Device d)
    {
        var id = d.Id;
        return Bench(V(14, Fresh(() => RotationCard(Now(d) ?? d, Cap<PointerPro>(id)), id), Fresh(() => MatcherCard(Now(d) ?? d, Cap<Dpi>(id)), id)),
            Fresh(() => TrackingPanel(Now(d) ?? d, Cap<PointerPro>(id)), id));
    }

    Element SensitivityCard(Device d, PointerPro? pro)
    {
        var stored = pro?.Sensitivity;
        if (stored == null) return TopBox(V(12, Heading(Loc.DynamicSensitivity.Text, "INPUT"), T(Loc.NotRead.Text, FBody, Slate)));
        var why = ProBlocked(d, pro, true);
        bool can = why == null;
        var style = styleDraft ?? stored.Mode;
        bool custom = style == SensitivityStyle.Custom;
        var nodes = custom ? curveDraft ?? PointerTuning.Nodes(stored) : PointerTuning.Shape(style);
        bool dirty = !stored.Enabled || style != stored.Mode || custom && curveDraft is { } draft && !draft.AsSpan().SequenceEqual(PointerTuning.Nodes(stored).AsSpan());
        var card = Top(V(14, Pair(Heading(Loc.DynamicSensitivity.Text, "INPUT"), Switch(stored.Enabled, on =>
            Put(d, new SetPointerSensitivity(on ? PointerTuning.Request(stored!, style, nodes) : PointerTuning.Off(stored!))), can, Loc.DynamicSensitivity.Text)),
            Segmented(new[] { (SensitivityStyle.Classic, Loc.LinearBoost.Text), (SensitivityStyle.Natural, Loc.Smooth.Text), (SensitivityStyle.Jump, Loc.StepBoost.Text), (SensitivityStyle.Custom, Loc.Custom.Text) }
                .Select(s => (s.Item2, s.Item1 == style, (Action)(() =>
                {
                    if (s.Item1 == SensitivityStyle.Custom && curveDraft == null) curveDraft = stored.Mode == SensitivityStyle.Custom ? PointerTuning.Nodes(stored) : PointerTuning.Shape(style);
                    styleDraft = s.Item1;
                    Render();
                }))), enabled: can),
            SensitivityGraph(nodes, custom && can, stored.Enabled, n => { curveDraft = n; styleDraft = SensitivityStyle.Custom; Render(); })));
        if (custom)
        {
            card.Children.Add(Cells(5, 8, nodes.Select((n, i) => (Element)Inner(V(2, M(Loc.Point.Format(i + 1), P.Muted), Num($"{n.Speed:F2}×", FSmall), M(Loc.Counts.Format($"{n.Offset:0}"), Slate)), 10, 12))));
            card.Children.Add(H(8, Btn(Loc.AddPoint.Text, () => { curveDraft = PointerTuning.Add(nodes); Render(); }, height: 28, enabled: can && nodes.Length < 5),
                Btn(Loc.RemovePoint.Text, () => { curveDraft = PointerTuning.Remove(nodes); Render(); }, height: 28, enabled: can && nodes.Length > 3),
                Btn(Loc.Restore.Text, () => { curveDraft = null; styleDraft = null; Render(); }, height: 28, enabled: dirty && (curveDraft != null || styleDraft != null))));
        }
        card.Children.Add(Pair(why != null ? Note(why, !UiPolicy.SleepingPointer(d)) : Note(custom ? Loc.DragPointsOrAdjustWithArrowsPage.Text : Loc.FixedCurvesAreStoredOnTheMouse.Text),
            Btn(Loc.ApplyCurve.Text, () =>
            {
                var request = PointerTuning.Request(stored!, style, nodes);
                (curveDraft, styleDraft) = (null, null);
                Put(d, new SetPointerSensitivity(request));
            }, P.Accent, P.OnAccent, enabled: can && dirty && (!custom || PointerTuning.Valid(nodes)))));
        return TopBox(card);
    }

    // Speed multiplier over hand speed. Nodes move only in custom mode.
    Element SensitivityGraph(ImmutableArray<SensitivityNode> nodes, bool editable, bool active, Action<ImmutableArray<SensitivityNode>> commit)
    {
        var work = nodes;
        // The axes stay put while a node moves; they adapt when the edit is committed.
        double span = Math.Clamp(Math.Ceiling(nodes[^1].Offset * 1.2 / 20) * 20, 40, PointerTuning.MaxOffset);
        double peak = Math.Clamp(Math.Ceiling(nodes.Max(n => n.Speed) * 1.25 * 2) / 2, 2, 6);
        var plate = new CurvePlate(new(42, 34, 14, 28, 0, span, 0, peak), plan.Wide ? 270 : 214)
        {
            Nodes = () => [.. work.Select(n => new Point(n.Offset, n.Speed))],
            Columns = [.. Enumerable.Range(0, 5).Select(i => (span * i / 4, $"{span * i / 4:0}"))],
            Rows = [.. Enumerable.Range(0, 5).Select(i => (peak * i / 4, $"{peak * i / 4:0.0}×"))],
            Datum = 1, Handles = editable, Stroke = () => active ? Mint : P.Graph, InForce = () => active,
            Read = (_, at) => Loc.PointerConsoleCounts.Format($"{at.X:0}", $"{at.Y:F2}"),
            Move = editable ? (i, to) => work = PointerTuning.Move(work, i, to.X, to.Y) : null, KeyStep = new(1, .01f),
            Commit = () => { if (!work.AsSpan().SequenceEqual(nodes.AsSpan())) commit(work); },
            Cancel = () => work = nodes,
            Spoken = () => Loc.SensitivityCurve.Text + string.Join("，", work.Select(n => Loc.CountsTimes.Format($"{n.Offset:0}", $"{n.Speed:F2}")))
        };
        return Sunk(plate, new(8, 8, 10, 4));
    }

    Element MatcherCard(Device d, Dpi? dpi)
    {
        int current = matchDpi ?? dpi?.Stages[dpi.ActiveIndex] ?? 800;
        NumberBox Input(decimal value, double min, double max, Action<decimal> set)
        {
            var box = new NumberBox { Value = (double)value, Minimum = min, Maximum = max, SmallChange = 0, LargeChange = 0, RequestedTheme = WindowTheme.Requested,
                SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden };
            box.ValueChanged += (_, e) => { if (double.IsFinite(e.NewValue) && e.NewValue > 0) { set((decimal)e.NewValue); Render(); } };
            return box;
        }
        int? target = null;
        try { target = SensitivityMatch.Calculate(current, matchReference, matchObserved); }
        catch (ArgumentOutOfRangeException) { }
        bool can = dpi != null && target != null && Blocked(d, dpi.Id) == null;
        var fields = Top(V(8, Titled(dpi == null ? Loc.ExampleDpi.Text : Loc.CurrentDPI.Text, Input(current, 100, 50000, n => matchDpi = (int)n)), Titled(Loc.OldMouseTravel.Text, Input(matchReference, .01, 100000, n => matchReference = n)),
            Titled(Loc.NewMouseTravel.Text, Input(matchObserved, .01, 100000, n => matchObserved = n))));
        var result = Inner(V(10, T(Loc.MatchedDPI.Text, FCaption, Slate), Num(target is int t ? $"{t:N0} DPI" : Loc.OutOfRange.Text, 24, target == null ? Amber : null),
            Btn(Loc.ApplyToStage.Text, () => { matchDpi = null; Put(d, new SetDpiAxes(dpi!.ActiveIndex, target!.Value, target.Value)); }, P.Accent, P.OnAccent, enabled: can)), 14);
        var card = Top(V(12, Pair(Heading(Loc.MatchSensitivity.Text), M(Loc.LocalCalculation.Text, P.Muted)),
            Wrap(Loc.MoveBothMiceTheSameDistanceAnd.Text, FSmall, Slate), Columns(24, (3, fields), (2, result))));
        if (target == null) card.Children.Add(Note(Loc.ResultMustBe10050000ValuesAre.Text, true));
        else if (dpi == null) card.Children.Add(Note(UiPolicy.Pending(d) ?? Loc.ReadFailed.Text));
        else card.Children.Add(M(Loc.UseTheSameUnitsForBothDistances.Text, P.Muted));
        return TopBox(card);
    }
}
