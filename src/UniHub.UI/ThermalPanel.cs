namespace UniHub.UI;

// Fans, pump, power and temperature limits. Graphics card and motherboard share one bench.
public sealed partial class MainWindow
{
    readonly FanDrafts fanDrafts = new();

    static string[] FanKeys(Device d) => d.Category == DeviceCategory.Gpu ? ["fan", "fan2", "fan3"] :
        ["fan.1", "pump.1", "fan.2", "fan.3", "fan.4", "fan.5", "fan.6", "fan.7", "fan.8"];
    static bool IsPump(Device d, int index) => d.Category == DeviceCategory.System && index == 1;

    // Channels worth showing. Without any tachometer reading there is nothing to filter by, so every reported one stays.
    static int[] FanIndexes(Device d, FanCurve? fans)
    {
        var keys = FanKeys(d);
        bool measured = fans?.Channels.Any(c => c.Rpm != null) == true || keys.Any(k => FindMetric(d, k) != null);
        return Enumerable.Range(0, keys.Length).Where(i =>
        {
            var metric = FindMetric(d, keys[i]);
            var channel = fans?.Channels.ElementAtOrDefault(i);
            if (channel == null) return metric is { Value: > 0 } || d.Category == DeviceCategory.Gpu && metric != null;
            return d.Category == DeviceCategory.Gpu || !measured || (channel.Rpm ?? metric?.Value) > 0 || channel.FollowsTemperature || channel.TargetPercent != null;
        }).ToArray();
    }
    FanChannel? Channel(string id, int index) => Cap<FanCurve>(id)?.Channels.ElementAtOrDefault(index);
    static string FanName(Device d, FanChannel? channel, int index) => channel?.Name ?? (d.Category == DeviceCategory.Gpu ? Loc.Fan.Format(index + 1) : IsPump(d, index) ? Loc.Pump.Text : FindMetric(d, FanKeys(d)[index])?.Label ?? Loc.Fan.Format(index));
    static bool FanUnlocked(Device d) => d.Find<FanCurve>() is { } fans && LockReason(d, fans.Id) == null;
    static bool FanEditable(Device d, int index) => FanUnlocked(d) && d.Find<FanCurve>() is { Warning: null } fans && fans.Channels.ElementAtOrDefault(index) != null &&
        (d.Category == DeviceCategory.Gpu || (fans.Channels[index].Rpm ?? FindMetric(d, FanKeys(d)[index])?.Value) > 0);

    enum FanMode { Auto, Fixed, Curve }
    static FanMode ModeOf(FanChannel? c) => c == null ? FanMode.Auto : c.FollowsTemperature ? FanMode.Curve : c.TargetPercent != null ? FanMode.Fixed : FanMode.Auto;
    // Automatic control has no duty of our own, so no number and no knob is shown for it.
    static string FanState(FanChannel? c) => c == null ? Loc.DisplayConsoleReadOnly.Text : c.FollowsTemperature ? Loc.ThermalPanelFanCurve.Text : c.TargetPercent is int n ? Loc.Fixed.Format(n) : Loc.AutoControl.Text;

    // Which channels are listed and which of them can be driven. A fan that starts spinning joins the list.
    string Fans(string id) => state.Devices.GetValueOrDefault(id) is { } d ? string.Join(",", FanIndexes(d, d.Find<FanCurve>()).Select(i => $"{i}{(FanEditable(d, i) ? "+" : "")}")) : "";
    string Rpm(string id, int index) => Channel(id, index)?.Rpm is int rpm ? rpm.ToString() :
        state.Devices.GetValueOrDefault(id) is { } d && FindMetric(d, FanKeys(d)[index]) is { } m ? Number(m) : "—";

    // One line on the workbench: who controls the fan, and a slider only when we do.
    Element FanRow(Device d, int index, bool island)
    {
        var id = d.Id;
        string ink = island ? P.IslandText : Ink, muted = island ? P.IslandSecondary : Slate;
        return Area(() => (ModeOf(Channel(id, index)), state.Devices.GetValueOrDefault(id) is { } now && FanEditable(now, index), state.Devices.GetValueOrDefault(id) is { } x && FanUnlocked(x)), () =>
        {
            var now = state.Devices.GetValueOrDefault(id) ?? d;
            var channel = Channel(id, index);
            var mode = ModeOf(channel);
            bool editable = FanEditable(now, index);
            int min = IsPump(d, index) ? 40 : Math.Max(0, channel?.MinimumDuty ?? 30);
            var name = V(1, T(ControlDisplay.FanLabel(FanName(now, channel, index)), FBody, ink, true), H(4, Reading(() => Rpm(id, index), FCaption, muted, false, true), T("RPM", FCaption, muted)));
            name.Width = 104;
            Element middle = mode == FanMode.Fixed
                ? Level(id, "", () => Channel(id, index)?.TargetPercent, min, 100, editable, n => Put(d, new SetDuty(index, n)), n => $"{n}%", island: island, spoken: FanName(now, channel, index) + Loc.ThermalPanelSpeed.Text)
                : H(8, Icon(mode == FanMode.Curve ? "\uE9D9" : "\uE72E", 12, muted), T(mode == FanMode.Curve ? Loc.FollowCurve.Text : channel == null ? Loc.DisplayConsoleReadOnly.Text : Loc.AutoControl.Text, FSmall, muted));
            Element action = mode == FanMode.Auto
                ? Btn(Loc.ThermalPanelFixed.Text, () => FixedDuty(now, index), island ? P.IslandInset : Inset, island ? P.OnIslandInset : Ink, 28, enabled: editable, pad: 12, island: island)
                : Btn(Loc.UseAutomatic.Text, () => Put(d, new RestoreAuto(index)), island ? P.IslandInset : Inset, island ? P.OnIslandInset : Ink, 28, enabled: FanUnlocked(now), pad: 12, island: island);
            var row = Columns(14, (0, name), (1, middle), (0, action));
            row.MinHeight = 38;
            return row;
        }, lane: id);
    }

    Element FanGuard(Device d, bool island) => LiveStatus(() => GuardText(state.Devices.GetValueOrDefault(d.Id) ?? d));
    (string, string) GuardText(Device d) => ReadOnly ? (Loc.MainWindowReadOnly.Text, P.Muted) : d.Handle != HandleState.Acquired ? (Loc.ReleasedToHardwareControl.Text, Amber) :
        d.Find<FanCurve>() is not { } fans ? (Loc.NoFanControl.Text, P.Muted) : LockReason(d, fans.Id, friendly: true) is { } why ? (why, Amber) :
        fans.Warning is { Length: > 0 } warning ? (warning, Amber) :
        fans.Channels.Any(c => ModeOf(c) != FanMode.Auto) ? (Loc.Value3SCoolingWatchdogActive.Text, Mint)
            : (Loc.HardwareAutoFans.Text, P.Muted);

    int SelectedFan(string id)
    {
        if (state.Devices.GetValueOrDefault(id) is not { } d) return -1;
        var shown = FanIndexes(d, d.Find<FanCurve>());
        int picked = selectedChannels.GetValueOrDefault(id, -1);
        if (shown.Contains(picked)) return picked;
        // Remember the first usable one, so a fan that stops for a moment does not move the selection.
        foreach (int i in shown) if (FanEditable(d, i)) return selectedChannels[id] = i;
        return shown.Length > 0 ? shown[0] : -1;
    }

    FanDraft DraftFor(Device d, int index, FanChannel channel) => fanDrafts.For(d, index, channel);
    static int Floor(FanChannel c) => c.ZeroForbidden ? Math.Max(40, c.MinimumDuty) : c.MinimumDuty;
    static string[] Sources(Device d) => FanDrafts.Sources(d);

    void ApplyCurve(Device d, int index)
    {
        if (Channel(d.Id, index) is not { } channel) return;
        var draft = DraftFor(d, index, channel);
        // The graphics driver has its own damping, so only board channels carry timing.
        var request = draft.Request(index, d.Category == DeviceCategory.Gpu);
        if (request.ValidFor(Floor(channel))) { Put(d, request); return; }
        Notify(Loc.PointsMustRiseWithTemperatureAndStay.Text);
        Revert(new Write(d.Id, request));
    }

    Element ThermalBench(Device d)
    {
        var id = d.Id;
        bool gpu = d.Category == DeviceCategory.Gpu;
        (string Name, string[] Keys)[] facts = gpu ? [(Loc.CoreTemp.Text, ["core"]), (Loc.ThermalPanelBoardPower.Text, ["board"]), (Loc.CoreClock.Text, ["clock"]), (Loc.VRAMUsed.Text, ["vram"])]
            : [(Loc.CPUTctl.Text, ["cpu.tctl", "tctl"]), (Loc.VRM.Text, ["vrm"]), (Loc.Pump.Text, ["pump.1"]), (Loc.PackagePower.Text, ["cpu.power", "package"])];
        var stats = Even(12, facts.Select((f, i) => Stat(id, f.Name, f.Keys, i == 0)).ToArray());
        // The curve depends on the selected channel and on what the hardware stores, never on the live temperature.
        var curve = Area(() => (SelectedFan(id), SelectedFan(id) is >= 0 and var i ? Channel(id, i) : null, Shape(id) + Fans(id) + epoch), () =>
            SelectedFan(id) is >= 0 and var i && Channel(id, i) is { } channel ? CurveCard(Now(d) ?? d, i, channel)
                : Box(V(10, Heading(Loc.FanCurves.Text, "THERMAL"), Note(ReadOnly ? Loc.CurveEditingIsDisabledInReadOnly.Text : Loc.NoAdjustableFanChannels.Text))),
            (a, b) => a.Item1 == b.Item1 && SameChannel(a.Item2, b.Item2) && a.Item3 == b.Item3);
        var stage = V(14, stats, curve);
        if (gpu) stage.Children.Add(FanPolicies(d));
        return Bench(stage, Area(() => Shape(id) + Fans(id), () => ThermalInspector(Now(d) ?? d), lane: id));
    }

    Border Stat(string id, string name, string[] keys, bool primary = false)
    {
        bool inverse = primary && P.Dark;
        var fg = inverse ? P.HeroText : Ink;
        var value = T("—", 28, fg, true, true);
        var unit = T("", FSmall, inverse ? P.HeroSecondary : Slate, true);
        binder.Bind(() => Pick(state.Devices.GetValueOrDefault(id), keys) is { } m ? (Number(m), m.Unit) : ("—", ""), x => (value.Text, unit.Text) = x);
        var box = Box(V(8, primary && !inverse ? H(7, Dot(Pine, 5), T(name, FSmall, Slate)) : T(name, FSmall, inverse ? P.HeroSecondary : Slate), Baseline(6, value, unit)), inverse ? P.Core : CardFill, 18, 0, inverse ? P.CoreEdge : Line);
        box.Padding = new(18, 12, 18, 14);
        return box;
    }

    Element ThermalInspector(Device d)
    {
        var id = d.Id;
        bool gpu = d.Category == DeviceCategory.Gpu;
        var fans = d.Find<FanCurve>();
        var groups = new List<Element>();

        // Channel list. Selecting one moves an overlay, the rows never change size.
        var list = V(4);
        var marks = new List<(int Index, KitButton Key)>();
        foreach (int i in FanIndexes(d, fans))
        {
            var row = Btn(Columns(8, (0, Icon(IsPump(d, i) ? "\uEDA8" : "\uE9CA", 14, Slate)), (1, T(ControlDisplay.FanLabel(FanName(d, Channel(id, i), i)), FSmall, Ink, true)),
                    (0, H(4, Reading(() => Rpm(id, i), FSmall, mono: true), T("RPM", FCaption, Slate))), (0, Fixed(Reading(() => FanState(Channel(id, i)), FCaption, Slate, false), 68))),
                () => { selectedChannels[id] = i; Refresh(); }, Clear, height: 38, pad: 10, tile: true, enabled: Channel(id, i) != null);
            row.CornerRadius = new(10);
            row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            NameOf(row, FanName(d, Channel(id, i), i));
            marks.Add((i, row));
            list.Children.Add(row);
        }
        binder.Bind(() => SelectedFan(id), now => { foreach (var (i, key) in marks) key.Fill = i == now ? P.ItemSelected : Clear; });
        if (list.Children.Count == 0) list.Children.Add(Note(Loc.FanChannelsUnavailable.Text));
        groups.Add(Group(Loc.FanChannels.Text, Btn(Loc.AutoForAll.Text, () => Put(d, new RestoreAuto()), height: 28, enabled: FanUnlocked(d), pad: 12), list));

        groups.Add(Area(() => (SelectedFan(id), epoch), () => SelectedFan(id) is >= 0 and var i && Channel(id, i) is { } channel ? ChannelPanel(Now(d) ?? d, i, channel) : new Border()));

        if (gpu)
        {
            var limits = V(12);
            if (d.Find<GpuPowerLimit>() is { } power)
                limits.Children.Add(Level(id, Loc.PowerLimit.Text, () => Cap<GpuPowerLimit>(id)?.Watts, (int)power.Range.Min, (int)power.Range.Max,
                    FanUnlocked(d) && fans?.Warning == null && LockReason(d, power.Id) == null, n => Put(d, new SetPowerLimit(n)), n => $"{n} W", nameWidth: 60));
            else if (FindMetric(d, "limit") is { } limit) limits.Children.Add(Pair(T(Loc.PowerLimit.Text, FBody), T(Loc.WReadOnly.Format(Number(limit)), FSmall, Slate)));
            // Only the driver's own range makes this writable. Without one there is no number worth inventing.
            if (fans is { TemperatureRange: { } range, TemperatureTarget: not null } && range.Max > range.Min)
                limits.Children.Add(Level(id, Loc.TemperatureLimit.Text, () => Cap<FanCurve>(id)?.TemperatureTarget, (int)range.Min, (int)range.Max, FanUnlocked(d) && fans.Warning == null,
                    n => Put(d, new SetTemperatureTarget(n)), n => $"{n} °C", nameWidth: 60, step: (int)Math.Max(1, range.Step)));
            else limits.Children.Add(Pair(T(Loc.TemperatureLimit.Text, FBody), T(Loc.DriverReportsNoAdjustableRange.Text, FSmall, Slate)));
            groups.Add(Group(Loc.Limit.Text, null, limits));
        }
        groups.Add(V(8, FanGuard(d, false), Wrap(Loc.HardwareResumesControlOnExitSleepOr.Text + (gpu ? "" : Loc.PumpMinimumIs40EveryTakeoverRequires.Text), FCaption, Slate)));
        return Inspector([.. groups]);
    }
    static TextBlock Fixed(TextBlock text, double width) { text.Width = width; text.TextAlignment = TextAlignment.Right; return text; }

    Element ChannelPanel(Device d, int index, FanChannel channel)
    {
        var id = d.Id;
        bool gpu = d.Category == DeviceCategory.Gpu, can = FanEditable(d, index);
        int min = Floor(channel);
        var draft = DraftFor(d, index, channel);
        var panel = V(12, Strip(id, [(FanMode.Auto, Loc.Auto.Text), (FanMode.Fixed, Loc.ThermalPanelFixed.Text), (FanMode.Curve, Loc.Curve.Text)], () => (FanMode?)ModeOf(Channel(id, index)), mode =>
        {
            if (mode == FanMode.Auto) Put(d, new RestoreAuto(index));
            else if (mode == FanMode.Curve) ApplyCurve(d, index);
            else FixedDuty(Now(d) ?? d, index);
        }, can));
        panel.Children.Add(Area(() => ModeOf(Channel(id, index)), () => ModeOf(Channel(id, index)) switch
        {
            FanMode.Fixed => Level(id, Loc.ThermalPanelSpeed.Text, () => Channel(id, index)?.TargetPercent, IsPump(d, index) ? 40 : min, 100, can, n => Put(d, new SetDuty(index, n)), n => $"{n}%", nameWidth: 60),
            FanMode.Curve => T(Loc.FollowingTheCurveOnTheLeftDrag.Text, FCaption, Slate),
            _ => T(gpu ? Loc.GPUFirmwareManagesSpeedAutomatically.Text : Loc.MotherboardFirmwareManagesSpeedAutomatically.Text, FCaption, Slate)
        }, lane: id));
        if (!gpu)
        {
            // Local until the curve is applied, so moving one never resets the nodes on the left.
            static string Seconds(int ms) => Loc.Seconds.Format($"{ms / 1000d:0.#}");
            Element Damp(string name, Func<FanTiming, int> read, int least, int most, int step, Func<int, string> format, Func<FanTiming, int, FanTiming> set)
            {
                var label = Num(format(read(draft.Timing)), FSmall);
                label.MinWidth = 52; label.TextAlignment = TextAlignment.Right;
                var rail = Track(read(draft.Timing), least, most, step, n => { draft.Timing = set(draft.Timing, (int)n); draft.Touch(); }, preview: n => label.Text = format((int)n));
                rail.IsEnabled = can;
                binder.Bind(() => read(draft.Timing), n => { rail.Show(n); label.Text = format(n); }, held: () => rail.Held);
                NameOf(rail, name);
                var title = T(name, FSmall, Slate);
                title.Width = 60;
                return Columns(12, (0, title), (1, rail), (0, label));
            }
            panel.Children.Add(Titled(Loc.Source.Text, Area(() => draft.Source, () => Picker(Sources(d).Select(s => (s, SourceName(s))).ToArray(), s => s == draft.Source,
                s => { draft.Source = s; draft.Touch(); }, can, Loc.TemperatureSource.Text)), 60));
            panel.Children.Add(V(2, Damp(Loc.RiseHysteresis.Text, t => t.RiseC, 1, 5, 1, n => $"{n} °C", (t, n) => t with { RiseC = n }),
                Damp(Loc.FallHysteresis.Text, t => t.FallC, 1, 10, 1, n => $"{n} °C", (t, n) => t with { FallC = n }),
                Damp(Loc.RampUpDelay.Text, t => t.StepUpMs, 0, 2000, 100, Seconds, (t, n) => t with { StepUpMs = n }),
                Damp(Loc.RampDownDelay.Text, t => t.StepDownMs, 0, 30000, 500, Seconds, (t, n) => t with { StepDownMs = n })));
        }
        return Group(FanName(d, channel, index), H(4, Reading(() => Rpm(id, index), FSmall, mono: true), T("RPM", FCaption, Slate)), panel);
    }

    // What each fan is doing right now, including a deliberate stop.
    Element FanPolicies(Device d)
    {
        var id = d.Id;
        string Policy(int i) => Channel(id, i)?.Motion ?? FindMetric(state.Devices.GetValueOrDefault(id), $"fanPolicy{i + 1}")?.Status ?? Loc.PolicyUnavailable.Text;
        return Even(12, FanIndexes(d, d.Find<FanCurve>()).Select(i => (Element)Box(V(4, T(Loc.Fan.Format(i + 1), FSmall, Slate),
            H(5, Reading(() => Rpm(id, i), 18), T("RPM", FCaption, Slate)), Reading(() => Policy(i), FCaption, Slate, false)), pad: 16, radius: 18)).ToArray());
    }

    async void FixedDuty(Device device, int index)
    {
        var channel = Channel(device.Id, index);
        int min = IsPump(device, index) ? 40 : channel?.MinimumDuty ?? 30, percent = channel?.TargetPercent ?? Math.Max(min, 50);
        var value = Num($"{percent}%", 24);
        var slider = Track(percent, min, 100, 1, n => percent = (int)n, preview: n => { percent = (int)n; value.Text = $"{n}%"; });
        var body = V(12, value, slider);
        if (min == 40) body.Children.Add(T(Loc.PumpMinimumIs40ConfirmToTake.Text, FSmall, Amber));
        var write = new Write(device.Id, new SetDuty(index, percent));
        if (await Confirm(FanName(device, channel, index) + Loc.FixedSpeed.Text, body, Loc.Apply.Text)) Put(device, new SetDuty(index, percent));
        else if (!closed) Revert(write);
    }
}
