namespace UniHub.UI;

// The workbench: the selected device on the left, the four things people reach for every day and the temperatures on the right.
public sealed partial class MainWindow
{
    const int HistoryLength = 90;

    Element Desktop()
    {
        Device? Current() => state.Devices.GetValueOrDefault(focus) is { } current &&
            FirstScreenPolicy.CanView(state, current) && !FirstScreenPolicy.HiddenTv(state, current)
                ? current : FirstScreenPolicy.Create(state).Primary.FirstOrDefault();
        var island = Area(() => Current() is { } d
            ? (d.Id, Shape(d.Id), Look(d.Id), Fans(d.Id), ConflictProcesses(d.Id), UiPolicy.Pending(d), FirstScreenPolicy.Name(d))
            : ("", "", "", "", "", null, string.Join("|", FirstScreenPolicy.Create(state).Discovered.Select(FirstScreenPolicy.Name))), () =>
        {
            if (Current() is not { } selected)
            {
                var found = FirstScreenPolicy.Create(state).Discovered;
                var empty = V(12, Heading(found.Length == 0 ? Loc.ConnectedDevices.Text : Loc.Discovered.Text));
                foreach (var d in found) empty.Children.Add(T(FirstScreenPolicy.Name(d), FBody, Ink, true));
                if (found.Length == 0) empty.Children.Add(Wrap(Loc.NoDeviceSettings.Text, FSmall, Slate));
                return Box(empty);
            }
            var view = Island(selected);
            Motion.Enter(view, 8);
            return view;
        });
        // The two lower cards share a baseline even when the ruler appears or a display disconnects.
        static Element Surface(Element card, double radius)
        {
            if (P.Dark) return card;
            var shadow = Lift(radius);
            shadow.Opacity = .35;
            return new Grid { Children = { shadow, card } };
        }
        static Grid Column(Element upper, Element lower, double radius = 22)
        {
            var column = new Grid { RowSpacing = LayoutPlan.Gap };
            column.RowDefinitions.Add(new() { Height = GridLength.Auto });
            column.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
            var bottom = Surface(lower, 22);
            Grid.SetRow(bottom, 1);
            column.Children.Add(Surface(upper, radius));
            column.Children.Add(bottom);
            return column;
        }
        return Columns(18, (60, Column(island, DeskLights(), 26)), (40, Column(QuickCard(), VitalsCard())));
    }

    // The main reading keeps the same slot when the device is asleep.
    static Border Core(string caption, Element reading, Element? aside = null)
    {
        var text = V(6, H(7, Dot(P.HeroMark, 5), T(caption, FSmall, P.HeroSecondary)), reading);
        var core = Box(aside == null ? text : Pair(text, aside, 18), P.Core, 20, 0, P.CoreEdge);
        core.Padding = new(22, 14, 22, 16);
        core.VerticalAlignment = VerticalAlignment.Center;
        return core;
    }
    // Secondary cards in the gallery use the standard slot without a marker.
    static Border CardCore(string caption, Func<string, Element> reading, Element? aside = null)
    {
        if (P.Dark) return Core(caption, reading(P.HeroText), aside);
        var text = V(6, T(caption, FSmall, Slate), reading(Ink));
        var core = Box(aside == null ? text : Pair(text, aside, 18), Inset, 20, 0, P.InsetEdge);
        core.Padding = new(22, 14, 22, 16);
        return core;
    }
    TextBlock CoreValue(Func<string> read, double size = 0, bool mono = true, string? color = null)
    {
        var text = T("", size == 0 ? plan.Hero : size, color ?? P.HeroText, true, mono);
        binder.Bind(read, v => text.Text = v);
        return text;
    }
    static TextBlock CoreUnit(string unit) => T(unit, 17, P.HeroSecondary, true);
    Element Datum(string name, Func<string> read)
    {
        var value = T("", 19, P.IslandText, true);
        binder.Bind(read, v => value.Text = v);
        return V(4, T(name, FSmall, P.IslandSecondary), value);
    }
    static Border IslandRule() => new() { Height = 1, Background = B(P.IslandRule) };

    string ConflictProcesses(string id) => state.Devices.TryGetValue(id, out var d) ? UiPolicy.Conflicts(d, state) : "";
    Element ConflictNote(string processes) =>
        Wrap(Loc.ConflictMessage(processes, state.Conflicts), FSmall, Amber);

    Border Island(Device d)
    {
        var dot = Dot(Status(d), 8);
        binder.Bind(() => state.Devices.GetValueOrDefault(d.Id) is { } now ? Status(now) : Gray, c => dot.Background = B(c));
        var header = Pair(Columns(12, (0, dot), (1, V(1, T(FirstScreenPolicy.Name(d), 19, P.IslandText, true), T(d.Category == DeviceCategory.Deck ? FormTitle(d) : DeviceName(d), FCaption, P.IslandSecondary)))),
            H(8, HandleAction(d, true), Btn(H(9, T(Loc.FineTune.Text, FSmall, P.OnIslandAction, true), Icon("\uE72A", 13, P.OnIslandAction)),
                () => Navigate("focus", d.Id), P.IslandAction, island: true)));
        var body = IslandBody(d);
        if (d.Handle != HandleState.Acquired || !d.Connected)
        {
            body.IsHitTestVisible = false;
            if (P.Dark) body.Opacity = .58;
        }
        var content = V(22, header, body);
        BuildImageActions(content, d);
        BuildExperimentalBanner(content, d);
        if ((d.Category == DeviceCategory.Audio || d.Category == DeviceCategory.Keyboard && !d.Connected) && UiPolicy.Pending(d) is { } notice)
            content.Children.Insert(1, Wrap(notice, FSmall, P.IslandSecondary));
        if (ConflictProcesses(d.Id) is { Length: > 0 } conflicts) content.Children.Insert(1, ConflictNote(conflicts));
        content.VerticalAlignment = VerticalAlignment.Top;
        var panel = Box(content, P.Island, 26, 26, P.IslandEdge);
        panel.VerticalAlignment = VerticalAlignment.Top;
        return panel;
    }

    Element IslandBody(Device d) => d.Category switch
    {
        DeviceCategory.Pointer when d.Find<Dpi>() is { } dpi && FirstScreenPolicy.ValidDpi(dpi) &&
            d.Capabilities[dpi.Id].Health == Health.Healthy => PointerIsland(d),
        DeviceCategory.Pointer when d.Find<Battery>() != null => Core(Loc.DesktopBattery.Text,
            CoreValue(() => Cap<Battery>(d.Id) is { } battery ? $"{battery.Percent}%" : Loc.Pending.Text)),
        DeviceCategory.Pointer => Core(Loc.Mouse.Text, Wrap(UiPolicy.Pending(d) ?? Loc.ReadbackUnavailable.Text, FBody, P.HeroText)),
        DeviceCategory.Keyboard when d.Find<RapidTrigger>() != null => KeyboardIsland(d),
        DeviceCategory.Keyboard when d.Find<OnboardRemap>() is { } map => Fresh(() => Mechanical(d, Cap<OnboardRemap>(d.Id) ?? map), d.Id),
        DeviceCategory.Audio => HeadsetIsland(d),
        DeviceCategory.Display when d.Find<DisplayNetworkControl>() == null => DisplayIsland(d),
        DeviceCategory.Gpu or DeviceCategory.System when d.Find<Telemetry>() != null => HostIsland(d),
        _ => PlainIsland(d)
    };

    Element PointerIsland(Device d)
    {
        var id = d.Id;
        int Active() => Cap<Dpi>(id) is { } x && FirstScreenPolicy.ValidDpi(x) ? x.Stages[x.ActiveIndex] : 0;
        var dpi = d.Find<Dpi>();
        bool can = !ReadOnly && dpi != null && LockReason(d, dpi.Id) == null;
        var value = CoreValue(() => Cap<Dpi>(id) == null ? "—" : $"{Active():N0}");
        var body = V(18, Columns(24, (0, Art(d, 132, 190, MouseArt, true)), (1, V(16,
            Core(Loc.DesktopSensitivity.Text, dpi == null ? value : Baseline(10, value, CoreUnit("DPI")), LiveStage(id)),
            Even(14, Datum(Loc.DesktopBattery.Text, () => Cap<Battery>(id) is { } b ? b.Percent + "%" + (b.Charging ? Loc.DesktopCharging.Text : "") : Loc.Pending.Text),
                Datum(Loc.PollingRate.Text, () => Cap<PollingRate>(id) is { } r ? $"{r.Hz} Hz" : Loc.Pending.Text),
                Datum(Loc.Firmware.Text, () => Cap<FirmwareHealth>(id)?.Version ?? Loc.Pending.Text))))));
        if (dpi != null && can)
        {
            void Set(double x) { if (Cap<Dpi>(id) is { } now && FirstScreenPolicy.ValidDpi(now)) Put(d, new SetDpiAxes(now.ActiveIndex, (int)x, now.Y(now.ActiveIndex) == now.Stages[now.ActiveIndex] ? (int)x : now.Y(now.ActiveIndex))); }
            var ruler = Track(Active(), (double)dpi.Range.Min, (double)dpi.Range.Max, 1, Set, true, true, x => value.Text = $"{x:N0}");
            ruler.SmallChange = 50;
            NameOf(ruler, "DPI");
            // Another stage is another setting, so the ruler follows it even while the first write is still on its way.
            binder.Bind(Active, v => { ruler.Show(v); value.Text = $"{v:N0}"; }, lane: id, held: () => ruler.Held);
            body.Children.Add(ruler);
            body.Children.Add(Area(() => string.Join("|", Cap<Dpi>(id)?.Stages ?? []), () => Strip(id, (Cap<Dpi>(id) ?? dpi).Stages.Select((v, i) => (i, $"{v:N0}")).ToArray(),
                () => Cap<Dpi>(id)?.ActiveIndex, i => Put(d, new SelectDpiStage(i)), island: true), lane: id));
        }
        else body.Children.Add(T(dpi == null ? UiPolicy.Pending(d) ?? Loc.ReadbackUnavailable.Text : Loc.DesktopReadOnly.Text, FSmall, P.IslandSecondary));
        if (d.Find<ReceiverIndicators>() != null)
            body.Children.Add(Area(() => Cap<ReceiverIndicators>(id), () => Columns(20, (0, V(2, T(Loc.DesktopReceiverLEDs.Text, FSmall, P.IslandSecondary), T(Loc.LeftCenterRight.Text, FCaption, P.IslandSecondary))),
                (1, Cap<ReceiverIndicators>(id) is { } r ? ReceiverLeds([r.Left, r.Middle, r.Right], true) : new Border()))));
        else if (d.Find<PollingRate>() is { } rate)
            body.Children.Add(Columns(14, (0, T(Loc.PollingRate.Text, FSmall, P.IslandSecondary)), (1, RateStrip(d, rate, true))));
        return body;
    }
    Element LiveStage(string id)
    {
        var text = T("", FSmall, P.HeroSecondary, true);
        binder.Bind(() => Cap<Dpi>(id) is { } x ? Loc.Stage.Format(x.ActiveIndex + 1, x.Stages.Length) : "", v => text.Text = v);
        return text;
    }
    static string Hertz(int hz) => hz >= 1000 ? $"{hz / 1000}K" : $"{hz}";
    Border RateStrip(Device d, PollingRate rate, bool island = false) => Strip(d.Id, rate.Options.Select(hz => (hz, Hertz(hz))).ToArray(),
        () => Cap<PollingRate>(d.Id)?.Hz, hz => Put(d, new SetPollingRate(hz)), LockReason(d, rate.Id) == null, island);

    Element KeyboardIsland(Device d)
    {
        var id = d.Id;
        var body = V(20, Art(d, 520, 190, () => KeyboardArt(KeyColor(d), d.Find<StaticBrightness>()?.Percent ?? 60, 170), true),
            Core(Loc.GlobalActuation.Text, Baseline(10, CoreValue(() => Cap<RapidTrigger>(id) is { } rt ? $"{rt.Settings.Default.Actuation:F2}" : "—"), CoreUnit("mm")),
                ReadingOn(() => Cap<ProfileSlot>(id) is { } slot ? Loc.Profile.Format(slot.Current, slot.Count) : (Cap<OnboardProfile>(id) is { } p ? Loc.Profile.Format(p.Slot, p.Count) : ""))),
            Even(14, Datum(Loc.PollingRate.Text, () => Cap<PollingRate>(id) is { } r ? $"{r.Hz} Hz" : Loc.Pending.Text), Datum(Loc.DesktopRapidTrigger.Text, () => OnOff(Cap<RapidTrigger>(id)?.Settings.Enabled)),
                Datum("Speed Tap", () => OnOff(Cap<RapidTrigger>(id)?.SocdEnabled)), Datum(Loc.FnMode.Text, () => OnOff(Cap<ProfileSlot>(id)?.FnMode))));
        if (d.Find<StaticBrightness>() is { } light)
            body.Children.Add(Level(id, Loc.DesktopBrightness.Text, () => Cap<StaticBrightness>(id)?.Percent, 0, 100, LockReason(d, light.Id) == null,
                n => Put(d, new SetStaticBrightness(n)), n => $"{n}%", island: true));
        return body;
    }
    TextBlock ReadingOn(Func<string> read)
    {
        var text = T("", FSmall, P.HeroSecondary);
        binder.Bind(read, v => text.Text = v);
        return text;
    }

    Element HeadsetIsland(Device d)
    {
        const double labelWidth = 82;
        var id = d.Id;
        var facts = V(16, Core(Loc.CurrentMode.Text, CoreValue(() => Cap<Anc>(id) is { } a ? AncName(a.Mode) : Loc.Pending.Text, 40, false),
                ReadingOn(() => Cap<Battery>(id) is { } b ? Loc.DesktopBatteryLabel.Format(b.Percent) + (b.Charging ? Loc.DesktopCharging.Text : "") : Loc.BatteryPending.Text)), NoiseStrip(d, true));
        if (d.Find<AmbientSound>() is { } ambient)
            facts.Children.Add(Level(id, Loc.Ambient.Text, () => Cap<AmbientSound>(id)?.Level, 1, 20, LockReason(d, ambient.Id) == null,
                n => { if (Cap<AmbientSound>(id) is { } now) Put(d, new SetAmbientSound(n, now.VoiceFocus)); }, n => $"{n} / 20", nameWidth: labelWidth, island: true));
        if (d.Find<Sidetone>() is { } tone)
            facts.Children.Add(Level(id, Loc.Sidetone.Text, () => Cap<Sidetone>(id)?.Level, 0, 10, LockReason(d, tone.Id) == null, n => Put(d, new SetSidetone(n)), n => n == 0 ? Loc.Off.Text : $"{n} / 10", nameWidth: labelWidth, island: true));
        if (d.Find<AudioBalance>() is { } mix)
            facts.Children.Add(Level(id, Loc.DesktopGameChat.Text, () => Cap<AudioBalance>(id)?.GameChat, 0, 100, LockReason(d, mix.Id) == null, n => Put(d, new SetBalance(n)), n => $"{100 - n} / {n}",
                nameWidth: labelWidth, step: Math.Max(1, mix.Step), center: 50, island: true));
        return Columns(26, (0, Art(d, 200, 250, HeadsetArt, true)), (1, facts));
    }

    static string AncName(AncMode mode) => mode switch { AncMode.Off => Loc.Off.Text, AncMode.Ambient => Loc.Ambient.Text, _ => Loc.ANC.Text };
    static (AncMode, string)[] NoiseModes => [(AncMode.NoiseCancel, Loc.ANC.Text), (AncMode.Ambient, Loc.Ambient.Text), (AncMode.Off, Loc.Off.Text)];
    Border NoiseStrip(Device d, bool island = false) => Strip(d.Id, NoiseModes, () => Cap<Anc>(d.Id)?.Mode, mode => Put(d, new SetAnc(mode)),
        d.Find<Anc>() is { } anc && LockReason(d, anc.Id) == null, island);

    Element DisplayIsland(Device d)
    {
        var id = d.Id;
        Screen? Output() => state.Devices.GetValueOrDefault(id) is { } now ? OutputOf(now) : null;
        var body = V(20, Art(d, 420, 230, () => new Viewbox { Child = new MonitorArt(d.Model).View, Height = 230, Width = 420 }, true),
            Core(Loc.Signal.Text, Baseline(12, CoreValue(() => Output() is { Width: > 0 } s ? $"{s.Width} × {s.Height}" : Loc.Inactive.Text, 38), CoreValue(() => Output() is { Width: > 0 } s ? $"{s.Hz} Hz" : "", 20))));
        body.Children.Add(BrightnessRow(d, true));
        return body;
    }
    // Brightness of one monitor. Without a lit screen or a reading it says so instead of showing a made-up level.
    Element BrightnessRow(Device d, bool island = false) => Area(() => BrightnessReason(d.Id), () =>
    {
        var why = BrightnessReason(d.Id);
        if (why != null || Item(d.Id, DisplayMenu.Brightness) is not { } item) return T(why ?? Loc.BrightnessUnavailable.Text, FSmall, island ? P.IslandSecondary : Slate);
        return Columns(12, (0, Icon("\uE706", 16, island ? P.IslandSecondary : Slate)), (1, Level(d.Id, "", () => Cap<DisplayDdc>(d.Id)?.Items.GetValueOrDefault(DisplayMenu.Brightness)?.Value,
            (int)item.Range.Min, (int)item.Range.Max, true, n => Put(d, new SetVcp(DisplayMenu.Brightness, n)), n => $"{n}%", island: island, spoken: Loc.DesktopBrightnessLabel.Text)));
    }, lane: d.Id);

    string? BrightnessReason(string id)
    {
        if (state.Devices.GetValueOrDefault(id) is not { } d || d.Find<DisplayDdc>() is not { } display)
            return Loc.BrightnessUnavailable.Text;
        if (display.ReadError != null && !display.Items.ContainsKey(DisplayMenu.Brightness) && Lit(d))
            return Loc.CheckBrightness.Text;
        return VcpBlocked(d, display, DisplayMenu.Brightness);
    }

    Element HostIsland(Device d)
    {
        bool gpu = d.Category == DeviceCategory.Gpu;
        var id = d.Id;
        var unit = CoreUnit("");
        var power = CoreValue(() => UiPolicy.PowerReading(Now(d)) is { } m ? Number(m) : "—", 28);
        binder.Bind(() => UiPolicy.PowerReading(Now(d))?.Unit ?? "", u => unit.Text = u);
        var body = V(18, Core(gpu ? Loc.CoreTemp.Text : Loc.CPUTctl.Text,
            Baseline(8, CoreValue(() => UiPolicy.Temperature(Now(d)) is { } m ? Number(m) : "—"), CoreUnit("°C")),
            Baseline(6, power, unit)));
        (string Name, string[] Keys)[] facts = gpu ? [(Loc.CoreClock.Text, ["clock"]), (Loc.VRAMUsed.Text, ["vram"]), (Loc.VRAMClock.Text, ["memoryClock"]), (Loc.DataFanSpeed.Text, ["fanRpm"])]
            : [(Loc.VRM.Text, ["vrm"]), (Loc.Pump.Text, ["pump.1"]), (Loc.Coolant.Text, ["T_SENSOR", "water"]), (Loc.SSD.Text, ["nvme"])];
        var shown = facts.Where(f => Pick(d, f.Keys) != null).ToArray();
        if (shown.Length > 0) body.Children.Add(Even(14, shown.Select(f => Datum(f.Name, () => Pick(state.Devices.GetValueOrDefault(id), f.Keys) is { } m ? $"{Number(m)} {m.Unit}" : "—")).ToArray()));
        if (gpu) body.Children.Insert(0, Art(d, 420, 160, GpuArt, true));
        else body.Children.Insert(0, Art(d, 190, 104, BoardArt, true));
        if (d.Find<FanCurve>() is { } fans)
        {
            body.Children.Add(IslandRule());
            foreach (int i in FanIndexes(d, fans).Take(gpu ? 3 : 5)) body.Children.Add(FanRow(d, i, true));
            body.Children.Add(FanGuard(d, true));
        }
        return body;
    }

    Element PlainIsland(Device d)
    {
        if (d.Find<DisplayNetworkControl>() is { } tv)
            return Core(Loc.NetworkTV.Text, T(ConsoleLabels.TvState(tv.Status), 28, P.HeroText, true));
        if (d.Find<Lighting>() is { } light)
            return light.Memory != null ? Core(Loc.RAMLighting.Text, T(light.Memory.Mode, 28, P.HeroText, true), T(Loc.DesktopModules.Format(light.Memory.Count), FSmall, P.HeroSecondary))
                : V(18, Core(Loc.DynamicLighting.Text, T(Loc.LEDs.Format(LampCount(d)), 28, P.HeroText, true)), Fresh(() => LampMatrix(LampCount(d), lampPreview.GetValueOrDefault(d.Id), 150), d.Id));
        if (d.Find<GamepadTuning>() is { } pad)
            return V(20, Core(Loc.VibrationStrength.Text, Baseline(8, CoreValue(() => $"{Cap<GamepadTuning>(d.Id)?.Vibration}"), CoreUnit("%")), T(d.Find<Battery>() is { } b ? Loc.DesktopBatteryLabel.Format(b.Percent) : "", FSmall, P.HeroSecondary)),
                Level(d.Id, Loc.Vibration.Text, () => Cap<GamepadTuning>(d.Id)?.Vibration, 0, 100, LockReason(d, pad.Id) == null, n => { if (Cap<GamepadTuning>(d.Id) is { } g) Put(d, new SetGamepad(g.LeftDeadZone, g.RightDeadZone, n)); }, n => $"{n}%", island: true));
        if (d.Category == DeviceCategory.Deck) return V(14, AccessoryArt(d), T(FormTitle(d), FBody, P.IslandText, true));
        return Core(DeviceName(d), T(Humanize(d.Label) is { Length: > 0 } l ? l : d.Label, 26, P.HeroText, true));
    }

    // ---- Everyday controls ----

    Element DeskLights()
    {
        var header = Pair(Heading(Loc.LightsDevices.Text), Btn(Loc.LightingStudio.Text, () => Navigate("lighting"), Clear, height: 28, pad: 4));
        static Element Fact(string glyph, string label, TextBlock value) =>
            Columns(12, (0, Icon(glyph, 20, Slate)), (1, V(3, T(label, FCaption, Slate), value)));
        var board = T("", 18, Ink, true);
        var memory = T("", 18, Ink, true);
        var devices = T("", 18, Ink, true);
        binder.Bind(() => Appearance.DesktopStatus(state.Devices.Values.Where(d => !FirstScreenPolicy.IdentificationOnly(d))),
            s => (board.Text, memory.Text, devices.Text) = s);
        var facts = Even(10, Fact("\uE964", Loc.BoardZones.Text, board), Fact("\uE950", Loc.RAMLighting.Text, memory), Fact("\uE772", Loc.Devices.Text, devices));
        bool Available() => !ReadOnly && state.Devices.Values.Any(d => d.Capabilities.Values.Any(s =>
            (s.Value is UniHub.Shared.Lighting or Rgb or StaticBrightness || s.Value is KeyboardMatrix && Effects(d)) && LockReason(d, s.Value.Id) == null));
        var actions = Area(() => (Available(), LightScope(ThemePalette.MintRgb)), () =>
        {
            bool can = Available();
            var controls = Even(10,
                Btn(H(8, Dot(Mint, 7), T(Loc.PineGreen.Text, FSmall, can ? Ink : P.DisabledText(false), true)), () => ApplyAllLights(ThemePalette.MintRgb), enabled: can),
                Btn(Loc.DesktopBlackout.Text, BlackoutAll, enabled: can),
                Btn(Loc.RestoreLighting.Text, RestoreAllLights, enabled: can && RestorePlan().Any(item => item.Patch != null)));
            ToolTipService.SetToolTip(controls, LightScope(ThemePalette.MintRgb));
            return controls;
        });
        var layout = new Grid { RowSpacing = 12 };
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        Grid.SetRow(facts, 1);
        Grid.SetRow(actions, 2);
        layout.Children.Add(header);
        layout.Children.Add(facts);
        layout.Children.Add(actions);
        var card = Box(layout);
        card.Padding = new(24, 16, 24, 18);
        return card;
    }

    Element QuickCard()
    {
        Element Block(string name, Element control, Element? aside = null) => V(7, Pair(T(name, FSmall, Slate, true), aside ?? new Border()), control);
        string? First<C>() where C : Capability => With<C>()?.Id;
        Device? Headset() => Devices.FirstOrDefault(d => d.Category == DeviceCategory.Audio && !FirstScreenPolicy.IdentificationOnly(d));
        var rows = V(16, Heading(Loc.QuickControls.Text));
        rows.Children.Add(Area(() => First<Anc>() is { } id ? Shape(id) : Headset()?.Label ?? "", () =>
            Block(Loc.ANC.Text, With<Anc>() is { } head ? NoiseStrip(head) : T(Headset() is { } audio ? UiPolicy.Pending(audio) ?? Loc.HeadsetUnavailableControlsPaused.Text : Loc.NoHeadset.Text, FSmall, Slate),
                With<Anc>() is { } h && h.Find<Battery>() != null ? Reading(() => Cap<Battery>(h.Id) is { } b ? $"{b.Percent}%" : "", FCaption, Slate, false) : null)));
        rows.Children.Add(Area(() => (epoch, First<AudioRouting>() is { } id ? Shape(id) + Ports(id) : ""), () => Block(Loc.DefaultAudio.Text, QuickAudio())));
        rows.Children.Add(Area(() => string.Join("|", Devices.Where(d => d.Find<DisplayDdc>() != null).Select(d => d.Id)), () =>
        {
            var screens = Devices.Where(d => d.Find<DisplayDdc>() != null).ToArray();
            return screens.Length == 0 ? Block(Loc.DesktopBrightnessLabel.Text, T(Loc.NoAdjustableDisplays.Text, FSmall, Slate))
                : V(10, screens.Select(s => Block(screens.Length > 1 ? Loc.DesktopBrightnessLabelText.Text + FirstScreenPolicy.Name(s) : Loc.DesktopBrightnessLabel.Text, BrightnessRow(s))).ToArray());
        }));
        rows.Children.Add(Area(() => (string.Join("|", state.Scenes.Select(s => (s.Id, s.Name, SceneIssue(s), SceneScope(s)))), state.ActiveScene, state.DisplayConfirmationDeadline == null, ReadOnly), () => Block(Loc.Scenes.Text, QuickScenes(),
            state.ActiveScene == null ? T(Loc.DesktopInactive.Text, FCaption, Slate) :
            H(10, StatusLine(Loc.Reported(state.Scenes.FirstOrDefault(s => s.Id == state.ActiveScene)?.Name ?? Loc.Scenes.Text).Split(" · ")[0] + " · " + Loc.Active.Text, Mint),
                Btn(Loc.Restore.Text, () => Send(new RevertScene()), height: 28, pad: 12, enabled: !ReadOnly)))));
        var card = Box(rows, pad: 20);
        card.VerticalAlignment = VerticalAlignment.Top;
        return card;
    }
    string Ports(string id) => Cap<AudioRouting>(id) is { } a ? $"{a.PolicyConfigEnabled}|{string.Join("|", UiPolicy.Playback(a).Select(e => (e.Id, e.Label, e.SoftLimit, e.DefaultSwitchRestriction, e.ReadbackFailed)))}|{a.DefaultEndpoint}" : "";

    Element QuickAudio()
    {
        if (With<AudioRouting>() is not { } d || d.Find<AudioRouting>() is not { } a) return T(Loc.NoPlaybackDevices.Text, FSmall, Slate);
        var ports = UiPolicy.Playback(a);
        if (ports.Length == 0) return T(Loc.NoPlaybackDevices.Text, FSmall, Slate);
        var picker = Picker(ports.Select(p => (p.Id, UiPolicy.ProtectedOutput(p) ? Loc.WindowsOnly.Format(p.Label) : p.Label)).ToArray(),
            x => x == a.DefaultEndpoint, x => Put(d, new PatchEndpoint(x, MakeDefault: true)),
            a.PolicyConfigEnabled && Blocked(d, a.Id) == null, Loc.DefaultAudio.Text, Loc.SelectPlaybackDevice.Text);
        var controls = V(8, picker);
        if (ports.FirstOrDefault(p => p.Id == a.DefaultEndpoint) is { } active) controls.Children.Add(Volume(d, active, false));
        if (ports.Any(UiPolicy.ProtectedOutput))
            controls.Children.Add(Pair(Wrap(Loc.ProtectedAudio.Text, FCaption, Slate), ProtectedRoute()));
        return controls;
    }

    Element QuickScenes()
    {
        var scenes = state.Scenes.Take(6).ToArray();
        if (ReadOnly || scenes.Length == 0) return T(ReadOnly ? Loc.ReadOnlyScenesLocked.Text : Loc.NoScenes.Text, FSmall, Slate);
        return Cells(scenes.Length == 4 ? 2 : Math.Min(3, scenes.Length), 8, scenes.Select(s =>
        {
            bool active = state.ActiveScene == s.Id;
            var key = Btn(Loc.Reported(s.Name).Split(" · ")[0], () => Send(active ? new RevertScene() : new ApplyScene(s.Id)), pad: 10);
            key.CornerRadius = new(11);
            key.Choose(active, quietSlot: true);
            NameOf(key, Loc.Reported(s.Name) + (active ? Loc.ActiveClickToRestore.Text : ""));
            if (!active && !P.Dark) key.HoverFill = P.Card;
            var issue = SceneIssue(s);
            key.IsEnabled = active || issue == null;
            var cell = V(2, key);
            if (!active && issue != null && state.ActiveScene == null) cell.Children.Add(Wrap(issue, FCaption, Slate));
            ToolTipService.SetToolTip(cell, SceneScope(s));
            return (Element)cell;
        }));
    }

    // ---- Temperatures ----

    // One point per reading, whichever page is open.
    void RecordHistory()
    {
        foreach (var d in state.Devices.Values)
        {
            if (UiPolicy.Temperature(d) is not { } metric) continue;
            if (!history.TryGetValue(d.Id, out var list)) history[d.Id] = list = [];
            list.Add((double)metric.Value);
            if (list.Count > HistoryLength) list.RemoveAt(0);
        }
    }

    Element VitalsCard() => Area(() => string.Join("|", Devices.Where(d => d.Category is DeviceCategory.Gpu or DeviceCategory.System && d.Find<Telemetry>() != null).Select(d => d.Id)), () =>
    {
        var body = V(14, Pair(Heading(Loc.Temperature.Text), LiveStatus(Source)));
        foreach (var d in Devices.Where(d => d.Category is DeviceCategory.Gpu or DeviceCategory.System && d.Find<Telemetry>() != null))
        {
            var id = d.Id;
            bool gpu = d.Category == DeviceCategory.Gpu;
            Device? Now() => state.Devices.GetValueOrDefault(id);
            var trend = new Trend(() => history.GetValueOrDefault(id) ?? [], 52, HistoryLength);
            binder.Each(trend.Update);
            var open = Btn(Icon("\uE76C", 11, Slate), () => Navigate("focus", id), Clear, width: 34, pad: 0);
            NameOf(open, Loc.Open.Text + DeviceName(d));
            var values = V(2, T(gpu ? Loc.GPU.Text : Loc.CPU.Text, FCaption, Slate),
                Baseline(4, Reading(() => UiPolicy.Temperature(Now()) is { } m ? Number(m) : "—", 24, mono: true), T("°C", FCaption, Slate)),
                Reading(() => UiPolicy.PowerReading(Now()) is { } w ? UiPolicy.TelemetryText(w) : "", FCaption, Slate, false, true));
            values.Width = 92;
            body.Children.Add(Columns(10, (0, values), (1, trend.View), (0, open)));
        }
        if (body.Children.Count == 1) body.Children.Add(T(Loc.TemperatureUnavailable.Text, FSmall, Slate));
        return Box(body, pad: 20);
    });
}
