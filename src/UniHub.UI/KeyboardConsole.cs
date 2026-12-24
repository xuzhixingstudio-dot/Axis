using Windows.UI.Core;

namespace UniHub.UI;

/// <summary>One key cap. It is created once per layout and only repaints the parts that changed.</summary>
internal sealed class KeyCap
{
    readonly TextBlock name, value;
    readonly Border point, rapid, remap, gloss;
    (string Name, string? Reading, KeyMarks Marks, bool Selected, string Tip)? shown;
    public KitButton View { get; }

    public KeyCap(Action click)
    {
        name = T("", FSmall, Ink, true);
        value = T("", FCaption, Slate);
        value.VerticalAlignment = VerticalAlignment.Bottom;
        value.HorizontalAlignment = HorizontalAlignment.Left;
        value.Margin = new(6, 0, 2, 4);
        (point, rapid, remap) = (Point(), Rapid(), Remap());
        void Pin(Border mark, HorizontalAlignment x, VerticalAlignment y, Thickness margin) => (mark.HorizontalAlignment, mark.VerticalAlignment, mark.Margin) = (x, y, margin);
        Pin(point, HorizontalAlignment.Right, VerticalAlignment.Top, new(0, 6, 6, 0));
        Pin(rapid, HorizontalAlignment.Center, VerticalAlignment.Bottom, new(0, 0, 0, 1));
        Pin(remap, HorizontalAlignment.Right, VerticalAlignment.Bottom, new(0, 0, 6, 7));
        // A dished top: light that fades towards the middle, and a slightly deeper front lip.
        gloss = new Border { Margin = new(1, 1, 1, 3), CornerRadius = new(6), Background = Fade(P.KeyCapGloss, P.KeyCapFoot), IsHitTestVisible = false };
        var face = new Grid();
        foreach (var part in new Element[] { gloss, name, value, point, rapid, remap }) face.Children.Add(part);
        View = Btn(face, click, Face, height: 45, pad: 0, tile: true);
        View.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        View.VerticalContentAlignment = VerticalAlignment.Stretch;
        View.CornerRadius = new(8);
        View.BorderThickness = new(1, 1, 1, 2);
    }
    static string Face => P.KeyCapFace;

    public void Show(string label, string? reading, KeyMarks marks, bool selected, string title, string tip)
    {
        if (shown == (label, reading, marks, selected, tip)) return;
        shown = (label, reading, marks, selected, tip);
        name.Text = label;
        name.FontSize = label.Length >= 6 ? FCaption : FSmall;
        name.Foreground = B(selected ? P.OnKeySelected : Ink);
        name.VerticalAlignment = reading == null ? VerticalAlignment.Center : VerticalAlignment.Top;
        name.HorizontalAlignment = reading == null ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        name.Margin = reading == null ? new(3, 0, 3, 0) : new(label.Length >= 6 ? 3 : 6, 3, 0, 0);
        value.Text = reading ?? "";
        value.Foreground = B(selected ? P.SelectedDetail : Slate);
        static Visibility On(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
        (point.Visibility, rapid.Visibility, remap.Visibility) = (On(marks.OwnActuation), On(marks.Rapid), On(marks.Remapped));
        View.Fill = selected ? P.KeySelected : Face;
        gloss.Visibility = On(!selected);
        View.BorderBrush = Rim(selected ? P.KeySelectedEdge : P.KeyCapEdge);
        ToolTipService.SetToolTip(View, tip);
        NameOf(View, title + (selected ? Loc.KeyboardConsoleSelected.Text : ""));
    }

    public static Border Point() => Dot(Mint, 6);
    public static Border Rapid() => new() { Width = 14, Height = 2, CornerRadius = new(1), Background = B(Mint) };
    public static Border Remap() => new() { Width = 7, Height = 7, CornerRadius = new(4), BorderThickness = new(1.5), BorderBrush = Rim(Mint) };
}

// Magnetic keyboard workbench: the deck and the travel instrument on the left, travel or bindings in the inspector.
public sealed partial class MainWindow
{
    sealed record KeyDraft(decimal? Point = null, decimal? TopZone = null, decimal? BottomZone = null, bool? Rapid = null, bool? Continuous = null,
        bool? Independent = null, decimal? Press = null, decimal? Release = null);
    KeyDraft keyDraft = new();
    bool fnLayer, mapping;
    int targetGroup;
    ushort? targetDraft;
    // First complete reading of each onboard profile in this session. The only honest source for "restore" on the Fn layer.
    readonly Dictionary<(string Device, int Profile), ImmutableDictionary<ushort, MatrixKey>> firstKeys = [];

    static string Mm(decimal mm) => $"{mm:F2} mm";

    void ClearDrafts()
    {
        keyDraft = new();
        keySelection = [];
        targetDraft = null;
        ClearPointerDrafts();
        ClearAudioDrafts();
        deckKey = 0;
        (memoryModule, memoryColor, memorySpeed) = (null, null, null);
    }
    // A tab inside a page keeps the selection but drops what was typed and never applied.
    void ClearSection()
    {
        keyDraft = new();
        targetDraft = null;
        ClearPointerDrafts();
    }
    void SelectKeys(ImmutableHashSet<ushort> keys)
    {
        keySelection = keys;
        keyDraft = new();
        targetDraft = null;
        Render();
    }

    Button ResyncKeys(Device d, bool primary = false) => Btn(primary ? Loc.ReadAllKeys.Text : Loc.SyncAgain.Text, () => Sync(new RefreshKeyboardMatrix(), d.Id),
        primary ? P.Accent : Inset, primary ? P.OnAccent : Ink, enabled: !reads.Busy(d.Id) && Blocked(d, CapabilityId.KeyboardMatrix) == null);

    Element Unread(Device d) => Fresh(() => Box(V(14, T(Loc.NoKeyDataYet.Text, FTitle, Ink, true),
        Wrap(Loc.ReadTheFullKeyMatrixOnceTo.Text, FBody, Slate),
        Blocked(Now(d) ?? d, CapabilityId.KeyboardMatrix) is { } why ? Note(why, true) : H(0, ResyncKeys(Now(d) ?? d, true)))), d.Id);

    Element TravelBench(Device d)
    {
        var id = d.Id;
        return Area(() => Cap<KeyboardMatrix>(id) is { Keys.IsEmpty: false } m ? string.Join("|", m.Keys.Select(k => $"{k.KeyId},{k.Row},{k.XUnits},{k.WidthUnits},{k.Label}")) : "", () =>
        {
            if (Cap<KeyboardMatrix>(id) is not { } matrix) return new Border();
            // Global travel stays adjustable without the per-key reading, so only the deck is replaced by an explanation.
            var stage = V(12, matrix.Keys.IsEmpty ? Unread(d) : DeckCard(d, matrix));
            if (Travels(id) != null) stage.Children.Add(TravelInstrument(d));
            if (d.OnboardMacroBank is { Capabilities.Available: false } bank)
                stage.Children.Add(Note(Loc.English ? bank.Capabilities.NotesEn : bank.Capabilities.NotesZh));
            var tabs = new Segments([SegmentLabel(Loc.Travel.Text), SegmentLabel(Loc.KeyMapping.Text)], mapping ? 1 : 0, i =>
            {
                mapping = i == 1;
                // One key at a time for bindings. Coming from a wider selection, keep its first key.
                if (mapping && keySelection.Count > 1 && Cap<KeyboardMatrix>(id) is { } m) SelectKeys([KeyMatrix.Targets(m, keySelection)[0].KeyId]);
                else { ClearSection(); Render(); }
            });
            var body = Area(() => mapping, () => mapping ? Fresh(() => BindingPanel(Now(d) ?? d), id) : TravelPanel(d));
            return Bench(stage, Top(V(16, tabs.View, body)));
        });
    }

    // Selection line and the caps. Real key geometry, sizes follow the available width.
    Element DeckCard(Device d, KeyboardMatrix layout)
    {
        var id = d.Id;
        const double gap = 5, lift = 8;
        double units = (double)layout.Keys.Max(k => k.XUnits + k.WidthUnits);
        int rows = layout.Keys.Max(k => k.Row) + 1;
        var canvas = new Canvas { Height = rows * 50 + lift };
        var caps = new List<(MatrixKey Key, KeyCap Cap)>();
        foreach (var key in layout.Keys)
        {
            var keyId = key.KeyId;
            var cap = new KeyCap(() =>
            {
                bool extend = !mapping && Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down);
                SelectKeys(KeyMatrix.Click(keySelection, keyId, extend));
            });
            caps.Add((key, cap));
            canvas.Children.Add(cap.View);
        }
        double arranged = 0;
        canvas.SizeChanged += (_, e) =>
        {
            double w = e.NewSize.Width;
            if (w <= 0 || Math.Abs(w - arranged) < .5) return;
            arranged = w;
            double u = Math.Min(54, (w + gap) / units), left = Math.Max(0, (w - units * u + gap) / 2);
            // Leave the travel instrument fully visible at the default 900 DIP client height.
            double pitch = Math.Min(u, 49);
            foreach (var (key, cap) in caps)
            {
                Canvas.SetLeft(cap.View, left + (double)key.XUnits * u);
                Canvas.SetTop(cap.View, key.Row * pitch + (key.Row > 0 ? lift : 0));
                cap.View.Width = (double)key.WidthUnits * u - gap;
                cap.View.Height = pitch - gap;
            }
            canvas.Height = rows * pitch + lift - gap;
        };

        var title = T("", 17, Ink, true);
        var hint = T("", FCaption, Slate);
        var wasd = Choice("WASD", false, () => { if (Cap<KeyboardMatrix>(id) is { } m) SelectKeys(KeyMatrix.Wasd(m)); });
        var all = Choice(Loc.KeyboardConsoleAll.Text, false, () => { if (Cap<KeyboardMatrix>(id) is { } m) SelectKeys([.. m.Keys.Select(k => k.KeyId)]); });
        var none = Btn(Loc.Clear.Text, () => SelectKeys([]));
        TextBlock points = Num("", FCaption), rapids = Num("", FCaption), remaps = Num("", FCaption);
        Element Legend(Border mark, string text, TextBlock count)
        {
            mark.VerticalAlignment = VerticalAlignment.Center;
            return H(6, mark, T(text, FCaption, Slate), count);
        }
        binder.Bind(() => (Keys: Cap<KeyboardMatrix>(id)?.Keys ?? [], Selection: keySelection, mapping, fnLayer), x =>
        {
            if (Cap<KeyboardMatrix>(id) is not { Keys.IsEmpty: false } matrix) return;
            firstKeys.TryAdd((id, matrix.Profile), matrix.Keys.ToImmutableDictionary(k => k.KeyId));
            var common = KeyMatrix.CommonActuation(matrix.Keys);
            var now = matrix.Keys.ToDictionary(k => k.KeyId);
            var marks = matrix.Keys.ToDictionary(k => k.KeyId, k => KeyMatrix.Marks(k, common));
            foreach (var (origin, cap) in caps)
            {
                if (!now.TryGetValue(origin.KeyId, out var key)) continue;
                string? reading = !mapping ? key.ActuationMm.ToString("F2") : (fnLayer ? key.FnKey : key.NormalKey) is { } target && target != key.KeyId && !(fnLayer && target == 0)
                    ? KeyMatrix.TargetName(matrix, target) : null;
                var name = KeyMatrix.Name(matrix, key);
                cap.Show(key.Label switch { "PageUp" => "PgUp", "PageDown" => "PgDn", "Insert" => "Ins", "Delete" => "Del", _ => key.Label }, reading, marks[key.KeyId], keySelection.Contains(key.KeyId), name,
                    Loc.ActuationRTMapping.Format(name, Mm(key.ActuationMm), (key.RapidEnabled ? $"{key.RapidPressMm:F2} / {key.RapidReleaseMm:F2} mm" : Loc.Off.Text), KeyMatrix.TargetName(matrix, key.NormalKey)));
            }
            var targets = KeyMatrix.Targets(matrix, keySelection);
            title.Text = keySelection.IsEmpty ? mapping ? Loc.NoSelection.Text : Loc.KeyboardConsoleAllKeys.Text : targets.Length == 1 ? KeyMatrix.Name(matrix, targets[0]) : Loc.Keys.Format(targets.Length);
            hint.Text = mapping ? Loc.SelectAKeyToEditItsMapping.Text : keySelection.IsEmpty ? Loc.WithNoSelectionChangesApplyToAll.Text : Loc.CtrlClickToAddOrRemoveKeys.Text;
            var quick = KeyMatrix.Wasd(matrix);
            wasd.Choose(!quick.IsEmpty && keySelection.SetEquals(quick));
            all.Choose(keySelection.Count == matrix.Keys.Length);
            wasd.Visibility = all.Visibility = mapping ? Visibility.Collapsed : Visibility.Visible;
            none.IsEnabled = !keySelection.IsEmpty;
            (points.Text, rapids.Text, remaps.Text) = ($"{marks.Values.Count(m => m.OwnActuation)}", $"{marks.Values.Count(m => m.Rapid)}", $"{marks.Values.Count(m => m.Remapped)}");
        }, (a, b) => a.mapping == b.mapping && a.fnLayer == b.fnLayer && a.Selection.SetEquals(b.Selection) && a.Keys.AsSpan().SequenceEqual(b.Keys.AsSpan()));

        var bar = Columns(12, (1, H(12, title, hint)), (0, H(6, wasd, all, none)));
        var legend = Pair(H(20, Legend(KeyCap.Point(), Loc.CustomActuation.Text, points), Legend(KeyCap.Rapid(), Loc.RTOn.Text, rapids), Legend(KeyCap.Remap(), Loc.Remapped.Text, remaps)),
            Reading(() => reads.Busy(d.Id) ? Loc.ReadingKeyMatrix.Text : Cap<ProfileSlot>(id) is { } slot ? Loc.Profile.Format(slot.Current, slot.Count) : (Cap<KeyboardMatrix>(id) is { } m ? Loc.KeyboardBindingsProfile.Format(m.Profile) : ""), FCaption, Slate, false));
        return Box(V(10, bar, Box(canvas, P.Dark ? P.Glass : P.Shell, 16, 12, P.Dark ? P.GlassEdge : P.ShellEdge), legend), pad: 14);
    }
}
