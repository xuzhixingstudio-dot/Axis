namespace UniHub.UI;

public sealed partial class MainWindow
{
    readonly List<string> launchedApps = [];
    string appDraft = "", toastDraft = "";
    bool editScreen;

    // Remote on a black island, inputs and apps beside it, connection details below.
    Element TelevisionConsole(Device d, DisplayNetworkControl tv)
    {
        var why = Blocked(d, tv.Id);
        bool paired = !tv.NeedsPairing && tv.Ip != null || !Unified && !tv.NeedsPairing;
        bool ready = why == null && paired && !reads.Busy(d.Id);
        bool standby = UiPolicy.Standby(tv);
        bool can = ready && !standby;
        bool hasMac = UiPolicy.HasWakeAddress(tv);
        bool live = can && tv.Volume != null;
        void Do(ScreenAction action, int? input = null, string? text = null) => Put(d, new ControlScreen(action, input, text));
        bool asleep = UiPolicy.PanelOff(tv);

        const string ink = ThemePalette.GlassText, dim = ThemePalette.GlassSecondary, slot = ThemePalette.GlassSlot, off = ThemePalette.GlassDisabled;
        Button Round(string glyph, string name, Action click, bool enabled, string? accent = null)
        {
            var label = T(name, FCaption, enabled ? dim : ThemePalette.GlassFaint);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var mark = Icon(glyph, 20, enabled ? accent ?? ink : ThemePalette.GlassFaint);
            mark.HorizontalAlignment = HorizontalAlignment.Center;
            var b = Btn(V(8, mark, label), click, slot, ink, 78, enabled: enabled, pad: 0, disabledBg: off, tile: true);
            b.CornerRadius = new(20);
            b.HoverFill = ThemePalette.GlassSlotHover;
            b.PressFill = ThemePalette.GlassSlotPressed;
            NameOf(b, name);
            return b;
        }
        var volume = Num(tv.Volume is int v ? $"{v}" : "—", 44, ink);
        volume.HorizontalAlignment = HorizontalAlignment.Center;
        var level = Track(tv.Volume ?? 0, 0, 100, 1, n => Do(ScreenAction.Volume, (int)n), preview: n => volume.Text = $"{n}", fill: ink);
        EnableTrack(level, live);
        var remote = Top(V(20, Pair(V(3, T(d.Model, FTitle, ink, true), T(ConsoleLabels.TvState(tv.Status), FSmall, dim)), Btn(Loc.Refresh.Text, () => Sync(new ControlScreen(ScreenAction.Refresh), d.Id), slot, ink, enabled: ready, disabledBg: off)),
            Even(10, Round("\uE7E8", Loc.WakeOnLAN.Text, () => Do(ScreenAction.Wake), ready && hasMac, Mint), Round("\uE706", Loc.PeripheralControlsScreenOn.Text, () => Do(ScreenAction.On), can && asleep),
                Round("\uE708", Loc.TelevisionConsoleScreenOff.Text, () => Do(ScreenAction.Off), can && !asleep), Round("\uE7E8", Loc.PowerOff.Text, () => Do(ScreenAction.Standby), can, ThemePalette.ChannelRed)),
            Box(V(10, T(Loc.Volume.Text, FSmall, dim), volume, Columns(12, (0, Icon("\uE992", 14, dim)), (1, level), (0, Icon("\uE995", 14, dim))),
                Btn(H(8, Icon(tv.Muted == true ? "\uE74F" : "\uE767", 14, tv.Muted == true ? Amber : ink), T(tv.Muted == true ? Loc.StudioUnmute.Text : Loc.Mute.Text, FSmall, tv.Muted == true ? Amber : ink, true)),
                    () => Do(ScreenAction.Mute, tv.Muted == true ? 0 : 1), ThemePalette.GlassSlotEdge, ink, 40, enabled: live && tv.Muted != null, disabledBg: off)), slot, 20, 18, ThemePalette.GlassSlotEdge),
            Wrap(standby ? Loc.Standby.Text : asleep ? Loc.PanelOffAudioAndNetworkStayActive.Text : Loc.OnlyTheOLEDPanelTurnsOffPlayback.Text, FCaption, dim)));
        if (!hasMac) remote.Children.Add(Wrap(Loc.WakeNeedsMac.Text, FSmall, dim));
        var island = Box(remote, ThemePalette.GlassPanel, 28, 26, P.GlassEdge);
        island.VerticalAlignment = VerticalAlignment.Top;

        var right = Top(V(18));
        if (!paired)
            right.Children.Add(Box(V(14, Heading(Loc.Pair.Text), Wrap(tv.Ip == null ? Loc.EnterAndSaveTheTVSLAN.Text : Loc.SelectAllowOnTheTVAuthorizationIs.Text, FBody, Slate),
                Btn(Loc.ConfirmPairingOnTheTV.Text, () => Do(ScreenAction.Pair), P.Accent, P.OnAccent, 40, enabled: why == null && tv.Ip != null && tv.NeedsPairing))));
        var inputs = Top(V(14, Pair(Heading(Loc.DisplayConsoleInput.Text, "DISPLAY"), M(tv.Input is int n ? $"HDMI {n}" : Loc.NotReported.Text, Slate))));
        if (!tv.Inputs.IsDefaultOrEmpty)
            inputs.Children.Add(OptionCells(2, tv.Inputs.Select(i => (i.Label, InputNumber(i.Id) == tv.Input && tv.Input != null, (Action)(() => Do(ScreenAction.SwitchInput, text: i.Id)))), can));
        else inputs.Children.Add(Segmented(Enumerable.Range(1, 4).Select(i => ($"HDMI {i}", tv.Input == i, (Action)(() => Do(ScreenAction.Hdmi, i)))), enabled: can));
        right.Children.Add(Box(inputs));

        TextBox Text(string hint, string value, int max, Action<string> set)
        {
            var box = new TextBox { PlaceholderText = hint, Text = value, MaxLength = max, CornerRadius = new(10), RequestedTheme = WindowTheme.Requested };
            box.TextChanged += (_, _) => set(box.Text);
            NameOf(box, hint);
            return box;
        }
        var apps = tv.Inputs.IsDefaultOrEmpty ? [] : tv.Inputs.Where(i => !string.IsNullOrEmpty(i.AppId)).Select(i => (i.Label, Id: i.AppId!)).ToList();
        apps.AddRange(launchedApps.Where(id => apps.All(a => a.Id != id)).Select(id => (id, id)));
        void Launch(string id)
        {
            id = id.Trim();
            if (id == "") { Notify(Loc.EnterAnAppID.Text); return; }
            launchedApps.Remove(id);
            launchedApps.Insert(0, id);
            if (launchedApps.Count > 6) launchedApps.RemoveAt(6);
            appDraft = "";
            Do(ScreenAction.Launch, text: id);
        }
        var quick = Top(V(14, Heading(Loc.QuickLaunch.Text)));
        if (apps.Count > 0) quick.Children.Add(OptionCells(2, apps.Select(a => (a.Label, false, (Action)(() => Launch(a.Id)))), can));
        else quick.Children.Add(M(Loc.NoAppsReturnedLaunchAnAppBy.Text, P.Muted));
        quick.Children.Add(Columns(8, (1, Text(Loc.AppID.Text, appDraft, 128, s => appDraft = s)), (0, Btn(Loc.Launch.Text, () => Launch(appDraft), P.Accent, P.OnAccent, enabled: can))));
        quick.Children.Add(Rule());
        quick.Children.Add(T(Loc.ScreenNotification.Text, FBody, Ink, true));
        quick.Children.Add(Columns(8, (1, Text(Loc.Message.Text, toastDraft, 120, s => toastDraft = s)), (0, Btn(Loc.Send.Text, () =>
        {
            var message = toastDraft.Trim();
            if (message == "") { Notify(Loc.EnterAMessage.Text); return; }
            toastDraft = "";
            Do(ScreenAction.Toast, text: message);
        }, P.Accent, P.OnAccent, enabled: can))));
        right.Children.Add(Box(quick));

        var view = V(18, Columns(18, (9, island), (11, right)));
        if (why != null) view.Children.Insert(0, Box(Note(why, true), P.WarningPanel, 16, 12, Clear));
        view.Children.Add(Box(ScreenConnection(d, tv, editScreen || tv.Ip == null)));
        return view;
    }
    static int? InputNumber(string id) => int.TryParse(id.AsSpan(id.AsSpan().LastIndexOfAnyExceptInRange('0', '9') + 1), out var n) ? n : null;

    Element ScreenConnection(Device d, DisplayNetworkControl tv, bool open)
    {
        var body = V(14, Pair(Heading(Loc.LANConnection.Text), H(12, M(tv.Ip == null ? Loc.NotConfigured.Text : $"{tv.Ip}:{tv.Port}", Slate),
            Btn(open ? Loc.Collapse.Text : Loc.Edit.Text, () => { editScreen = !open; Render(); }, height: 28, enabled: tv.Ip != null))));
        if (open) body.Children.Add(ScreenForm(d, tv));
        return body;
    }
}
