namespace UniHub.UI;

public sealed partial class MainWindow
{
    Element ButtonBench(Device d)
    {
        var id = d.Id;
        return Bench(Fresh(() => ButtonMap(Now(d) ?? d, Cap<PointerPro>(id)), id), Fresh(() => ButtonEditor(Now(d) ?? d, Cap<PointerPro>(id)), id));
    }

    Element ButtonMap(Device d, PointerPro? pro)
    {
        var buttons = pro?.Buttons ?? [];
        void Layer(bool shift) { shiftLayer = shift; bindingDraft = null; Render(); }
        void Pick(PointerButton b) { pointerButton = b; bindingDraft = null; Render(); }
        var layerKey = buttons.IsDefaultOrEmpty ? null : buttons.FirstOrDefault(b => !b.Shift && b.Action == ButtonAction.HyperShift);

        var map = Top(V(16, Heading(Loc.EightButtonMapping.Text, "INPUT"),
            Segmented([(Loc.PointerButtonsBaseLayer.Text, !shiftLayer, () => Layer(false)), (Loc.HyperShiftLayer.Text, shiftLayer, () => Layer(true))]),
            ButtonDiagram(pointerButton)));
        map.Children.Add(layerKey != null ? Note(Loc.HoldToUseLayerTwo.Format(ConsoleLabels.Button(layerKey.Button))) :
            ConsoleLabels.Buttons.Any(b => UiPolicy.Binding(pro, b, false) == null) ? Note(Loc.LayerUnread.Text) :
            Note(Loc.SetABaseButtonToTheHyperShift.Text, shiftLayer));

        if (d.OnboardMacroBank is { Capabilities.SupportsComboOnly: true } bank)
            map.Children.Add(Note(Loc.English ? bank.Capabilities.NotesEn : bank.Capabilities.NotesZh));
        var list = V(6);
        for (int i = 0; i < ConsoleLabels.Buttons.Length; i++)
        {
            var b = ConsoleLabels.Buttons[i];
            bool active = b == pointerButton;
            var stored = UiPolicy.Binding(pro, b, shiftLayer);
            var row = Btn(Columns(12, (0, Num($"{i + 1}", FSmall, active ? P.SelectedDetail : P.Muted)), (0, Wide(T(ConsoleLabels.Button(b), FBody, active ? P.OnSelected : Ink, true), 96)),
                (1, T(PointerTuning.Describe(stored), FSmall, active ? P.SelectedDetail : stored == null ? P.Muted : Slate))), () => Pick(b), height: 40, pad: 14);
            row.Choose(active);
            row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var summary = ConsoleLabels.Button(b) + " · " + PointerTuning.Describe(stored);
            NameOf(row, summary);
            ToolTipService.SetToolTip(row, summary);
            list.Children.Add(row);
        }

        return Box(Columns(28, (10, map), (11, Top(list))), pad: 20);
    }

    Element ButtonEditor(Device d, PointerPro? pro)
    {
        var current = UiPolicy.Binding(pro, pointerButton, shiftLayer);
        if (current == null)
            return Group(ConsoleLabels.Button(pointerButton), null, Note(Loc.UnreadButton.Text),
                Btn(Loc.SyncAgain.Text, () => Sync(new RefreshPointerPro(), d.Id), enabled: !reads.Busy(d.Id) && Blocked(d, CapabilityId.PointerPro) == null));
        var why = ProBlocked(d, pro, true);
        bool can = why == null;
        var draft = bindingDraft ?? current;
        void Edit(PointerBinding next) { bindingDraft = next; Render(); }
        var actions = Enum.GetValues<ButtonAction>().Where(a => !(shiftLayer && a == ButtonAction.HyperShift));
        var editor = Group(ConsoleLabels.Button(pointerButton), T(shiftLayer ? Loc.HyperShiftLayer.Text : Loc.PointerButtonsBaseLayer.Text, FCaption, Slate),
            Titled(Loc.ControlsCurrent.Text, Wrap(PointerTuning.Describe(current), FSmall, Ink)),
            OptionCells(2, actions.Select(a => (ConsoleLabels.Action(a), a == draft.Action, (Action)(() => Edit(new(pointerButton, shiftLayer, a,
                a == ButtonAction.DpiClutch ? 400 : PointerTuning.Choices(a) is { IsEmpty: false } c ? c[0].Code : 0, a == ButtonAction.DpiClutch ? 400 : 0))))), can));
        var choices = PointerTuning.Choices(draft.Action);
        if (!choices.IsEmpty)
        {
            var title = draft.Action == ButtonAction.Key ? Loc.MacroPrimary.Text : Loc.Action.Text;
            editor.Children.Add(Titled(title, Picker(choices.ToArray(), c => c == draft.Code,
                c => Edit(draft with { Code = c }), can, title)));
        }
        if (draft.Action == ButtonAction.Key)
        {
            editor.Children.Add(Wrap(Loc.ShortcutModifiers.Text, FBody, Ink));
            editor.Children.Add(OptionCells(2, PointerTuning.Modifiers().Select(m =>
                (m.Name, draft.Modifiers.HasFlag(m.Bit), (Action)(() => Edit(draft with { Modifiers = draft.Modifiers ^ m.Bit })))), can));
            editor.Children.Add(Wrap(PointerTuning.Describe(draft), FBody, Ink));
        }
        if (draft.Action == ButtonAction.DpiClutch)
        {
            var range = new Dpi([400], 0, new(100, 50000, 1));
            var (x, y) = (Field(draft.Code, range, can), Field(draft.Y, range, can));
            x.ValueChanged += (_, e) => { if (double.IsInteger(e.NewValue)) Edit(draft with { Code = (int)e.NewValue }); };
            y.ValueChanged += (_, e) => { if (double.IsInteger(e.NewValue)) Edit(draft with { Y = (int)e.NewValue }); };
            editor.Children.Add(Titled(Loc.DPIWhileHeld.Text, Columns(8, (0, M("X", Slate)), (1, x), (0, M("Y", Slate)), (1, y))));
        }
        var problem = bindingDraft == null ? null : PointerTuning.CheckBinding(draft, pro);
        editor.Children.Add(Pair(why != null ? Note(why, !UiPolicy.SleepingPointer(d)) : problem != null ? Note(problem, true) : new Border(),
            H(8, Btn(Loc.Restore.Text, () => { bindingDraft = null; Render(); }, enabled: bindingDraft != null),
                Btn(Loc.ApplyMapping.Text, () => { bindingDraft = null; Put(d, new SetPointerButton(draft)); }, P.Accent, P.OnAccent,
                    enabled: can && bindingDraft != null && problem == null && draft != current))));
        editor.Children.Add(EvidenceNote(pro, shiftLayer ? "HyperShift" : "Buttons"));
        return editor;
    }

    static TextBlock Wide(TextBlock text, double width) { text.Width = width; return text; }

    // Top view and underside, numbered like the list. The selected control is lit.
    static Element ButtonDiagram(PointerButton selected)
    {
        var c = new Canvas { Width = 340, Height = 300 };
        void Body(double x) => Drop(c, Slab(136, 250, P.Shell, 66, P.ShellEdge), x, 18);
        Body(20);
        Body(192);
        c.Children.Add(Segment(88, 20, 88, 118, P.ShellEdge, 1.5));
        c.Children.Add(Segment(24, 120, 152, 120, P.ShellEdge, 1.5));
        Drop(c, Slab(12, 44, P.ShellPart, 6, P.ShellEdge), 82, 48);
        Drop(c, Slab(6, 34, P.ShellSeam, 3), 18, 126);
        Drop(c, Slab(6, 34, P.ShellSeam, 3), 18, 166);
        Drop(c, Slab(84, 14, P.ShellFoot, 7), 218, 34);
        Drop(c, Slab(84, 14, P.ShellFoot, 7), 218, 238);
        Drop(c, Disc(34, B(P.ShellWell)), 243, 126);
        Drop(c, Slab(20, 10, P.ShellPart, 5, P.ShellEdge), 250, 84);
        void Mark(PointerButton b, double x, double y)
        {
            bool on = b == selected;
            var dot = Slab(24, 24, on ? Pine : P.ShellPart, 12, on ? Pine : P.ShellPartEdge);
            var n = T($"{ConsoleLabels.Buttons.IndexOf(b) + 1}", FCaption, on ? ThemePalette.White : Ink, true, true);
            n.HorizontalAlignment = HorizontalAlignment.Center;
            dot.Child = n;
            Drop(c, dot, x, y);
        }
        Mark(PointerButton.Left, 44, 66);
        Mark(PointerButton.Right, 108, 66);
        Mark(PointerButton.WheelUp, 76, 26);
        Mark(PointerButton.Middle, 76, 58);
        Mark(PointerButton.WheelDown, 76, 90);
        Mark(PointerButton.Forward, 0, 131);
        Mark(PointerButton.Back, 0, 171);
        Mark(PointerButton.BottomDpi, 248, 77);
        foreach (var (x, text) in new[] { (20d, Loc.Top.Text), (192d, Loc.Bottom.Text) })
        {
            var label = T(text, FCaption, Slate);
            label.Width = 136; label.TextAlignment = TextAlignment.Center;
            Drop(c, label, x, 276);
        }
        return Fit(c, 300);
    }

    Element ReceiverBench(Device d) => Sheet(Fresh(() => ReceiverSection(Now(d) ?? d, Cap<PointerPro>(d.Id)), d.Id));
    Element ReceiverSection(Device d, PointerPro? pro)
    {
        bool Can(Capability? c) => c != null && Blocked(d, c.Id) == null;
        var link = Top(V(14, Pair(Heading(Loc.Receiver.Text, "INPUT"), StatusLine(UiPolicy.SleepingPointer(d) ? Loc.ReceiverSleeping.Text : pro?.WirelessConnected switch { true => Loc.WirelessConnected.Text, false => Loc.Disconnected.Text, _ => Loc.Pending.Text }, !UiPolicy.SleepingPointer(d) && pro?.WirelessConnected == true ? Mint : P.Muted)),
            Even(12, Tile(Loc.ReceiverFirmware.Text, pro?.ReceiverFirmware ?? Loc.Pending.Text), Tile(Loc.PointerButtonsSignalQuality.Text, ConsoleLabels.Quality(pro?.Quality)),
                Tile(Loc.MouseFirmware.Text, d.Find<FirmwareHealth>()?.Version ?? Loc.Pending.Text), Tile(Loc.DesktopBattery.Text, d.Find<Battery>() is { } b ? b.Percent + "%" + (b.Charging ? Loc.DesktopCharging.Text : "") : Loc.Pending.Text)),
            M(Loc.FirmwareVersionsAreReadOnlyNoUpgrades.Text, P.Muted)));

        var leds = Top(V(16, Pair(Heading(Loc.DesktopReceiverLEDs.Text), d.Find<ReceiverIndicators>() is { } r ? StatusOf(d, r.Id) : StatusLine(Loc.Pending.Text, P.Muted))));
        if (d.Find<ReceiverIndicators>() is { } lights) leds.Children.Add(ReceiverLight(d, lights));
        else { leds.Children.Add(ReceiverLeds([null, null, null])); leds.Children.Add(Note(UiPolicy.Pending(d) ?? Loc.ReadbackUnavailable.Text)); }

        var power = Top(V(16, Heading(Loc.SleepAndPower.Text, "POWER")));
        if (d.Find<PowerManagement>() is { } pm)
        {
            power.Children.Add(Level(Loc.AutoSleep.Text, pm.SleepMinutes, 1, 15, Can(pm), n => Put(d, new SetPowerManagement(n, pm.LowPowerPercent)), n => Loc.Min.Format(n), nameWidth: 84));
            power.Children.Add(Level(Loc.PointerButtonsLowBattery.Text, pm.LowPowerPercent, 5, 100, Can(pm), n => Put(d, new SetPowerManagement(pm.SleepMinutes, n)), n => $"{n}%", nameWidth: 84));
        }
        else
        {
            var (sleep, low) = (d.Find<PointerPower>(), d.Find<LowBattery>());
            power.Children.Add(Level(Loc.AutoSleep.Text, sleep?.SleepMinutes, 1, 15, Can(sleep), n => Put(d, new SetSleep(n)), n => Loc.Min.Format(n), nameWidth: 84));
            power.Children.Add(Level(Loc.PointerButtonsLowBattery.Text, low?.Percent, 5, 100, Can(low), n => Put(d, new SetLowBattery(n)), n => $"{n}%", nameWidth: 84));
            if (sleep == null || low == null) power.Children.Add(Note(UiPolicy.Pending(d) ?? Loc.ReadbackUnavailable.Text));
        }

        var proof = Top(V(12, Pair(Heading(Loc.CapabilityEvidence.Text), M(Loc.UnverifiedSettingsCannotBeWritten.Text, P.Muted))));
        foreach (var (key, name) in new[] { ("Indicators", Loc.DesktopReceiverLEDs.Text), ("Sleep", Loc.AutoSleep.Text), ("LowPowerThreshold", Loc.PointerButtonsLowBattery.Text), ("LowPowerRate", Loc.LowBatteryPolling.Text),
            ("FrameSync", Loc.FrameSync.Text), ("Pairing", Loc.ReceiverPairing.Text), ("ProfileSwitch", Loc.OnboardProfileSwitch.Text) })
        {
            var (text, usable) = ConsoleLabels.Evidence(pro?.Evidence.GetValueOrDefault(key));
            proof.Children.Add(Pair(T(name, FBody, usable ? Ink : Slate), StatusLine(text, usable ? Mint : P.Muted)));
        }
        var view = V(18, Columns(18, (11, Top(V(18, Box(link), Box(leds)))), (9, Top(V(18, Box(power), Box(proof))))));
        if (!d.Details.IsEmpty) view.Children.Add(Details("pointer-raw", Loc.TechnicalDetails.Text, () => Lines(d.Details)));
        return view;
    }
}
