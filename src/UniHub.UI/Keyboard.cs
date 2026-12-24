namespace UniHub.UI;

public sealed partial class MainWindow
{
    readonly Dictionary<string, TriggerDraft> drafts = [];
    Zone? zone;
    Key? selected;
    Zone colorZone = Zone.Main;
    int layer;
    Key source = Key.CapsLock, target = Key.LeftCtrl;

    TriggerDraft Draft(Device d, RapidTrigger rt)
    {
        if (!drafts.TryGetValue(d.Id, out var draft)) drafts[d.Id] = draft = new(rt.Settings);
        return draft;
    }
    static Zone Region(Key key) => key switch
    {
        <= Key.F12 => Zone.Function,
        <= Key.PageDown => Zone.Navigation,
        Key.Up or Key.Down or Key.Left or Key.Right => Zone.Arrows,
        _ => Zone.Main
    };
    Travel Effective(TriggerSettings s) => selected is Key k ? s.For(k, Region(k)) : zone is Zone z ? s.Zones.GetValueOrDefault(z, s.Default) : s.Default;
    void Edit(TriggerDraft draft, Travel travel)
    {
        var s = draft.Current;
        if (selected is Key k)
        {
            var inherited = s.Zones.GetValueOrDefault(Region(k), s.Default);
            draft.Edit(s with { Keys = travel == inherited && !Focused.Find<RapidTrigger>()!.Settings.Keys.ContainsKey(k)
                ? s.Keys.Remove(k) : s.Keys.SetItem(k, travel) });
        }
        else if (zone is Zone z)
            draft.Edit(s with { Zones = travel == s.Default && !Focused.Find<RapidTrigger>()!.Settings.Zones.ContainsKey(z)
                ? s.Zones.Remove(z) : s.Zones.SetItem(z, travel) });
        else draft.Edit(s with { Default = travel });
        Render();
    }
    static string RegionName(Zone z) => z switch { Zone.Main => Loc.MainKeys.Text, Zone.Function => Loc.FunctionRow.Text, Zone.Navigation => Loc.NavigationKeys.Text, _ => Loc.Arrows.Text };
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();

    Element SwitchPreview(Device device, TriggerSettings settings)
    {
        var key = selected ?? (zone switch
        {
            Zone.Function => Key.F1, Zone.Navigation => Key.Home, Zone.Arrows => Key.Up, _ => Key.W
        });
        var travel = settings.For(key, Region(key));
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        bool Available() => !closed && page == "focus" && !secondary && focus == device.Id &&
            state.Live == null && !state.GlobalMaintenance && !state.MaintenanceVendors.Contains(device.VendorKey) &&
            state.Devices.TryGetValue(device.Id, out var current) && current.Find<RapidTrigger>() != null &&
            LockReason(current, CapabilityId.RapidTrigger) == null;
        var preview = switchPreview = new SwitchPressVisualizer(key.ToString(), travel, settings.Enabled,
            () => Available() && GetForegroundWindow() == hwnd, state.Competitive);
        void OnSnapshot(HubSnapshot _) => preview.SetAvailable(Available());
        preview.Card.Loaded += (_, _) =>
        {
            SnapshotChanged += OnSnapshot;
            preview.SetAvailable(Available());
        };
        preview.Card.Unloaded += (_, _) =>
        {
            SnapshotChanged -= OnSnapshot;
            preview.Pause();
        };
        return preview.Card;
    }

    Element Keybed(Device d, RapidTrigger rt)
    {
        var draft = Draft(d, rt);
        var t = Effective(draft.Current);
        var bed = V(5);
        int[] counts = [14, 15, 15, 14, 14, 10];
        var keys = new[] { Key.Esc }.Concat(Enum.GetValues<Key>().Where(k => k >= Key.F1 && k <= Key.Delete))
            .Concat(Enum.GetValues<Key>().Where(k => k >= Key.Grave && k <= Key.Backspace)).Append(Key.Home)
            .Concat(Enum.GetValues<Key>().Where(k => k >= Key.Tab && k <= Key.Backslash)).Append(Key.End)
            .Concat(Enum.GetValues<Key>().Where(k => k >= Key.CapsLock && k <= Key.Enter)).Append(Key.PageUp)
            .Concat(Enum.GetValues<Key>().Where(k => k >= Key.LeftShift && k <= Key.Up)).Append(Key.PageDown)
            .Concat(Enum.GetValues<Key>().Where(k => k >= Key.LeftCtrl)).ToArray();
        int start = 0;
        foreach (int count in counts)
        {
            var line = keys.Skip(start).Take(count).Select(k =>
            {
                bool changed = draft.Current.For(k, Region(k)) != draft.Current.Default;
                string name = k switch
                {
                    Key.Space => "SPACE",
                    Key.Backspace => "←",
                    Key.Enter => "↵",
                    Key.Left => "←",
                    Key.Right => "→",
                    Key.Up => "↑",
                    Key.Down => "↓",
                    Key.PageUp => "Pg↑",
                    Key.PageDown => "Pg↓",
                    Key.Home => "Hm",
                    Key.End => "End",
                    Key.Grave => "`",
                    Key.Minus => "−",
                    Key.Equal => "=",
                    Key.LeftBracket => "[",
                    Key.RightBracket => "]",
                    Key.Backslash => "\\",
                    Key.Semicolon => ";",
                    Key.Quote => "'",
                    Key.Comma => ",",
                    Key.Period => ".",
                    Key.Slash => "/",
                    Key.LeftShift or Key.RightShift => "⇧",
                    Key.LeftAlt or Key.RightAlt => "Alt",
                    Key.LeftCtrl or Key.RightCtrl => "Ctl",
                    >= Key.D1 and <= Key.D0 => k.ToString()[1..],
                    _ => k.ToString()[..Math.Min(3, k.ToString().Length)]
                };
                var key = Btn(M(name, k == selected ? P.OnKeySelected : changed ? P.OnKeyEdited : P.KeyText, 10), () => { selected = k; Render(); },
                    k == selected ? P.KeySelected : changed ? P.KeyEdited : P.KeyFace, height: 29, pad: 1, tile: true);
                key.BorderBrush = Rim(k == selected ? P.KeySelectedEdge : P.KeyEdge);
                key.BorderThickness = new(1);
                key.CornerRadius = new(6); ToolTipService.SetToolTip(key, k.ToString());
                return (k == Key.Space ? 6d : k is Key.Enter or Key.Backspace or Key.LeftShift ? 2d : 1d, (Element)key);
            }).ToArray();
            if (line.Length > 0) bed.Children.Add(Columns(4, line));
            start += count;
        }
        return V(10, Pair(Heading(Loc.MagneticSwitches.Text),
                Tag(!draft.Current.Valid ? Loc.CheckDeadZones.Text : draft.Current.SameValues(rt.Settings) ? Loc.KeyboardSynced.Text : Loc.Draft.Text)), bed,
            Pair(H(8, Choice(Loc.AllKeys.Text, selected == null && zone == null, () => { selected = null; zone = null; Render(); }),
                T(selected?.ToString() ?? (zone is Zone z ? RegionName(z) : Loc.TravelMm.Text), 13)),
                Btn(Loc.UndoDraft.Text, () => { draft.Undo(); Render(); }, enabled: draft.CanUndo)),
            SwitchPreview(d, draft.Current),
            Flag(Loc.RapidTriggerRT.Text, draft.Current.Enabled, enabled => { draft.Edit(draft.Current with { Enabled = enabled }); Render(); }),
            Range(Loc.Reactive.Text, t.Actuation, .10m, 4, .05m, n => Edit(draft, t with { Actuation = n })),
            Range(Loc.RTPress.Text, t.Press, .05m, 4, .05m, n => Edit(draft, t with { Press = n })),
            Range(Loc.RTRelease.Text, t.Release, .05m, 4, .05m, n => Edit(draft, t with { Release = n })),
            Range(Loc.TopDeadZone.Text, t.TopDeadZone, 0, 4, .05m, n => Edit(draft, t with { TopDeadZone = n })),
            Range(Loc.BottomDeadZone.Text, t.BottomDeadZone, 0, 4, .05m, n => Edit(draft, t with { BottomDeadZone = n })),
            Btn(Loc.ApplyOnboard.Text, () => Put(d, draft.Apply()), P.Accent, P.OnAccent, enabled: draft.Current.Valid && !draft.Current.SameValues(rt.Settings)));
    }

    Element Mechanical(Device d, OnboardRemap map)
    {
        var body = V(20, Core(Loc.OnboardRemap.Text, T(Loc.Items.Format(map.Bindings.Count(x => x.Key.Layer == layer)), 34, P.HeroText, true), T(map.LockWin ? Loc.WinLocked.Text : Loc.WinEnabled.Text, FSmall, P.HeroSecondary)),
            Segmented([(Loc.DefaultLayer.Text, layer == 0, () => { layer = 0; Render(); }), (Loc.FunctionLayer.Text, layer == 1, () => { layer = 1; Render(); })], true));
        if (d.Find<Rgb>() is { } rgb)
        {
            body.Children.Add(Pair(Palette(d, rgb, true), Btn(Loc.LightsOff.Text, () => Put(d, new LightsOff()), P.IslandInset, P.OnIslandInset, island: true)));
            body.Children.Add(Level(d.Id, Loc.DisplayConsoleBrightness.Text, () => Cap<Rgb>(d.Id)?.Brightness, 0, 100, LockReason(d, rgb.Id) == null, n => { if (Cap<Rgb>(d.Id) is { } now) Put(d, new SetRgb(now.Colors, n)); }, n => $"{n}%", island: true));
        }
        return body;
    }
    Element Remap(Device d, OnboardRemap map)
    {
        Button Pick(Key current, Action<Key> set)
        {
            var b = Btn(current.ToString(), () => { });
            var menu = new MenuFlyout();
            foreach (var key in Enum.GetValues<Key>())
            {
                var item = new MenuFlyoutItem { RequestedTheme = WindowTheme.Requested, Text = key.ToString() };
                item.Click += (_, _) => { set(key); Render(); }; menu.Items.Add(item);
            }
            b.Flyout = menu; return b;
        }
        var body = V(12, Heading(Loc.OnboardRemap.Text), H(8, Choice(Loc.DefaultLayer.Text, layer == 0, () => { layer = 0; Render(); }),
            Choice(Loc.FunctionLayer.Text, layer == 1, () => { layer = 1; Render(); }), Choice(Loc.LockWin.Text, map.LockWin, () => Put(d, new SetRemap(map.Bindings, !map.LockWin)))),
            H(10, Pick(source, k => source = k), T("→"), Pick(target, k => target = k),
                Btn(Loc.SaveMapping.Text, () => Put(d, new SetRemap(map.Bindings.SetItem(new(layer, source), target), map.LockWin)), P.Accent, P.OnAccent)));
        foreach (var (key, value) in map.Bindings.Where(x => x.Key.Layer == layer))
            body.Children.Add(Pair(M($"{key.Key}   →   {value}"), Btn(Loc.Remove.Text, () => Put(d, new SetRemap(map.Bindings.Remove(key), map.LockWin)))));
        return body;
    }

    Element Palette(Device d, Rgb rgb, bool island = false) => H(4, rgb.Palette.Select(c =>
        (Element)Swatch(c, c == rgb.Colors[colorZone], () => Put(d, new SetRgb(rgb.Colors.SetItem(colorZone, c), Math.Max(1, rgb.Brightness))), size: 24, island: island)).ToArray());
    Element Lighting(Device d, Rgb rgb)
    {
        string Label(Zone z) => rgb.ZoneLabels.GetValueOrDefault(z, RegionName(z));
        if (LockReason(d, rgb.Id) != null)
            return V(14, Pair(Caption(d, rgb, Loc.ZoneLighting.Text), Tag(Loc.KeyboardBrightness.Text + rgb.Brightness + "%")), M(rgb.Bridge),
                Even(8, rgb.Colors.OrderBy(pair => pair.Key).Chunk(2).Select(group =>
                    V(8, group.Select(pair => Box(H(8, Dot(pair.Value.ToString("X6"), 16), T(Label(pair.Key), 13)), Inset, 12, 10)).ToArray())).ToArray()));
        return V(12, Heading(Loc.ZoneLighting.Text, "LIGHT"), M(rgb.Bridge),
        Even(6, Enum.GetValues<Zone>().Select(z => Choice(Label(z), z == colorZone, () => { colorZone = z; Render(); })).ToArray()),
        Pair(Palette(d, rgb), Btn(Loc.AllOff.Text, () => Put(d, new LightsOff()))),
        Range(Loc.DisplayConsoleBrightness.Text, rgb.Brightness, 0, 100, 1, n => Put(d, new SetRgb(rgb.Colors, (int)n)), "%"));
    }
}
