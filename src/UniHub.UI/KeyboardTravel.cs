namespace UniHub.UI;

public sealed partial class MainWindow
{
    // Everything the travel instrument and its inspector show, worked out once per update from hardware, selection and draft.
    sealed record TravelView(ImmutableArray<MatrixKey> Keys, string Name, string Scope, KeyReading Point, KeyReading Top, KeyReading Bottom, KeyReading Press, KeyReading Release,
        bool Rapid, bool Continuous, bool Independent, Travel Travel, MagneticControls? Shared, string? Why, bool Can, bool CanPoint)
    {
        public string? PointProblem { get; init; }
        public string? ZoneProblem { get; init; }
        public bool PointDirty { get; init; }
        public bool ZoneDirty { get; init; }
        public bool RapidDirty { get; init; }
    }

    TravelView? Travels(string id)
    {
        if (state.Devices.GetValueOrDefault(id) is not { } d || d.Find<KeyboardMatrix>() is not { } matrix) return null;
        var keys = KeyMatrix.Targets(matrix, keySelection);
        var rt = d.Find<RapidTrigger>();
        var shared = keySelection.IsEmpty ? d.Find<MagneticControls>() : null;
        var stored = rt?.Settings.Default;
        if (keys.IsEmpty && stored == null && shared == null) return null;
        KeyReading Read(Func<MatrixKey, decimal> value, decimal? fallback) => keys.IsEmpty ? new(fallback ?? 0, false) : KeyMatrix.Read(keys, value);
        var point = shared != null ? new KeyReading(shared.Actuation / 100m, false) : Read(k => k.ActuationMm, stored?.Actuation);
        var top = Read(k => k.TopDeadzoneMm, stored?.TopDeadZone);
        var bottom = Read(k => k.BottomDeadzoneMm, stored?.BottomDeadZone);
        var press = Read(k => k.RapidPressMm, stored?.Press);
        var release = Read(k => k.RapidReleaseMm, stored?.Release);
        bool Same(bool? drafted, Func<MatrixKey, bool> read) => drafted is bool v && !keys.IsEmpty && keys.All(k => read(k) == v);
        // A draft that says what the keyboard already stores is no draft any more.
        if (!queue.Pending(id))
        {
            if (keyDraft.Point == point.Value && !point.Mixed) keyDraft = keyDraft with { Point = null };
            if (keyDraft.TopZone == top.Value && !top.Mixed) keyDraft = keyDraft with { TopZone = null };
            if (keyDraft.BottomZone == bottom.Value && !bottom.Mixed) keyDraft = keyDraft with { BottomZone = null };
            if (keyDraft.Press == press.Value && !press.Mixed) keyDraft = keyDraft with { Press = null };
            if (keyDraft.Release == release.Value && !release.Mixed) keyDraft = keyDraft with { Release = null };
            if (Same(keyDraft.Rapid, k => k.RapidEnabled)) keyDraft = keyDraft with { Rapid = null };
            if (Same(keyDraft.Continuous, k => k.ContinuousRt)) keyDraft = keyDraft with { Continuous = null };
            if (Same(keyDraft.Independent, k => k.Independent)) keyDraft = keyDraft with { Independent = null };
        }
        var draft = keyDraft;
        decimal mm = draft.Point ?? point.Value, up = draft.TopZone ?? top.Value, down = draft.BottomZone ?? bottom.Value;
        bool rapid = draft.Rapid ?? (keys.IsEmpty ? rt?.Settings.Enabled == true : keys.All(k => k.RapidEnabled));
        bool independent = draft.Independent ?? (!keys.IsEmpty && keys.All(k => k.Independent));
        decimal pressMm = draft.Press ?? press.Value, releaseMm = independent ? draft.Release ?? release.Value : pressMm;
        var why = matrix.Keys.IsEmpty ? shared == null ? Loc.ReadAllKeysFirst.Text : null : Blocked(d, matrix.Id);
        bool can = why == null && !matrix.Keys.IsEmpty && !reads.Busy(d.Id);
        var name = keys.IsEmpty || keySelection.IsEmpty ? Loc.KeyboardConsoleAllKeys.Text : keys.Length == 1 ? KeyMatrix.Name(matrix, keys[0]) : Loc.Keys.Format(keys.Length);
        return new(keys, name, name, point, top, bottom, press, release, rapid, draft.Continuous ?? (!keys.IsEmpty && keys.All(k => k.ContinuousRt)), independent,
            new(mm, pressMm, releaseMm, up, down), shared, why, can, shared != null ? Blocked(d, shared.Id) == null && !reads.Busy(d.Id) : can)
        {
            PointDirty = draft.Point != null, ZoneDirty = draft.TopZone != null || draft.BottomZone != null,
            RapidDirty = (draft.Rapid, draft.Continuous, draft.Independent, draft.Press, draft.Release) is not (null, null, null, null, null),
            PointProblem = draft.Point == null || keys.IsEmpty ? null : KeyMatrix.CheckActuation(keys, mm),
            ZoneProblem = draft is { TopZone: null, BottomZone: null } || keys.IsEmpty ? null : KeyMatrix.CheckDeadzone(keys, draft.TopZone, draft.BottomZone)
        };
    }

    // Stays alive while points, dead zones and selections change, so a running detection is never cut off.
    Element TravelInstrument(Device d)
    {
        var id = d.Id;
        var view = Travels(id)!;
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        switchPreview?.Pause();
        var preview = switchPreview = new(view.Name, view.Travel, view.Rapid,
            () => !closed && page == "focus" && focus == id && GetForegroundWindow() == hwnd &&
                state.Devices.GetValueOrDefault(id) is { Connected: true, Handle: HandleState.Acquired },
            Motion.Quiet, physical: state.Live != null);
        binder.Each(() =>
        {
            if (Travels(id) is not { } now) return;
            if (!DragGuard.Active) preview.Show(now.Name, now.Travel, now.Rapid);
            preview.SetAvailable(state.Devices.GetValueOrDefault(id) is { Connected: true, Handle: HandleState.Acquired });
        });
        return preview.Card;
    }

    Element TravelPanel(Device d)
    {
        var id = d.Id;
        if (Travels(id) is not { } first) return Note(Loc.ReadAllKeysToAdjustTravel.Text, true);
        void Draft(KeyDraft next) { keyDraft = next; Refresh(); }
        Travel Here() => Travels(id)?.Travel ?? first.Travel;
        void Live(Travel next) => switchPreview?.Preview(next);
        void Done() => keyDraft = new();

        StepRow Row(string name, decimal min, decimal max, decimal step, Func<KeyDraft, decimal, KeyDraft> set, Func<Travel, decimal, Travel> look) =>
            new(name, min, min, max, step, Mm, v => Draft(set(keyDraft, v)), v => Live(look(Here(), v)), 64);
        var point = Row(Loc.Actuation.Text, KeyMatrix.MinActuation, KeyMatrix.MaxActuation, .01m, (k, v) => k with { Point = v }, (t, v) => t with { Actuation = v });
        var top = Row(Loc.TopDeadZone.Text, 0, KeyMatrix.MaxDeadzone, .1m, (k, v) => k with { TopZone = v }, (t, v) => t with { TopDeadZone = v });
        var bottom = Row(Loc.BottomDeadZone.Text, 0, KeyMatrix.MaxDeadzone, .1m, (k, v) => k with { BottomZone = v }, (t, v) => t with { BottomDeadZone = v });
        var press = Row(Loc.Sensitivity.Text, KeyMatrix.MinRapid, KeyMatrix.MaxRapid, .01m, (k, v) => k with { Press = v }, (t, v) => t with { Press = v, Release = Travels(id)?.Independent == true ? t.Release : v });
        var release = Row(Loc.KeyboardTravelRelease.Text, KeyMatrix.MinRapid, KeyMatrix.MaxRapid, .01m, (k, v) => k with { Release = v }, (t, v) => t with { Release = v });
        Toggle rapid = new(first.Rapid, on => Draft(keyDraft with { Rapid = on }), first.Can, Loc.DesktopRapidTrigger.Text),
            split = new(first.Independent, on => Draft(keyDraft with { Independent = on }), first.Can, Loc.SeparatePressAndRelease.Text),
            chain = new(first.Continuous, on => Draft(keyDraft with { Continuous = on }), first.Can, Loc.ContinuousRT.Text);

        // Save line under each group: the problem or nothing on the left, the two keys on the right.
        (Element View, Action<string?, bool, bool, string> Show) Footer(Action revert, Action apply)
        {
            var problem = Wrap("", FCaption, Amber);
            var undo = Btn(Loc.Restore.Text, revert, height: 28);
            var save = Btn(Loc.Apply.Text, apply, P.Accent, P.OnAccent, 28);
            return (Pair(problem, H(6, undo, save)), (text, dirty, can, scope) =>
            {
                problem.Text = text ?? "";
                undo.IsEnabled = dirty;
                save.IsEnabled = can && dirty && text == null;
                ((TextBlock)save.Content).Text = Loc.ApplyTo.Text + " " + scope;
            });
        }
        var pointFoot = Footer(() => Draft(keyDraft with { Point = null }), () =>
        {
            if (Travels(id) is not { } v || Now(d) is not { } now) return;
            if (v.Shared != null) Put(now, new SetOnboard(OnboardField.Actuation, (int)Math.Round(v.Travel.Actuation * 100)));
            else RunBatch(now, Loc.AdjustActuation.Text, Loc.ActuationWillBe.Format(v.Scope, Mm(v.Travel.Actuation)), KeyMatrix.Actuation(v.Keys, v.Travel.Actuation), Done);
        });
        var zoneFoot = Footer(() => Draft(keyDraft with { TopZone = null, BottomZone = null }), () =>
        {
            if (Travels(id) is not { } v || Now(d) is not { } now) return;
            RunBatch(now, Loc.AdjustDeadZones.Text, Loc.TopDeadZoneBottom.Format(v.Scope, Mm(v.Travel.TopDeadZone), Mm(v.Travel.BottomDeadZone)), KeyMatrix.Deadzone(v.Keys, keyDraft.TopZone, keyDraft.BottomZone), Done);
        });
        var rapidFoot = Footer(() => Draft(keyDraft with { Rapid = null, Continuous = null, Independent = null, Press = null, Release = null }), () =>
        {
            if (Travels(id) is not { } v || Now(d) is not { } now) return;
            RunBatch(now, Loc.AdjustRapidTrigger.Text, v.Rapid ? Loc.RapidTriggerOnPressRelease.Format(v.Scope, Mm(v.Travel.Press), Mm(v.Travel.Release)) : Loc.RapidTriggerOff.Format(v.Scope),
                KeyMatrix.Rapid(v.Keys, keyDraft.Rapid, keyDraft.Continuous, keyDraft.Independent, keyDraft.Press, keyDraft.Release), Done);
        });

        // One number for the whole board, written straight to the keyboard. Only shown while the board uses it.
        var shared = Area(() => Travels(id) is { Shared: { SharedRapid: true } } v && Blocked(Now(d) ?? d, v.Shared!.Id) is var why ? (true, why == null && !reads.Busy(d.Id)) : (false, false), () =>
            Travels(id) is { Shared: { SharedRapid: true } m } ? V(2, Level(id, Loc.SharedSensitivity.Text, () => Cap<MagneticControls>(id)?.Sensitivity, 10, 200, Blocked(Now(d) ?? d, m.Id) == null && !reads.Busy(d.Id),
                n => Put(d, new SetOnboard(OnboardField.Sensitivity, n)), n => Mm(n / 100m), nameWidth: 76), T(Loc.SelectKeysToAdjustPressAndRelease.Text, FCaption, Slate)) : new Border { Margin = new(0, 0, 0, -10) });
        var blocked = new Border();
        var socd = Area(() => (Cap<RapidTrigger>(id)?.SocdEnabled, Cap<RapidTrigger>(id)?.Settings.Enabled, Shape(id)), () =>
        {
            if (Now(d) is not { } now || now.Find<RapidTrigger>() is not { } rt) return new Border();
            bool canClose = rt.SocdEnabled && Blocked(now, rt.Id) == null;
            return V(6, Pair(T(Loc.RapidTriggerMaster.Text, FSmall, Slate), T(OnOff(rt.Settings.Enabled), FSmall, Ink, true)),
                Pair(T(Loc.OppositeKeyPrioritySOCD.Text, FSmall, Slate), canClose ? Btn(Loc.DisableSafely.Text, () => Put(now, new DisableSocd()), height: 28) : T(OnOff(rt.SocdEnabled), FSmall, rt.SocdEnabled ? Amber : Ink, true)));
        });

        binder.Each(() =>
        {
            if (Travels(id) is not { } v) return;
            bool live = v.Can && v.Rapid;
            point.Show(v.Travel.Actuation, v.Point.Mixed && !v.PointDirty, v.CanPoint);
            top.Show(v.Travel.TopDeadZone, v.Top.Mixed && keyDraft.TopZone == null, v.Can);
            bottom.Show(v.Travel.BottomDeadZone, v.Bottom.Mixed && keyDraft.BottomZone == null, v.Can);
            press.Show(Math.Max(KeyMatrix.MinRapid, v.Travel.Press), v.Press.Mixed && keyDraft.Press == null, live, v.Independent ? Loc.Press.Text : Loc.Sensitivity.Text);
            release.Show(Math.Max(KeyMatrix.MinRapid, v.Travel.Release), v.Release.Mixed && keyDraft.Release == null, live);
            release.View.Visibility = v.Independent ? Visibility.Visible : Visibility.Collapsed;
            rapid.Show(v.Rapid); rapid.Enabled = v.Can;
            split.Show(v.Independent); split.Enabled = live;
            chain.Show(v.Continuous); chain.Enabled = live;
            pointFoot.Show(v.PointProblem, v.PointDirty, v.CanPoint, v.Scope);
            zoneFoot.Show(v.ZoneProblem, v.ZoneDirty, v.Can, v.Scope);
            rapidFoot.Show(null, v.RapidDirty, v.Can, v.Scope);
        });
        binder.Bind(() => Travels(id)?.Why, why => blocked.Child = why == null ? null : Note(why, true));
        return Inspector(Group(Loc.Actuation.Text, T("0.10 – 3.50 mm", FCaption, Slate), point.View, pointFoot.View),
            Group(Loc.DeadZones.Text, T(Loc.SavedIn010MmSteps.Text, FCaption, Slate), V(2, top.View, bottom.View), zoneFoot.View),
            Group(Loc.DesktopRapidTrigger.Text, rapid.View, shared, V(2, press.View, release.View), SwitchRow(Loc.SeparatePressAndRelease.Text, null, split.View),
                SwitchRow(Loc.ContinuousRT.Text, Loc.AppliesToTheWholeKeyboard.Text, chain.View), rapidFoot.View),
            V(10, socd, blocked));
    }

    Element HardwareDetails(Device d) => Details("keyboard", Loc.HardwareProtocolDetails.Text, () =>
    {
        var details = d.Details.Select(item => item.Replace(Loc.RTBlockDisabled.Zh, Loc.GlobalRTBlockOffMasterSwitchApplies.Text, StringComparison.Ordinal)
            .Replace(Loc.RTBlockEnabled.Zh, Loc.GlobalRTBlockOn.Text, StringComparison.Ordinal)).ToArray();
        int split = (details.Length + 1) / 2;
        var (first, second) = (Lines(details[..split]), Lines(details[split..]));
        first.VerticalAlignment = second.VerticalAlignment = VerticalAlignment.Top;
        return Even(18, first, second);
    });
}
