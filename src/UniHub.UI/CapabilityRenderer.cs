namespace UniHub.UI;

public sealed partial class MainWindow
{
    bool expanded;
    static Element Range(string name, decimal value, decimal min, decimal max, decimal step, Action<decimal> set, string suffix = "")
    {
        var label = M(value + suffix, Ink, 14);
        return Columns(12, (0, T(name, 13)), (1, Track((double)value, (double)min, (double)max, (double)step,
            x => set((decimal)x), preview: x => label.Text = (decimal)x + suffix)), (0, label));
    }
    static Element Flag(string name, bool on, Action<bool> set) => SwitchRow(name, null, on, set, true);
    static int Priority(Capability c) => c switch
    {
        RapidTrigger or Telemetry or DisplayDdc or MouseSensor or OnboardRemap or Eq or GamepadTuning => 0,
        Rgb or FanCurve or Dpi or Anc or AdaptiveTrigger => 1,
        DeclarativeControls or SwitchDebounce or PowerPlan or AudioBalance => 2,
        _ => 3
    };

    Element CapabilityRenderer(Device d, Slot[] slots)
    {
        var cols = new[] { V(16), V(16) };
        foreach (var col in cols) col.VerticalAlignment = VerticalAlignment.Top;
        foreach (var slot in slots)
        {
            var c = slot.Value;
            var part = Feature(d, c);
            string? reason = LockReason(d, c.Id);
            if (reason != null && c is not (FirmwareHealth or Telemetry))
            {
                EnableTrack(part, false);
                foreach (var b in Descendants(part)) b.IsEnabled = false;
            }
            int column = cols[0].Children.Count <= cols[1].Children.Count ? 0 : 1;
            if (!secondary && d.Find<RapidTrigger>() != null) column = c is RapidTrigger ? 0 : 1;
            if (c is FanCurve || c is Rgb && d.Find<Telemetry>() != null) column = 1;
            if (c is PowerPlan) column = 0;
            if (c is AudioBalance or GpuPowerLimit) column = 1;
            if (c is PollingRate && d.Find<Dpi>() != null) column = 1;
            if (slots.Length == 1) return Box(part);
            cols[column].Children.Add(Box(part));
        }
        return Even(18, cols);
    }
    static IEnumerable<Button> Descendants(Element parent)
    {
        if (parent is Button b) yield return b;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            if (VisualTreeHelper.GetChild(parent, i) is Element child)
                foreach (var nested in Descendants(child)) yield return nested;
    }

    static Element Caption(Device d, Capability c, string name)
    {
        var title = Heading(name);
        return LockReason(d, c.Id) is { } reason ? H(12, title, Tag(reason)) : title;
    }

    Element Feature(Device d, Capability c)
    {
        void Save(Patch change) => Put(d, change);
        switch (c)
        {
            case RapidTrigger rt: return Keybed(d, rt);
            case OnboardRemap r: return Remap(d, r);
            case Rgb rgb: return Lighting(d, rgb);
            case DisplayDdc ddc: return Matrix(d, ddc);
            case AudioRouting: return Audio(true);
            case DisplayTopology: return Displays(true);
            case DeclarativeControls dc: return Extensions(d, dc);
            case Dpi dpi:
                return V(10, Heading(Loc.Sensitivity.Text, "INPUT"), Even(6, dpi.Stages.Select((v, i) => Choice(v.ToString(), i == dpi.ActiveIndex,
                () => Save(new SetDpi(dpi.Stages, i)))).ToArray()));
            case Battery b: return Pair(Caption(d, c, Loc.Battery.Text), M(b.Percent + "%" + (b.Charging ? Loc.Charging.Text : "")));
            case FirmwareHealth f:
                return V(12, Pair(Heading(Loc.FirmwareHealth.Text), Tag(f.Version)), Pair(T(f.Status),
                Btn(Loc.Maintenance.Text, () => Send(new SetMaintenance(true, d.VendorKey)), P.Accent, P.OnAccent)));
            case PollingRate p: return V(14, Pair(Heading(Loc.PollingRate.Text, "INPUT"), Tag(p.Link)), RateStrip(d, p));
            case MouseSensor mouse:
                var m = mouse.Settings;
                void Sensor(SensorSettings s) => Save(new SetSensor(s));
                return V(10, Heading(Loc.SensorCalibration.Text, "SENSOR"),
                    Range(Loc.LiftOffMm.Text, m.LodMm, 1, 3, 1, n => Sensor(m with { LodMm = (int)n })),
                    Range(Loc.Rotation.Text, m.RotationDeg, -30, 30, .1m, n => Sensor(m with { RotationDeg = n })),
                    Flag(Loc.MotionSync.Text, m.MotionSync, b => Sensor(m with { MotionSync = b })),
                    Flag(Loc.AngleSnapping.Text, m.AngleSnap, b => Sensor(m with { AngleSnap = b })),
                    Flag(Loc.DynamicSensitivity.Text, m.DynamicSensitivity, b => Sensor(m with { DynamicSensitivity = b })));
            case PowerManagement pm:
                return V(12, Heading(Loc.SleepAndPower.Text, "POWER"),
                Range(Loc.SleepMin.Text, pm.SleepMinutes, 1, 60, 1, n => Save(new SetPowerManagement((int)n, pm.LowPowerPercent))),
                Range(Loc.LowBattery.Text, pm.LowPowerPercent, 0, 100, 1, n => Save(new SetPowerManagement(pm.SleepMinutes, (int)n))));
            case OnboardProfile p:
                return V(12, Heading(Loc.OnboardProfile.Text), Even(6, Enumerable.Range(1, p.Count)
                .Select(i => Choice(i.ToString(), i == p.Slot, () => Save(new SetProfile(i)))).ToArray()));
            case SwitchDebounce sw: return V(12, Heading(Loc.Debounce.Text), Range(Loc.DelayMs.Text, sw.Milliseconds, sw.Range.Min, sw.Range.Max, sw.Range.Step, n => Save(new SetDebounce((int)n))));
            case Anc anc: return V(10, Heading(Loc.NoiseCancellation.Text, "AUDIO"), NoiseStrip(d));
            case AudioBalance a: return V(12, Heading(Loc.ChannelBalance.Text), Range(Loc.GameChat.Text, a.GameChat, 0, 100, a.Step, n => Save(new SetBalance((int)n))));
            case Eq eq:
                var eqPanel = V(12, Heading(Loc.Equalizer.Text, "AUDIO"), Plot(eq.Bands.Select(b => .5 + (double)b.GainDb / 24), 60, nodes: true),
                    Even(6, eq.Presets.OrderBy(x => x.Key).Select(p => Choice(p.Key, eq.Bands.SequenceEqual(p.Value), () => Save(new SetEq(p.Value)))).ToArray()));
                foreach (var band in eq.Bands) eqPanel.Children.Add(Range(band.Hz + " Hz", band.GainDb, -12, 12, .5m,
                    n => Save(new SetEq(eq.Bands.Replace(band, band with { GainDb = n })))));
                return eqPanel;
            case GamepadTuning g:
                return V(12, Heading(Loc.ControllerCalibration.Text, "INPUT"),
                Range(Loc.LeftStickDeadZone.Text, g.LeftDeadZone, 0, 100, 1, n => Save(new SetGamepad((int)n, g.RightDeadZone, g.Vibration))),
                Range(Loc.RightStickDeadZone.Text, g.RightDeadZone, 0, 100, 1, n => Save(new SetGamepad(g.LeftDeadZone, (int)n, g.Vibration))),
                Range(Loc.Vibration.Text, g.Vibration, 0, 100, 1, n => Save(new SetGamepad(g.LeftDeadZone, g.RightDeadZone, (int)n))));
            case AdaptiveTrigger a:
                Element Trigger(bool left) => Pair(T(left ? Loc.LeftTrigger.Text : Loc.RightTrigger.Text), H(6, Enum.GetValues<TriggerMode>().Select(mode =>
                    Choice(mode.ToString(), (left ? a.Left : a.Right) == mode, () => Save(new SetTriggers(left ? mode : a.Left, left ? a.Right : mode)))).ToArray()));
                return V(12, Heading(Loc.AdaptiveTriggers.Text), Trigger(true), Trigger(false));
            case Telemetry t: return Sensors(d, t);
            case PowerPlan plan:
                return V(12, Heading(Loc.PowerPlan.Text, "POWER"), T(plan.Guidance),
                Even(6, Enum.GetValues<Plan>().Select(mode => Choice(PlanName(mode),
                    plan.Mode == mode, async () =>
                    {
                        if (mode == Plan.Balanced || await Confirm(Loc.ChangePowerPlan.Text, plan.Guidance, Loc.SwitchAnyway.Text)) Save(new SetPowerPlan(mode, plan.UsbSelectiveSuspend));
                    })).ToArray()), Flag(Loc.USBSelectiveSuspend.Text, plan.UsbSelectiveSuspend, b => Save(new SetPowerPlan(plan.Mode, b))));
            case PlatformNetwork net:
                return V(12, Heading(Loc.Networking.Text),
                T($"{net.PrimaryMbps / 1000d} Gbps    /    {net.SecondaryMbps / 1000d} Gbps", 24, Ink, true),
                M(Loc.WiFiBluetooth.Format(OnOff(net.Wifi), OnOff(net.Bluetooth))), Pair(T(net.WakeTarget), Btn(Loc.Wake.Text + net.WakeRequests, () => Save(new WakeTv()))));
            case FanCurve fans:
                var curves = V(6, Caption(d, c, Loc.FanCurve.Text), T(fans.Damping, 12), M(string.Join(" / ", fans.RequiredGates)));
                foreach (var ch in fans.Channels)
                {
                    curves.Children.Add(Pair(T(ch.Name, 14, ch.ZeroForbidden ? Red : Ink, true), Tag(ch.Source)));
                    curves.Children.Add(Plot(ch.Curve.Select(p => p.DutyPercent / 100d), 52, true, ch.ZeroForbidden));
                    curves.Children.Add(M(string.Join("    ", ch.Curve.Select(p => $"{p.Celsius}° / {p.DutyPercent}%"))));
                }
                return curves;
            case GpuPowerLimit gpu: return Pair(Caption(d, c, Loc.GPUPowerLimit.Text), M(gpu.Watts + " W", Ink, 20));
            default: return T(c.Id.ToString());
        }
    }

    static string OptionLabel(string value) => value switch
    {
        "solid" => Loc.AlwaysOn.Text, "breathing" => Loc.Breathing.Text, "off" => Loc.Off.Text,
        "charging" => Loc.WhileCharging.Text, "always" => Loc.Always.Text, _ => value
    };

    static string PlanName(Plan mode) => mode switch { Plan.Balanced => Loc.Balanced.Text, Plan.Performance => Loc.Performance.Text, _ => Loc.PowerSaver.Text };

    static Metric[] KeyMetrics(Telemetry t)
    {
        string[] keys = ["tctl", "vrm", "T_SENSOR", "vsoc"];
        var selected = keys.Select(key => t.Metrics.FirstOrDefault(m => m.Key == key)).OfType<Metric>().ToArray();
        return selected.Length == 4 ? selected : t.Metrics.ToArray();
    }

    static string MetricName(Metric m) => m.Key switch
    {
        "tctl" => "CPU Tctl", "vrm" => "VRM MOS", "vsoc" => Loc.SafeVSOCVoltage.Text, _ => m.Label
    };

    TextBlock LiveValue(Device d, Metric metric, double size, string color)
    {
        var text = T(Number(metric), size, color, true, true);
        binder.Each(() => { if (FindMetric(state.Devices.GetValueOrDefault(d.Id), metric.Key) is { } live) text.Text = Number(live); });
        return text;
    }

    Element Sensors(Device d, Telemetry t)
    {
        var panel = V(14, Caption(d, t, Loc.SensorCheck.Text), M(t.Source));
        var core = KeyMetrics(t);
        foreach (var row in core.Chunk(2))
            panel.Children.Add(Even(12, row.Select(m => Box(V(3, T(MetricName(m), 13, Slate),
                H(6, LiveValue(d, m, 26, Ink), M(m.Unit, P.Tone, 14))), Inset, 14, 12)).ToArray()));
        if (core.Length == t.Metrics.Length) return panel;
        int count = t.Metrics.Count(m => m.Key != "smart");
        panel.Children.Add(Btn(allSensors ? Loc.CollapseSensors.Text : Loc.ShowAllSensors.Format(count),
            () => { allSensors = !allSensors; Render(); }));
        if (allSensors)
        {
            foreach (var m in t.Metrics.Except(core).Where(m => m.Key != "smart"))
                panel.Children.Add(Pair(T(m.Label), H(6, LiveValue(d, m, 15, Ink), M(m.Unit + "  " + m.Status))));
            if (t.Metrics.FirstOrDefault(m => m.Key == "smart") is { } smart)
            {
                panel.Children.Add(Rule());
                panel.Children.Add(Pair(T(smart.Label), H(6, LiveValue(d, smart, 15, Ink), M(smart.Unit), Tag(smart.Status ?? "SMART"))));
            }
        }
        return panel;
    }

    Element Extensions(Device d, DeclarativeControls schema)
    {
        var panel = V(12, Caption(d, schema, Loc.ExtraControls.Text));
        foreach (var c in schema.Items.Take(expanded ? int.MaxValue : 6))
        {
            void Set(ControlValue value) => Put(d, new SetControl(c.OperationId, value));
            Element editor = c switch
            {
                { Kind: Primitive.NumberRange, Value: NumberValue n, Range: RangeSpec r } => Range(c.Label, n.Value, r.Min, r.Max, r.Step, x => Set(new NumberValue(x)), r.Min == 0 && r.Max == 100 ? "%" : ""),
                { Kind: Primitive.Toggle, Value: ToggleValue t } => Flag(c.Label, t.Value, x => Set(new ToggleValue(x))),
                { Kind: Primitive.ReadonlyGauge, Value: NumberValue n } => Pair(T(c.Label), Tag(n.Value + Loc.ReadOnly.Text)),
                { Kind: Primitive.ColorSwatch, Value: ColorValue col } => Pair(T(c.Label), H(6, ThemePalette.Finishes
                    .Select(x => (Element)Swatch(x, x == col.Rgb, () => Set(new ColorValue(x)), size: 20)).ToArray())),
                { Kind: Primitive.Segmented or Primitive.EnumSelect, Value: ChoiceValue v } => Pair(T(c.Label),
                    H(5, c.Options.Select(x => Choice(OptionLabel(x), x == v.Value, () => Set(new ChoiceValue(x)))).ToArray())),
                _ => M(c.Label + Loc.Unsupported.Text)
            };
            panel.Children.Add(editor);
        }
        if (schema.Items.Length > 6) panel.Children.Add(Btn(expanded ? Loc.Collapse.Text : Loc.ShowAll.Text, () => { expanded = !expanded; Render(); }));
        return panel;
    }
}
