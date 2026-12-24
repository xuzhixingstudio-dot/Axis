namespace UniHub.UI;

public sealed partial class MainWindow
{
    Element Studio()
    {
        // Audio and displays belong to one session, but a volume change must not rebuild the display map.
        string Sound() => string.Join("|", Devices.Where(d => d.Find<AudioRouting>() != null).Select(d => Shape(d.Id) + Ports(d.Id) + Cap<AudioRouting>(d.Id)!.CommunicationsEndpoint +
            string.Join(",", Cap<AudioRouting>(d.Id)!.Endpoints.Values.OrderBy(e => e.Id).Select(e => $"{e.Id}:{e.LinkedDevice}:{e.SoftLimit}:{e.DefaultSwitchRestriction}:{e.ReadbackFailed}")))) +
            string.Join("|", Devices.Where(d => d.Category == DeviceCategory.Audio).Select(d => $"{d.Connected}{d.Handle}"));
        var audio = Area(() => (epoch, Sound()), () => Box(Audio(true)));
        var right = Top(V(16));
        if (Unified && With<DisplayNetworkControl>() is { } tv)
            right.Children.Add(Fresh(() => Now(tv) is { } now && now.Find<DisplayNetworkControl>() is { } screen ? Box(ScreenControls(now, screen)) : new Border(), tv.Id));
        right.Children.Add(Area(() => (epoch, With<DisplayTopology>(), string.Join("|", Devices.Where(d => d.Find<DisplayDdc>() != null).Select(d => Locks(d.Id))), state.DisplayConfirmationDeadline == null), () => Box(Displays(true)),
            (a, b) => a.epoch == b.epoch && SameDevice(a.Item2, b.Item2) && a.Item3 == b.Item3 && a.Item4 == b.Item4));
        var view = V(16, Columns(16, (11, Top(V(0, audio))), (9, right)));
        foreach (var device in Devices.Where(x => x.Find<DisplayDdc>() != null))
            view.Children.Add(Fresh(() => Details("ddc-" + device.Id, Loc.MonitorDetails.Text + device.Model, () => Now(device) is { } now && now.Find<DisplayDdc>() is { } ddc ? Matrix(now, ddc) : new Border()), device.Id));
        return view;
    }
    Element Volume(Device d, Endpoint e, bool island)
    {
        var id = d.Id;
        if (!EndpointWritable(d, e))
            return ReadingOf(() => Port(id, e.Id) is { } p ? $"{p.Volume}%   ·   {(p.Muted ? Loc.Mute.Text : Loc.DisplayConsoleReadOnly.Text)}" : "—", island ? P.IslandSecondary : Slate);
        var label = Num("", FSmall, island ? P.IslandText : Ink);
        label.MinWidth = 44; label.TextAlignment = TextAlignment.Right;
        var glyph = Icon("\uE767", 14);
        var mute = Btn(glyph, () => { if (Port(id, e.Id) is { } p) Put(d, new PatchEndpoint(e.Id, Muted: !p.Muted)); }, island ? P.IslandInset : Clear, height: 28, width: 28, pad: 0, island: island);
        var rail = Track(e.Volume, 0, 100, 1, v => Put(d, new PatchEndpoint(e.Id, Volume: (int)v)), island, preview: v => label.Text = v + "%", warning: e.SoftLimit);
        NameOf(rail, e.Label + Loc.Volume.Text);
        binder.Bind(() => Port(id, e.Id)?.Volume, v => { if (v is int n) { rail.Show(n); label.Text = n + "%"; } }, lane: id, held: () => rail.Held);
        binder.Bind(() => Port(id, e.Id)?.Muted == true, muted =>
        {
            glyph.Glyph = muted ? "\uE74F" : "\uE767";
            glyph.Foreground = B(muted ? Amber : island ? P.IslandText : Slate);
            ToolTipService.SetToolTip(mute, muted ? Loc.StudioUnmute.Text : Loc.Mute.Text);
            NameOf(mute, e.Label + (muted ? Loc.StudioMuted.Text : Loc.StudioMute.Text));
        }, lane: id);
        return Columns(10, (0, mute), (1, rail), (0, label));
    }
    TextBlock ReadingOf(Func<string> read, string color) => Reading(read, FSmall, color, false);
    Element Audio(bool full)
    {
        if (With<AudioRouting>() is not { } d || d.Find<AudioRouting>() is not { } a) return T(Loc.NoAudioRoutes.Text, FBody, Slate);
        if (Unified) return SessionAudio(d, a, full);
        var body = V(full ? 14 : 10, Pair(Heading(Loc.AudioRouting.Text, "AUDIO"), full ?
            Btn(a.PolicyConfigEnabled ? Loc.DefaultSwitchingOn.Text : Loc.EnableDefaultSwitching.Text, () => Send(new SetPolicyConfig(!a.PolicyConfigEnabled))) :
            Btn(Loc.PatchPanel.Text, () => Navigate("av"), height: 28)));
        body.VerticalAlignment = VerticalAlignment.Top;
        var active = a.Endpoints.GetValueOrDefault(a.DefaultEndpoint);
        if (active != null) body.Children.Add(ActivePort(d, active, Loc.DefaultPlayback.Text, null));
        body.Children.Add(Wrap(Loc.StudioMonitorsConfirmAbove80AndWhen.Text, FSmall, P.Muted));
        foreach (var e in a.Endpoints.Values.Where(e => e != active).OrderByDescending(e => e.SoftLimit != null).ThenBy(e => e.Id))
        {
            var route = UiPolicy.ProtectedOutput(e) ? ProtectedRoute() : Btn(full ? Loc.SetDefault.Text : e.Volume + "%   →", () => Put(d, new PatchEndpoint(e.Id, MakeDefault: true)), CardFill, height: 28,
                enabled: a.PolicyConfigEnabled, pad: 8);
            Element row;
            if (full)
            {
                var name = T(e.Label, FSmall, Ink, true);
                row = Columns(12, (6, name), (4, Volume(d, e, false)), (0, route));
            }
            else row = Pair(H(10, Icon("\uE7F5", 14, Slate), T(e.Label, FSmall)), route);
            body.Children.Add(AudioRow(row));
        }
        return body;
    }

    // The endpoint in use. A green edge marks it in both themes, nothing is inverted.
    Element ActivePort(Device d, Endpoint port, string role, Element? action) =>
        Box(V(10, Pair(H(10, Dot(Mint, 8), V(2, T(port.Label, 15, Ink, true), T(role, FCaption, Slate))), action ?? new Border()), Volume(d, port, false)), Inset, 18, 16, Mint);

    Element Presets(Device d, DisplayTopology top, bool island = false)
    {
        void Only(Screen screen)
        {
            var layout = new Layout(screen.Id, top.Outputs.ToImmutableDictionary(s => s.Id, s => new ScreenState(
                s == screen, s == screen && top.Layout.Screens[s.Id].Hdr)));
            Put(d, new SetLayout(layout));
        }
        return Segmented(top.Outputs.Select(s => (Unified ? s.Model : s.Id.ToUpperInvariant(), top.Layout.Primary == s.Id, (Action)(() => Only(s)))), island);
    }
    Device? MonitorFor(Screen s) => Devices.FirstOrDefault(d => d.Connected && d.Find<DisplayDdc>() != null
        && (s.Id == d.Id || d.Id == "display/" + s.Id || d.Model.EndsWith(s.Model, StringComparison.OrdinalIgnoreCase)));
    bool Lit(Device d) => With<DisplayTopology>()?.Find<DisplayTopology>() is { } top &&
        top.Outputs.Any(s => top.Layout.Screens[s.Id].Enabled && MonitorFor(s)?.Id == d.Id);

    Element Displays(bool full)
    {
        if (With<DisplayTopology>() is not { } d || d.Find<DisplayTopology>() is not { } top) return T(Loc.NoDisplayOutputs.Text, FBody, Slate);
        if (top.Outputs.IsEmpty) return T(Loc.NoDisplayOutputs.Text, FBody, Slate);
        var layout = top.Layout;
        int on = layout.Screens.Count(x => x.Value.Enabled);
        var status = StatusLine(Loc.StudioActive.Format(on, top.Outputs.Length), on > 0 ? Mint : P.Muted);
        var panel = V(full ? 12 : 9, Pair(Heading(Loc.DisplayTopology.Text, "DISPLAY"), status));
        panel.VerticalAlignment = VerticalAlignment.Top;
        if (full)
        {
            var max = Math.Max(1, top.Outputs.Max(s => s.Height));
            var map = Columns(10, top.Outputs.Select((s, i) =>
            {
                bool lit = layout.Screens[s.Id].Enabled;
                bool primary = layout.Primary == s.Id;
                var title = Num($"{i + 1}", 22, lit ? Ink : P.Muted);
                var name = T(s.Model, FCaption, lit ? Slate : P.Muted, true);
                name.TextWrapping = TextWrapping.Wrap;
                name.MaxLines = 2;
                ToolTipService.SetToolTip(name, s.Model);
                var spec = T(s.Width > 0 ? $"{s.Width} × {s.Height} · {s.Hz} Hz" : Loc.Inactive.Text, FCaption, lit ? Slate : P.Muted);
                var screen = Box(WithFooter(Pair(title, primary ? H(6, Dot(Pine, 6), T(Loc.Primary.Text, FCaption, Ink, true)) : new Border()), V(2, name, spec), 6),
                    lit ? CardFill : Inset, 14, 8, primary ? Pine : lit ? P.ShellEdge : P.InsetEdge);
                screen.Height = s.Height > 0 ? Math.Max(96, 118d * s.Height / max) : 96; screen.VerticalAlignment = VerticalAlignment.Bottom;
                return ((double)Math.Max(1, s.Width == 0 ? max : s.Width), (Element)screen);
            }).ToArray());
            panel.Children.Add(map);
            panel.Children.Add(M(Unified ? Loc.SingleDisplayRevertsIn15SecondsUnless.Text : Loc.ScaledByResolutionSingleDisplay.Text, P.Muted));
        }
        bool locked = Unified && LockReason(d, CapabilityId.DisplayTopology) != null;
        if (!locked) panel.Children.Add(Presets(d, top));
        else panel.Children.Add(Tag(Loc.LayoutIsReadOnly.Text));
        foreach (var s in top.Outputs.OrderByDescending(s => layout.Screens[s.Id].Enabled).ThenByDescending(s => layout.Primary == s.Id))
        {
            var x = layout.Screens[s.Id];
            var actions = H(6);
            if (!locked && x.Enabled && s.HdrSupported)
                actions.Children.Add(Choice(x.Hdr ? Loc.StudioHDROn.Text : Loc.HDROff.Text, x.Hdr, () => Put(d, new SetHdr(s.Id, !x.Hdr))));
            if (!locked && full && layout.Primary != s.Id)
            {
                actions.Children.Add(Btn(x.Enabled ? Loc.Disconnect.Text : Loc.More.Text, () => Put(d, new SetLayout(layout with
                {
                    Screens = layout.Screens.SetItem(s.Id, new ScreenState(!x.Enabled, false))
                }))));
                if (x.Enabled) actions.Children.Add(Btn(Loc.SetPrimary.Text, () => Put(d, new SetLayout(layout with { Primary = s.Id }))));
            }
            else actions.Children.Add(Tag(!x.Enabled ? Loc.Inactive.Text : layout.Primary == s.Id ? Loc.Primary.Text : Loc.More.Text));
            panel.Children.Add(Pair(H(12, Icon("\uE7F4", 20, x.Enabled ? Ink : P.Muted),
                V(2, T(s.Model, FBody, x.Enabled ? Ink : Slate, true), M(!x.Enabled && s.Width == 0 ? Loc.Inactive.Text : $"{s.Width} × {s.Height}  ·  {s.Hz} Hz", Slate))), actions));
            if (x.Enabled && MonitorFor(s) is { } monitor && monitor.Find<DisplayDdc>()?.Items.GetValueOrDefault((byte)0x10) is { } brightness)
                panel.Children.Add(Columns(12, (0, Icon("\uE706", 16, Slate)), (1, VcpEdit(monitor, brightness, false))));
        }
        if (Unified)
        {
            if (!full && With<DisplayDdc>()?.Find<DisplayDdc>() is { Items.Count: > 0 } ddc)
            {
                var details = ddc.Items.Values.Where(v => v.Code is 18 or 96 or 98).OrderBy(v => v.Code)
                    .Select(v => (v.Code == 96 ? Loc.DeckConsoleInput.Text : v.Label) + " " + DisplayMenu.Value(ddc, v.Code, v.Value) + (v.Code is 18 or 98 ? "%" : ""));
                panel.Children.Add(M(string.Join("    ·    ", details), P.Muted));
            }
            if (With<DisplayDdc>()?.Find<DisplayDdc>()?.Items.Count == 0) panel.Children.Add(Tag(Loc.NoDisplaySettingsReturned.Text));
        }
        return panel;
    }
    Element VcpEdit(Device d, Vcp v, bool island)
    {
        var ddc = d.Find<DisplayDdc>()!;
        var why = VcpBlocked(d, ddc, v.Code);
        string Format(int n) => v.Code is DisplayMenu.Brightness or DisplayMenu.Contrast or (byte)DisplayTuning.Volume ? n + "%" : DisplayMenu.Value(ddc, v.Code, n);
        if (why != null) return Reading(() => Item(d.Id, v.Code) is { } now ? Format(now.Value) : Loc.NotRead.Text, FSmall, island ? P.IslandSecondary : Slate, false);
        var options = DisplayMenu.Options(ddc, v.Code);
        if (!options.IsEmpty) return Picker(options, n => n == v.Value, n => Put(d, DisplayMenu.Command(v.Code, n)), true, DisplayMenu.Label(v));
        return Level(d.Id, "", () => Item(d.Id, v.Code)?.Value, (int)v.Range.Min, (int)v.Range.Max, true,
            n => Put(d, DisplayMenu.Command(v.Code, n)), Format, step: (int)Math.Max(1, v.Range.Step), island: island, spoken: DisplayMenu.Label(v));
    }

    Element Matrix(Device d, DisplayDdc ddc)
    {
        var body = V(10, Pair(T(Loc.IndividualControls.Text, FBody, Ink, true), M(d.Model, Slate)));
        var diagnostics = ddc.Diagnostics.ToList();
        if (ddc.ReadError is int error) diagnostics.Add(Loc.DXVA20xUnreadItemsStayLocked.Format($"{error:X8}"));
        diagnostics.AddRange(ddc.Items.Values.OrderBy(x => x.Code).Select(x => $"{DisplayMenu.Label(x)} · 0x{x.Code:X2} · {x.Value} / {x.Range.Max}"));
        if (diagnostics.Count > 0) body.Children.Add(Details("raw-ddc-" + d.Id, Loc.TechnicalDetails.Text, () => Lines(diagnostics)));
        if (Unified && ddc.Items.IsEmpty)
        {
            body.Children.Add(M(Loc.BrightnessContrastInputVolumeAndPowerUnavailable.Text, Slate));
            return body;
        }
        foreach (var v in ddc.Items.Values.OrderBy(x => x.Code))
        {
            bool degraded = v.Health == Health.Degraded;
            void Mismatch()
            {
                fail(d.Id, CapabilityId.DisplayDdc, v.Code);
                Put(d, DisplayMenu.Command(v.Code, v.Value));
            }
            var why = VcpBlocked(d, ddc, v.Code);
            var label = T(DisplayMenu.Label(v), FSmall);
            label.Width = 146;
            body.Children.Add(Columns(14, (0, label), (0, Tag(degraded ? Loc.Degraded.Text : why ?? Loc.ReadWrite.Text, fg: degraded ? Red : P.Muted)),
                (1, VcpEdit(d, v, false)), (0, Unified ? new Border() : Btn(Loc.MismatchTest.Text, Mismatch, height: 28, enabled: why == null))));
        }
        if (Unified)
        {
            foreach (var (code, name) in new[] { (16, Loc.DisplayConsoleBrightness.Text), (18, Loc.Contrast.Text), (96, Loc.DisplayConsoleInput.Text), (98, Loc.Volume.Text), (214, Loc.Power.Text) })
                if (!ddc.Items.ContainsKey((byte)code))
                    body.Children.Add(Pair(T(name, FSmall, Slate), Tag(Loc.ReadbackUnavailable.Text)));
        }
        return body;
    }
}
