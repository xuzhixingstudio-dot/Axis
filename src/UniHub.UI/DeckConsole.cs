namespace UniHub.UI;

public sealed partial class MainWindow
{
    byte deckKey;

    // Only scenes that never touch the display layout may be bound, since a key press cannot answer the 15-second prompt.
    Scene[] DeckScenes() => [.. state.Scenes.Where(s => !s.Changes.Any(w => w.Change is SetLayout))];
    string DeckAction(DeckBinding? b) => b?.Operation switch
    {
        null => Loc.Unbound.Text,
        DeckOperation.SwitchScene => state.Scenes.FirstOrDefault(s => s.Id == b.Target)?.Name ?? Loc.SceneUnavailable.Text,
        DeckOperation.SwitchDefaultAudio => With<AudioRouting>()?.Find<AudioRouting>()?.Endpoints.GetValueOrDefault(b.Target ?? "")?.Label ?? Loc.EndpointOffline.Text,
        _ => ConsoleLabels.Deck(b.Operation)
    };
    static string DeckGlyph(DeckOperation? o) => o switch
    { DeckOperation.SwitchScene => "\uE768", DeckOperation.DarkRoom => "\uE706", DeckOperation.SwitchDefaultAudio => "\uE767", DeckOperation.RestoreAutoCooling => "\uE9CA", _ => "\uE710" };

    Element DeckConsole(Device d, DeckControls deck)
    {
        var why = Blocked(d, deck.Id);
        bool can = why == null;
        deckKey = (byte)Math.Clamp(deckKey, 0, Math.Max(0, deck.KeyCount - 1));
        const int columns = 5;
        var pad = V(12);
        foreach (var row in Enumerable.Range(0, deck.KeyCount).Chunk(columns))
        {
            var grid = new Grid { ColumnSpacing = 12 };
            for (int i = 0; i < columns; i++) grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            for (int i = 0; i < row.Length; i++)
            {
                var key = DeckKey((byte)row[i], deck.Bindings.FirstOrDefault(b => b.Index == row[i]));
                Grid.SetColumn(key, i);
                // A short last row ends in one wide key.
                if (i == row.Length - 1) Grid.SetColumnSpan(key, columns - i);
                grid.Children.Add(key);
            }
            pad.Children.Add(grid);
        }
        var stage = Top(V(18, Pair(Heading(Loc.KeyDeck.Text, "INPUT"), StatusLine(d.Connected ? ConsoleLabels.DeckState(deck.Connection) : Loc.Offline.Text, d.Connected && deck.Connection.StartsWith("SharedRead", StringComparison.Ordinal) ? Mint : P.Muted)),
            Box(pad, P.Dark ? P.Glass : P.Shell, 24, 20, P.Dark ? P.GlassEdge : P.ShellEdge),
            Pair(M(Loc.Bound.Format(deck.Bindings.Length, deck.KeyCount), Slate), M(Loc.SelectAKeyToChangeItsAction.Text, P.Muted))));

        var current = deck.Bindings.FirstOrDefault(b => b.Index == deckKey);
        var scenes = DeckScenes();
        var allPorts = With<AudioRouting>()?.Find<AudioRouting>()?.Endpoints.Values;
        var ports = allPorts?.Where(e => !e.Capture && !UiPolicy.ProtectedOutput(e)).OrderBy(e => e.Label).ToArray() ?? [];
        void Bind(DeckOperation operation, string? target = null) => Put(d, new SetDeckBinding(new(deckKey, operation, target)));
        Element Option(DeckOperation? operation, string title, string note, bool enabled, Action click)
        {
            bool active = current?.Operation == operation;
            var b = Btn(Columns(14, (0, Icon(DeckGlyph(operation), 16, active ? P.OnSelected : Slate)),
                (1, V(1, T(title, FBody, active ? P.OnSelected : Ink, true), T(note, FCaption, active ? P.SelectedDetail : Slate)))), click, height: 54, enabled: enabled, pad: 16, tile: true);
            b.Choose(active);
            b.CornerRadius = new(14);
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            if (!enabled) b.Opacity = ControlDisplay.Opacity(false);
            NameOf(b, title + (active ? Loc.Selected.Text : ""));
            return b;
        }
        var editor = Top(V(12, Pair(Heading(Loc.Key.Format(deckKey + 1), "INPUT"), M(DeckAction(current), Slate)),
            Option(DeckOperation.SwitchScene, Loc.SwitchScene.Text, current?.Operation == DeckOperation.SwitchScene ? DeckAction(current) : Loc.ScenesAvailable.Format(scenes.Length), can && scenes.Length > 0,
                () => Bind(DeckOperation.SwitchScene, current?.Operation == DeckOperation.SwitchScene ? current.Target : scenes[0].Id))));
        if (current?.Operation == DeckOperation.SwitchScene)
            editor.Children.Add(Titled(Loc.Scenes.Text, Picker(scenes.Select(s => (s.Id, s.Name)).ToArray(), id => id == current.Target, id => Bind(DeckOperation.SwitchScene, id), can, Loc.Scenes.Text, Loc.SelectScene.Text), 48));
        editor.Children.Add(Option(DeckOperation.DarkRoom, Loc.Blackout.Text, Loc.TurnOffAllControllableLights.Text, can, () => Bind(DeckOperation.DarkRoom)));
        editor.Children.Add(Option(DeckOperation.SwitchDefaultAudio, Loc.SwitchDefaultAudio.Text, current?.Operation == DeckOperation.SwitchDefaultAudio ? DeckAction(current) : Loc.PlaybackDevices.Format(ports.Length), can && ports.Length > 0,
            () => Bind(DeckOperation.SwitchDefaultAudio, current?.Operation == DeckOperation.SwitchDefaultAudio && ports.Any(p => p.Id == current.Target) ? current.Target : ports[0].Id)));
        if (current?.Operation == DeckOperation.SwitchDefaultAudio)
            editor.Children.Add(Titled(Loc.Endpoint.Text, Picker(ports.Select(p => (p.Id, p.Label)).ToArray(), id => id == current.Target, id => Bind(DeckOperation.SwitchDefaultAudio, id), can, Loc.PlaybackDevice.Text, Loc.ChooseEndpoint.Text), 48));
        editor.Children.Add(Option(DeckOperation.RestoreAutoCooling, Loc.RestoreAutoCooling.Text, Loc.ReturnFanControlToTheGPUAnd.Text, can, () => Bind(DeckOperation.RestoreAutoCooling)));
        editor.Children.Add(Option(null, Loc.None.Text, Loc.RemoveTheBindingAndDisableThisKey.Text, can && current != null, () => { if (current != null) Put(d, new SetDeckBinding(current, true)); }));
        if (why != null) editor.Children.Add(Note(why, true));
        editor.Children.Add(M(Loc.BindingsLastForThisUnlockedSessionUniHub.Text, P.Muted));
        if (current?.Operation == DeckOperation.SwitchDefaultAudio && UiPolicy.ProtectedOutput(allPorts?.FirstOrDefault(p => p.Id == current.Target)))
            editor.Children.Add(Note(Loc.ProtectedAudio.Text));
        var view = V(18, Columns(18, (12, TopBox(stage)), (9, TopBox(editor))));
        if (d.Find<HidSummary>() is { } hid) view.Children.Add(HidDetails(d, hid));
        return view;
    }

    Button DeckKey(byte index, DeckBinding? binding)
    {
        bool selected = index == deckKey, bound = binding != null;
        var glyph = Icon(DeckGlyph(binding?.Operation), bound ? 22 : 14, bound ? ThemePalette.GlassText : ThemePalette.GlassFaint);
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        var name = T(bound ? DeckAction(binding) : Loc.Unbound.Text, FCaption, bound ? ThemePalette.GlassSecondary : ThemePalette.GlassMuted);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        name.MaxWidth = 150;
        var number = T($"{index + 1}", FCaption, ThemePalette.GlassMuted, false, true);
        number.HorizontalAlignment = HorizontalAlignment.Left;
        number.VerticalAlignment = VerticalAlignment.Top;
        number.Margin = new(10, 6, 0, 0);
        var face = new Grid();
        face.Children.Add(V(8, glyph, name));
        face.Children.Add(number);
        var key = Btn(face, () => { deckKey = index; Render(); }, ThemePalette.GlassKey, height: 96, pad: 0, tile: true);
        key.CornerRadius = new(14);
        key.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        key.VerticalContentAlignment = VerticalAlignment.Stretch;
        key.BorderThickness = new(1.5);
        key.BorderBrush = Rim(selected ? Mint : ThemePalette.GlassKeyEdge);
        key.HoverFill = ThemePalette.GlassKeyHover;
        key.PressFill = ThemePalette.GlassKeyPressed;
        ToolTipService.SetToolTip(key, bound ? DeckAction(binding) : Loc.Unbound.Text);
        NameOf(key, Loc.DeckConsoleKey.Format(index + 1, DeckAction(binding)));
        return key;
    }

    // Read-only screens: state, what the interface offers, and the raw collections behind a fold.
    Element PanelConsole(Device d, HidSummary hid)
    {
        var human = d.Details.Select(Humanize).Where(s => s.Length > 0).ToArray();
        var art = AccessoryArt(d);
        var stage = Top(V(18, Pair(Heading(FormTitle(d)), StatusLine(d.Connected ? Loc.Detected.Text : Loc.Offline.Text, d.Connected ? Mint : P.Muted)), M(d.Model, Slate), Inner(art, 28, 20),
            M(Loc.PreviewOnlyUniHubIsNotStreamingTo.Text, P.Muted)));
        var most = hid.Collections.IsDefaultOrEmpty ? 0 : hid.Collections.Max(c => c.OutputBytes);
        var info = Top(V(14, Heading(Loc.InterfaceStatus.Text),
            Even(12, Tile(Loc.Connection.Text, d.Connected ? Loc.InterfaceOnline.Text : Loc.Offline.Text), Tile(Loc.Control.Text, Loc.DetectionOnly.Text)),
            Even(12, Tile(Loc.Collections.Text, Loc.Total.Format(hid.Collections.Length)), Tile(Loc.MaxOutputReport.Text, most > 0 ? Loc.Bytes.Format(most) : Loc.Unspecified.Text))));
        foreach (var line in human) info.Children.Add(Inner(Columns(12, (0, Dot(d.Connected ? Mint : P.Muted, 6)), (1, Wrap(line, FSmall, Ink))), 12, 14));
        info.Children.Add(Note(Loc.NoFirmwareOrFramesAreSentThe.Text));
        return V(18, Columns(18, (11, TopBox(stage)), (9, TopBox(info))), HidDetails(d, hid));
    }

    Element HidDetails(Device d, HidSummary hid) => Details("hid-" + d.Id, Loc.CollectionsAndPreparsedDescriptors.Text, () =>
    {
        var table = V(8);
        Element Row(string color, params string[] cells) => Even(12, cells.Select(c => (Element)T(c, FSmall, color, false, c.Any(char.IsDigit) && !c.Any(x => x > 0x2E80))).ToArray());
        table.Children.Add(Row(P.Muted, Loc.Interface.Text, Loc.UsagePage.Text, Loc.Usage.Text, Loc.DeckConsoleInput.Text, Loc.Output.Text, Loc.Feature.Text));
        foreach (var c in hid.Collections.OrderBy(c => c.Interface).ThenBy(c => c.Page))
            table.Children.Add(Row(Ink, c.Interface < 0 ? Loc.Unnumbered.Text : $"{c.Interface}", $"{c.Page:X4}", $"{c.Usage:X4}", Bytes(c.InputBytes), Bytes(c.OutputBytes), Bytes(c.FeatureBytes)));
        static string Bytes(int n) => n == 0 ? "—" : $"{n} B";
        foreach (var line in d.Details) table.Children.Add(M(line, P.Muted));
        return table;
    });
}
