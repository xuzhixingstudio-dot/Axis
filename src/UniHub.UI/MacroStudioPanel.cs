using Microsoft.UI.Xaml.Input;
using Windows.Storage;
using Windows.Storage.Pickers;
using Kind = UniHub.Shared.OnboardMacroStepKind;

namespace UniHub.UI;

public sealed partial class MainWindow
{
    readonly Dictionary<string, int> macroSelection = [];
    readonly Dictionary<(string Id, int Index), (MacroDraft Original, MacroDraft Edit)> macroDrafts = [];

    static OnboardMacroBank? MacroBank(Device d) =>
        d.Category is DeviceCategory.Keyboard or DeviceCategory.Pointer &&
        d.OnboardMacroBank is { Capabilities.Available: true, Slots.IsDefaultOrEmpty: false } bank &&
        bank.DeviceId == d.Id && bank.ReadOnlyReason != nameof(SetPointerButton) ? bank : null;

    Element MacroStudioPanel(Device device, OnboardMacroBank bank)
    {
        var caps = bank.Capabilities;
        var id = device.Id;
        var slots = V(6);
        var editor = new Border();
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var current = bank.Slots.FirstOrDefault(s => s.SlotIndex == macroSelection.GetValueOrDefault(id)) ?? bank.Slots[0];
        bool writable = !ReadOnly && device.Connected && device.Handle == HandleState.Acquired && bank.ReadOnlyReason == null;

        void Select(OnboardMacroSlot slot, bool clear = false)
        {
            current = slot;
            macroSelection[id] = slot.SlotIndex;
            var key = (id, slot.SlotIndex);
            var original = new MacroDraft(slot.Steps, slot.RepeatMode);
            var saved = macroDrafts.GetValueOrDefault(key, (Original: original, Edit: original));
            bool stale = !saved.Original.Steps.SequenceEqual(original.Steps) || saved.Original.RepeatMode != original.RepeatMode;
            var draft = clear ? original with { Steps = [] } : saved.Edit;
            if (clear) { saved.Original = original; stale = false; }
            var timeline = V(6);
            var title = T("", FBody, Ink, true);
            var dirty = M("", P.Tone);
            bool delayAllowed = caps.SupportedStepKinds.Contains(Kind.DelayMs) && !caps.SupportsComboOnly;
            bool tap = caps.SupportedStepKinds.Contains(Kind.KeyTap);
            bool press = caps.SupportedStepKinds.Contains(Kind.KeyDown) && caps.SupportedStepKinds.Contains(Kind.KeyUp);
            int limit = Math.Min(128, caps.MaxStepsPerSlot);
            bool Valid() => caps.Accepts(slot.SlotIndex, draft.Steps, draft.RepeatMode);
            void Edit(MacroDraft next)
            {
                if (next.Steps.Length > caps.MaxStepsPerSlot && next.Steps.Length > draft.Steps.Length)
                { Notify(Loc.MacroInvalid.Text, true); return; }
                draft = next;
                if (draft.RepeatMode == original.RepeatMode && draft.Steps.SequenceEqual(original.Steps))
                    macroDrafts.Remove(key);
                else macroDrafts[key] = (saved.Original, draft);
                dirty.Text = macroDrafts.ContainsKey(key) ? Loc.MacroDirty.Text : "";
                title.Text = Loc.MacroSteps.Format(draft.Steps.Length, caps.MaxStepsPerSlot);
                timeline.Children.Clear();
                if (draft.Steps.IsEmpty)
                    timeline.Children.Add(Note((caps.SupportsComboOnly ? Loc.MacroEmptyCombo : Loc.MacroEmpty).Text));
                for (int i = 0; i < draft.Steps.Length; i++) timeline.Children.Add(Row(i));
            }
            void Change(ImmutableArray<OnboardMacroStep> steps) => Edit(draft with { Steps = steps });

            Element Row(int index)
            {
                var step = draft.Steps[index];
                void Move(int to) => Change(draft.Steps.RemoveAt(index).Insert(to, step));
                string label = step.Text ?? (step.MouseButton > 0 ? Loc.MacroPointer.Format(step.MouseButton) :
                    MacroDraft.Label(step.HidUsage));
                Element value = step.Kind == Kind.DelayMs
                    ? DelayField(step.DelayMs, ms =>
                    {
                        if (ms != step.DelayMs) Change(draft.Steps.SetItem(index, step with { DelayMs = ms }));
                    }) : T(label, FBody, Ink, true);
                var tools = H(5,
                    Nudge("\uE70E", () => Move(index - 1), index > 0, Loc.MacroUp.Text),
                    Nudge("\uE70D", () => Move(index + 1), index < draft.Steps.Length - 1, Loc.MacroDown.Text),
                    Nudge("\uE74D", () => Change(draft.Steps.RemoveAt(index)), true, Loc.Delete.Text));
                return Columns(12, (0, Num($"{index + 1:00}", FSmall, Slate)), (1, M(Loc.MacroAction(step.Kind))),
                    (3, value), (0, tools));
            }

            var repeat = Picker(caps.SupportedRepeatModes.Select(m => (m, Loc.MacroMode(m))).ToArray(),
                m => m == draft.RepeatMode, m => Edit(draft with { RepeatMode = m }), true, Loc.MacroRepeat.Text);
            var info = Top(V(10, Pair(T(Loc.MacroSlot.Format(slot.SlotIndex + 1, slot.Name), FTitle, Ink, true), dirty),
                Pair(T(Loc.MacroRepeat.Text), repeat)));
            if (stale) info.Children.Add(Note(Loc.MacroChanged.Text, true));
            if (!writable) info.Children.Add(Note(!device.Connected ? Loc.FocusOffline.Text :
                device.Handle != HandleState.Acquired ? Loc.ReleasedOrUnderMaintenance.Text :
                bank.ReadOnlyReason == "ReadbackMismatch" ? Loc.MacroMismatch.Text : Loc.ReadOnlyMode.Text, true));

            ushort primary = 4;
            var main = Picker(MacroDraft.Keys.Where(k => k.Usage < 224).Select(k => (k.Usage, k.Caption)).ToArray(),
                k => k == primary, k => primary = k, true, Loc.MacroPrimary.Text);
            var modifiers = new SortedSet<ushort>();
            Element Modifier(ushort usage)
            {
                var check = new CheckBox { Content = MacroDraft.Label(usage), MinWidth = 68, IsEnabled = press,
                    Foreground = B(Ink), RequestedTheme = WindowTheme.Requested };
                check.Checked += (_, _) => modifiers.Add(usage);
                check.Unchecked += (_, _) => modifiers.Remove(usage);
                return check;
            }
            if (!caps.SupportsComboOnly && caps.SupportedStepKinds.Contains(Kind.Text))
            {
                var text = Entry(Loc.MacroText.Text, "", Math.Clamp(caps.MaxTotalBytes, 1, 65535));
                info.Children.Add(Pair(text, Btn(Loc.MacroAddText.Text, () =>
                {
                    if (text.Text.Length == 0) return;
                    Change(draft.Steps.Add(new(Kind.Text, Text: text.Text)));
                })));
            }
            if (tap)
            {
                info.Children.Add(Rule());
                info.Children.Add(Pair(T(Loc.MacroCombo.Text, FBody, Ink, true), H(10, Modifier(224), Modifier(225), Modifier(226), Modifier(227))));
                void AddCombo()
                {
                    var chord = MacroDraft.Combo(modifiers, primary);
                    Change(caps.SupportsComboOnly ? chord : draft.Steps.AddRange(chord));
                }
                var buttons = H(8, Btn((caps.SupportsComboOnly ? Loc.MacroSetCombo : Loc.MacroAddCombo).Text, AddCombo));
                if (!caps.SupportsComboOnly) buttons.Children.Add(Btn(Loc.MacroAddKey.Text,
                    () => Change(draft.Steps.Add(MacroDraft.KeyStep(Kind.KeyTap, primary)))));
                info.Children.Add(Pair(main, buttons));
            }
            if (!caps.SupportsComboOnly && (press || delayAllowed))
            {
                int fixedMs = 100;
                int timing = delayAllowed ? 1 : 0;
                var controls = H(8);
                if (delayAllowed)
                {
                    controls.Children.Add(Picker<int>([(0, Loc.MacroNone.Text), (1, Loc.MacroReal.Text), (2, Loc.MacroFixed.Text)],
                        value => value == timing, value => timing = value, true, Loc.MacroWait.Text));
                    controls.Children.Add(DelayField(fixedMs, ms => fixedMs = ms));
                    controls.Children.Add(Btn(Loc.MacroAddDelay.Text,
                        () => Change(draft.Steps.Add(new(Kind.DelayMs, DelayMs: fixedMs)))));
                }
                if (press)
                {
                    MacroCapture? capture = null;
                    var caption = T(Loc.MacroStart.Text, FSmall, P.OnAccent, true);
                    var record = Btn(caption, () => { }, P.Accent, P.OnAccent);
                    bool Active() => !closed && page == "focus" && focus == id && current == slot &&
                        record.IsLoaded && record.FocusState != FocusState.Unfocused && GetForegroundWindow() == hwnd;
                    void Stop()
                    {
                        if (capture is not { } recording) return;
                        capture = null;
                        caption.Text = Loc.MacroStart.Text;
                        var finished = recording.Finished;
                        if (finished.Length != recording.Count && !closed) Notify(Loc.MacroDropped.Text);
                        if (!finished.IsEmpty) Change(draft.Steps.AddRange(finished));
                    }
                    record.Click += (_, _) =>
                    {
                        if (capture != null) { Stop(); return; }
                        if (!record.Focus(FocusState.Programmatic) || !Active()) return;
                        int remaining = limit - draft.Steps.Length;
                        if (remaining < (timing == 0 ? 2 : 3)) { Notify(Loc.MacroLimit.Text); return; }
                        capture = new(remaining, timing switch { 0 => 0, 1 => null, _ => fixedMs });
                        caption.Text = Loc.MacroStop.Format(0);
                    };
                    void OnKey(KeyRoutedEventArgs e, bool down)
                    {
                        if (capture == null) return;
                        if (!Active()) { Stop(); return; }
                        e.Handled = true;
                        ushort usage = MacroDraft.Usage((int)e.OriginalKey, e.KeyStatus.IsExtendedKey, e.KeyStatus.ScanCode);
                        if (usage == 0) { Stop(); Notify(Loc.MacroUnsupported.Text); return; }
                        if (!capture.Append(usage, down, Environment.TickCount64))
                        { Stop(); Notify(Loc.MacroLimit.Text); return; }
                        caption.Text = Loc.MacroStop.Format(capture.Count);
                    }
                    record.PreviewKeyDown += (_, e) => OnKey(e, true);
                    record.PreviewKeyUp += (_, e) => OnKey(e, false);
                    record.LostFocus += (_, _) => Stop();
                    void Activation(object sender, WindowActivatedEventArgs e)
                    {
                        if (e.WindowActivationState == WindowActivationState.Deactivated) Stop();
                    }
                    record.Loaded += (_, _) => Activated += Activation;
                    record.Unloaded += (_, _) => { Activated -= Activation; Stop(); };
                    info.Children.Add(Pair(record, controls));
                    info.Children.Add(Wrap(Loc.MacroHint.Format(limit), FCaption));
                }
                else info.Children.Add(controls);
            }
            Edit(draft);
            var files = H(8, Btn(Loc.MacroImport.Text, async () =>
            {
                try
                {
                    var picker = new FileOpenPicker();
                    WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
                    picker.FileTypeFilter.Add(".json");
                    if (await picker.PickSingleFileAsync() is not { } file) return;
                    if ((await file.GetBasicPropertiesAsync()).Size > 1024 * 1024) throw new InvalidDataException();
                    var loaded = MacroDraft.Import(await FileIO.ReadTextAsync(file), caps, slot.SlotIndex);
                    if (closed || !info.IsLoaded || current != slot) return;
                    Edit(loaded);
                    Select(slot);
                }
                catch (Exception) { Notify(Loc.MacroFileError.Text, true); }
            }), Btn(Loc.MacroExport.Text, async () =>
            {
                try
                {
                    if (!Valid()) { Notify(Loc.MacroInvalid.Text, true); return; }
                    var json = draft.Export();
                    var picker = new FileSavePicker { SuggestedFileName = $"{Loc.ProductName.Text}-M{slot.SlotIndex:00}" };
                    WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
                    picker.FileTypeChoices.Add("JSON", new List<string> { ".json" });
                    if (await picker.PickSaveFileAsync() is { } file) await FileIO.WriteTextAsync(file, json);
                }
                catch (Exception) { Notify(Loc.MacroFileError.Text, true); }
            }));
            var save = Btn(Loc.MacroSave.Text, async () =>
            {
                if (!Valid()) { Notify(Loc.MacroInvalid.Text, true); return; }
                var pending = draft;
                if (!await Confirm(Loc.MacroTitle.Text, Loc.MacroConfirm.Format(device.Model, slot.SlotIndex + 1, pending.Steps.Length),
                    Loc.MacroSave.Text) || closed || !info.IsLoaded || pending != draft) return;
                Post(id, $"macro:{slot.SlotIndex}", async () =>
                {
                    if (ReadOnly || Now(device) is not { Connected: true, Handle: HandleState.Acquired,
                        OnboardMacroBank: { ReadOnlyReason: null } live } || live.LastSyncedUtc != bank.LastSyncedUtc)
                    { Notify(Loc.MacroFailed.Text, true); return; }
                    var command = new WriteMacroSlot(id, slot.SlotIndex, pending.Steps, pending.RepeatMode, bank.LastSyncedUtc, true);
                    var reply = await hub.ExecuteAsync(command);
                    if (closed) return;
                    state = reply.State;
                    if (reply.Success && macroDrafts.TryGetValue(key, out var entry) && entry.Edit == pending)
                        macroDrafts.Remove(key);
                    Notify((reply.Outcome switch
                    {
                        Outcome.Applied => Loc.MacroVerified, Outcome.ReadbackMismatch => Loc.MacroMismatch,
                        Outcome.Invalid => Loc.MacroInvalid, _ => Loc.MacroFailed
                    }).Text, !reply.Success);
                });
            }, P.Accent, P.OnAccent, 40, enabled: writable && !stale);
            info.Children.Add(Rule());
            info.Children.Add(Pair(title, files));
            info.Children.Add(timeline);
            var footer = Even(10, Btn(Loc.MacroRestore.Text, () => { macroDrafts.Remove(key); Select(slot); }, height: 40), save);
            editor.Child = Box(WithFooter(Sheet(info), footer));
            slots.Children.Clear();
            foreach (var item in bank.Slots)
            {
                var targets = item.AssignedTargets.IsDefaultOrEmpty ? Loc.MacroUnbound.Text : string.Join(" · ", item.AssignedTargets);
                var label = Loc.MacroSlot.Format(item.SlotIndex + 1, item.Name);
                var size = Loc.MacroSize(item.Steps.Length, item.EstimatedBytes);
                var select = Btn(V(1, T(label, FBody, Ink, true), Columns(8, (0, M(size)), (1, M(targets, P.Tone)))),
                    () => Select(item), item == slot ? P.KeySelected : Inset, height: 50, pad: 12, tile: true);
                select.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                NameOf(select, $"{label} · {size} · {targets}");
                ToolTipService.SetToolTip(select, targets);
                slots.Children.Add(Pair(select, Btn(Loc.MacroClear.Text, () => Select(item, true), CardFill, Slate, 28, pad: 8), 2));
            }
        }
        Select(current);
        Element Capacity(string label, int value, int total) => V(6, M(label, Ink),
            new ProgressBar { Maximum = Math.Max(1, total), Value = value, Foreground = B(P.HeroMark), Background = B(P.Track) });
        int used = bank.Slots.Count(s => !s.IsEmpty);
        var header = Box(Columns(22, (1.6, V(5, T(Loc.MacroTitle.Text, FTitle, Ink, true), StatusLine(Loc.MacroSafety.Text, P.HeroMark))),
            (1, Capacity(Loc.MacroStorage.Format(bank.UsedBytes, caps.MaxTotalBytes), bank.UsedBytes, caps.MaxTotalBytes)),
            (1, Capacity(Loc.MacroSlots.Format(used, caps.MaxSlots), used, caps.MaxSlots))));
        var sync = Btn(Loc.SyncAgain.Text, () => Post(id, "macro-sync", async () =>
        {
            var result = await hub.ExecuteAsync(new PullMacros(id));
            if (closed) return;
            state = result.State;
            Notify(result.Success ? Loc.Synced.Text : Loc.ReadFailed.Text, !result.Success);
        }), enabled: !ReadOnly && device.Connected && device.Handle == HandleState.Acquired);
        var side = V(10, Wrap(Loc.English ? caps.NotesEn : caps.NotesZh, FCaption), sync, slots);
        var body = Columns(14, (1, Box(Sheet(side))), (2.35, editor));
        var grid = new Grid { RowSpacing = 12 };
        grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        Grid.SetRow(body, 1);
        grid.Children.Add(header);
        grid.Children.Add(body);
        return grid;
    }

    static Element DelayField(int value, Action<int> commit)
    {
        var input = new NumberBox { Minimum = 1, Maximum = 60000, Value = value, Width = 90,
            RequestedTheme = WindowTheme.Requested, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden };
        NameOf(input, Loc.MacroDelay.Text);
        input.ValueChanged += (_, e) =>
        {
            if (double.IsNaN(e.NewValue)) { input.Value = e.OldValue; return; }
            int ms = (int)Math.Round(e.NewValue);
            if (ms != e.NewValue) input.Value = ms;
            else commit(ms);
        };
        return H(6, input, M("ms"));
    }
}
