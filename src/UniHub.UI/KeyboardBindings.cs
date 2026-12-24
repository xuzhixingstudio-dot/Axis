namespace UniHub.UI;

public sealed partial class MainWindow
{
    Element BindingPanel(Device d)
    {
        if (d.Find<KeyboardMatrix>() is not { Keys.IsEmpty: false } matrix) return Note(Loc.ReadAllKeysToEditMappings.Text, true);
        var key = matrix.Keys.FirstOrDefault(k => keySelection.Contains(k.KeyId));
        if (key == null) return Inspector(Wrap(Loc.SelectAKeyOnTheLeftTo.Text, FBody, Slate), RemapList(matrix));
        var groups = KeyMatrix.TargetGroups(matrix);
        string? why = Blocked(d, matrix.Id) ?? (fnLayer && !key.FnAssignable ? Loc.ThisFnMappingIsFixedByThe.Text :
            fnLayer && d.Find<ProfileSlot>()?.FnMode == false ? Loc.TurnOnFnModeInControlsFirst.Text :
            (fnLayer ? key.FnKey : key.NormalKey) == null ? Loc.ThisAdvancedMappingCannotBeEditedYet.Text : null);
        bool can = why == null && !reads.Busy(d.Id);
        ushort? stored = fnLayer ? key.FnKey : key.NormalKey, picked = targetDraft ?? stored;
        ushort? original = fnLayer ? firstKeys.GetValueOrDefault((d.Id, matrix.Profile))?.GetValueOrDefault(key.KeyId)?.FnKey : key.KeyId;
        void Layer(bool fn) { fnLayer = fn; targetDraft = null; Render(); }
        void Write(ushort target) { targetDraft = null; Put(d, new SetKeyBinding(key.KeyId, fnLayer, target)); }
        var binding = Group(KeyMatrix.Name(matrix, key), T(targetDraft == null ? Loc.Unchanged.Text : Loc.KeyboardBindingsPending.Text, FCaption, targetDraft == null ? Slate : Amber),
            Segmented([(Loc.BaseLayer.Text, !fnLayer, () => Layer(false)), (Loc.FnLayer.Text, fnLayer, () => Layer(true))]),
            Columns(10, (1, Tile(Loc.CurrentMapping.Text, KeyMatrix.TargetName(matrix, stored))), (0, Icon("\uE72A", 13, Slate)),
                (1, Tile(Loc.NewMapping.Text, targetDraft == null ? "—" : KeyMatrix.TargetName(matrix, targetDraft), targetDraft == null ? Slate : Ink))),
            Even(8, Btn(fnLayer ? Loc.RestoreInitialReading.Text : Loc.KeyboardBindingsReset.Text, () => Write(original!.Value), enabled: can && original != null && original != stored),
                Btn(Loc.ApplyMapping.Text, () => Write(targetDraft!.Value), P.Accent, P.OnAccent, enabled: can && targetDraft != null && targetDraft != stored)));
        if (why != null) binding.Children.Add(Note(why, true));
        else if (fnLayer) binding.Children.Add(Note(Loc.FnMappingsRevertToThisSessionS.Text));

        targetGroup = Math.Clamp(targetGroup, 0, groups.Length - 1);
        var all = groups.SelectMany(g => g.Items).ToArray();
        var target = Group(Loc.ChooseTarget.Text, null, Picker(all.Select(i => (i.Code, i.Name)).ToArray(), c => c == picked, c => { targetDraft = c; Render(); }, can, Loc.TargetKey.Text, Loc.AllTargets.Text),
            Segmented(groups.Select((g, i) => (g.Group.Length > 2 ? g.Group[..2] : g.Group, i == targetGroup, (Action)(() => { targetGroup = i; Render(); })))),
            OptionCells(targetGroup == 0 ? 7 : targetGroup == 1 ? 6 : 4, groups[targetGroup].Items.Select(i => (i.Name, i.Code == picked, (Action)(() => { targetDraft = i.Code; Render(); }))), can));
        return Inspector(binding, target, RemapList(matrix));
    }

    static Element RemapList(KeyboardMatrix matrix)
    {
        var changed = matrix.Keys.Where(k => k.NormalKey is { } n && n != k.KeyId).ToArray();
        var list = V(8, T(Loc.BaseKeysRemapped.Format(changed.Length), FSmall, Slate, true));
        foreach (var k in changed.Take(8))
            list.Children.Add(Pair(T(KeyMatrix.Name(matrix, k), FSmall), T("→  " + KeyMatrix.TargetName(matrix, k.NormalKey), FSmall, Slate)));
        if (changed.Length > 8) list.Children.Add(M(Loc.SeeMoreKeysInTheMatrix.Format(changed.Length - 8), P.Muted));
        return list;
    }

    // Body controls: touch strip, side lever and the switches that live on the case.
    Element PanelBench(Device d) => Sheet(Fresh(() => Now(d) is { } now && now.Find<KeyboardMatrix>() is { } matrix ? PanelSection(now, matrix) : new Border(), d.Id));
    Element PanelSection(Device d, KeyboardMatrix matrix)
    {
        var why = Blocked(d, matrix.Id);
        bool can = why == null && !reads.Busy(d.Id);
        Element Modes(string name, int count, int current, int mask, Action<int> select, Action<int, bool> enable) => V(12,
            Segmented(Enumerable.Range(0, count).Select(i => (Loc.KeyboardBindingsMode.Format(i + 1), i == current, (Action)(() => { if (i != current && (mask & 1 << i) != 0) select(i); }))), enabled: can),
            Cells(Math.Min(4, count), 10, Enumerable.Range(0, count).Select(i =>
            {
                bool on = (mask & 1 << i) != 0;
                return (Element)Inner(Pair(V(2, T(Loc.KeyboardBindingsMode.Format(i + 1), FSmall, Ink, true), T(i == current ? Loc.InUse.Text : on ? Loc.Available.Text : Loc.KeyboardBindingsDisabled.Text, FCaption, Slate)),
                    Switch(on, value => enable(i, value), can && KeyMatrix.CanToggle(mask, current, i), Loc.KeyboardBindingsModeLabel.Format(name, i + 1))), 12, 14);
            })));

        var bar = matrix.TouchBar;
        var touch = Top(V(16, Pair(Heading(Loc.TopTouchStrip.Text), why == null ? StatusLine(Loc.KeyboardBindingsMode.Format(bar.Mode + 1), Mint) : StatusLine(why, Amber)),
            TouchBarArt(bar.Mode, KeyMatrix.TouchModes(bar)),
            Modes(Loc.KeyboardBindingsTouchStrip.Text, KeyMatrix.TouchModes(bar), bar.Mode, bar.EnabledMask,
                i => Put(d, new SetTouchBar((byte)i)), (i, on) => Put(d, new SetTouchBar((byte)i, on))),
            Rule(), T(Loc.SwipeActions.Text, FBody, Ink, true)));
        if (matrix.Keys.IsEmpty) touch.Children.Add(Note(Loc.ReadAllKeysToEditSwipeActions.Text, true));
        else
        {
            var targets = KeyMatrix.TargetGroups(matrix).SelectMany(g => g.Items).Select(i => ((int)i.Code, i.Name)).ToArray();
            foreach (var gesture in new[] { Swipe.Forward, Swipe.Backward, Swipe.DoubleTap })
            {
                if (!bar.SwipeBindings.TryGetValue(gesture, out var code)) continue;
                var options = targets.Any(t => t.Item1 == code) ? targets : [(code, KeyMatrix.TargetName(matrix, code)), .. targets];
                touch.Children.Add(Titled(ConsoleLabels.Gesture(gesture), Picker(options, c => c == code,
                    c => Put(d, new SetTouchBar((byte)bar.Mode, Gesture: gesture, Target: (ushort)c)), can, ConsoleLabels.Gesture(gesture)), 92));
            }
        }
        touch.Children.Add(M(Loc.TheKeyboardReportsModeNumbersOnlyThe.Text, P.Muted));

        var side = matrix.SideLever;
        var lever = Top(V(16, Pair(Heading(Loc.SideLever.Text), StatusLine(Loc.KeyboardBindingsMode.Format(side.Mode + 1), why == null ? Mint : P.Muted)),
            Modes(Loc.Lever.Text, KeyMatrix.LeverModes(side), side.Mode, side.EnabledMask,
                i => Put(d, new SetSideLever((byte)i)), (i, on) => Put(d, new SetSideLever((byte)i, on)))));
        var fn = d.Find<MagneticControls>();
        var slot = d.Find<ProfileSlot>();
        var rows = V(14);
        if (fn != null && slot?.FnMode != null)
            rows.Children.Add(SwitchRow(Loc.FnMode.Text, Loc.TurningThisOffDisablesFnMappings.Text, fn.Fn, on => Put(d, new SetOnboard(OnboardField.Fn, on ? 1 : 0)), Blocked(d, fn.Id) == null && !reads.Busy(d.Id)));
        if (d.Find<OnboardProfile>() is { } profile)
            rows.Children.Add(Titled(Loc.OnboardProfile.Text, Segmented(Enumerable.Range(1, profile.Count).Select(i => ($"{i}", i == profile.Slot,
                (Action)(() => Put(d, new SetProfile(i))))), enabled: Blocked(d, profile.Id) == null)));
        else if (slot != null) rows.Children.Add(Pair(T(Loc.OnboardProfile.Text, FBody), T(Loc.Profile.Format(slot.Current, slot.Count) + Loc.HardwareSwitch.Text, FSmall, Slate)));
        if (d.Find<PollingRate>() is { } rate)
            rows.Children.Add(Titled(Loc.PollingRate.Text, rate.Options.Length < 2 || Blocked(d, rate.Id) != null ? T(Loc.HzReadOnly.Format(rate.Hz), FSmall, Slate) :
                Segmented(rate.Options.Select(hz => (hz >= 1000 ? $"{hz / 1000}K" : $"{hz}", hz == rate.Hz, (Action)(() => Put(d, new SetPollingRate(hz))))))));
        var body = Top(V(16, Pair(Heading(Loc.HardwareStatus.Text), M(Loc.KeyboardBindingsProfile.Format(matrix.Profile), Slate))));
        if (rows.Children.Count > 0) body.Children.Add(rows);
        body.Children.Add(Rule());
        body.Children.Add(Pair(V(2, T(Loc.KeyMatrix.Text, FBody, Ink, true), M(matrix.Keys.IsEmpty ? Loc.NotReadYet.Text : Loc.KeysEffects.Format(matrix.Keys.Length, matrix.Effects.Length), Slate)),
            Btn(Loc.SyncAllKeysAgain.Text, () => Sync(new RefreshKeyboardMatrix(), d.Id), enabled: can)));
        var view = V(18, Columns(18, (11, TopBox(touch)), (9, Top(V(18, Box(lever), Box(body))))));
        if (!d.Details.IsEmpty) view.Children.Add(HardwareDetails(d));
        return view;
    }

    // The strip on the case, split into its modes. The active one is lit.
    static Element TouchBarArt(int mode, int count) => Box(Even(4, Enumerable.Range(0, count).Select(i => (Element)new Border
    {
        Height = 6, CornerRadius = new(3), Background = B(i == mode ? Mint : P.GlassOff)
    }).ToArray()), P.Glass, 14, 12, P.GlassEdge);
}
