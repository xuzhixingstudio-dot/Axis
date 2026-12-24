using Microsoft.UI.Xaml.Shapes;

namespace UniHub.UI;

// Reference display console. Each control follows the access, range and choices reported with its own reading.
public sealed partial class MainWindow
{
    string? VcpBlocked(Device d, DisplayDdc ddc, byte code)
    {
        if (!ddc.Items.TryGetValue(code, out var v)) return Loc.NotReportedByDisplay.Text;
        if (Blocked(d, ddc.Id) is { } why) return why;
        if (!Lit(d)) return Loc.DisplayInactive.Text;
        if (state.SizePreviewDevice != null) return Loc.WaitingForSizeConfirmation.Text;
        if (v.Health == Health.Degraded) return Loc.VerifyReadback.Text;
        if (v.Access == Access.ReadWrite) return null;
        return code switch
        {
            DisplayMenu.Preset when Hdr(d) => Loc.WindowsControlsThisInHDR.Text,
            DisplayMenu.Input => Loc.InputMenuOnly.Text,
            DisplayMenu.Size when ddc.SupportsSizePreview => Loc.SizePreviewOnly.Text,
            _ => Loc.DisplayIsReadOnly.Text
        };
    }
    Screen? OutputOf(Device d) => With<DisplayTopology>()?.Find<DisplayTopology>()?.Outputs.FirstOrDefault(s => MonitorFor(s)?.Id == d.Id);
    bool Hdr(Device d) => OutputOf(d) is { } screen && With<DisplayTopology>()!.Find<DisplayTopology>()!.Layout.Screens.GetValueOrDefault(screen.Id)?.Hdr == true;

    Vcp? Item(string id, byte code) => Cap<DisplayDdc>(id)?.Items.GetValueOrDefault(code);
    // Which controls exist and which are locked. Their values are bound, so moving one never rebuilds the panel.
    string Locks(string id)
    {
        if (state.Devices.GetValueOrDefault(id) is not { } d || d.Find<DisplayDdc>() is not { } ddc) return "";
        return $"{ddc.SupportsSizePreview}|" + string.Join("|", ddc.Items.Values.OrderBy(v => v.Code).Select(v => $"{v.Code}:{VcpBlocked(d, ddc, v.Code)}:{v.Range.Min}-{v.Range.Max}:{string.Join(",", v.Options.IsDefault ? [] : v.Options)}"));
    }
    Element DisplayPanel(Device d, Func<Device, DisplayDdc, Element> build) => Area(() => Locks(d.Id), () => Now(d) is { } now && now.Find<DisplayDdc>() is { } ddc ? build(now, ddc) : new Border(), lane: d.Id);

    Element VcpSlider(Device d, DisplayDdc ddc, byte code, string name, Action<int>? preview = null, string? fill = null, double width = 64)
    {
        if (!ddc.Items.TryGetValue(code, out var item)) return Titled(name, T(Loc.ReadbackUnavailable.Text, FSmall, P.Muted), width);
        var why = VcpBlocked(d, ddc, code);
        var row = Level(d.Id, name, () => Item(d.Id, code)?.Value, (int)item.Range.Min, (int)item.Range.Max, why == null, n => Put(d, DisplayMenu.Command(code, n)),
            n => $"{n}", preview, width, (int)Math.Max(1, item.Range.Step), fill);
        if (why != null) ToolTipService.SetToolTip(row, why);
        return row;
    }
    Element VcpOptions(Device d, DisplayDdc ddc, byte code, string name, double width = 64)
    {
        if (!ddc.Items.TryGetValue(code, out var item)) return Titled(name, T(Loc.ReadbackUnavailable.Text, FSmall, P.Muted), width);
        var options = DisplayMenu.Options(ddc, code);
        var why = VcpBlocked(d, ddc, code);
        string Label(int? value) => options.FirstOrDefault(o => o.Value == value).Label ?? (value is int v ? DisplayMenu.Value(ddc, code, v) : Loc.NotRead.Text);
        if (why != null || options.IsEmpty) return Titled(name, Reading(() => Label(Item(d.Id, code)?.Value) + "  ·  " + (why ?? Loc.DisplayConsoleReadOnly.Text), FSmall, Slate, false), width);
        void Set(int value) { if (value != Item(d.Id, code)?.Value) Put(d, DisplayMenu.Command(code, value)); }
        // Long names would be cut off in a capsule this narrow.
        bool roomy = options.Sum(o => 18 + o.Label.Sum(c => c >= '\u2E80' ? 13 : 7.5)) < 252 && options.Length <= 5;
        return Titled(name, roomy ? Strip(d.Id, options.Select(o => (o.Value, o.Label)).ToArray(), () => Item(d.Id, code)?.Value, Set)
            : Area(() => Item(d.Id, code)?.Value, () => Picker(options.Select(o => (o.Value, o.Label)).ToArray(), v => v == Item(d.Id, code)?.Value, Set, true, name), lane: d.Id), width);
    }

    // The picture stays on the left for every tab. Only the parameters beside it change.
    Element MonitorBench(Device d, int _)
    {
        var id = d.Id;
        MonitorArt? art = null;
        var summary = M("", Slate);
        string Shown(byte code, string unit = "") => Item(id, code) is { } v ? $"{v.Value}{unit}" : "—";
        string PresetName() => Item(id, DisplayMenu.Preset)?.Value is int p ? DisplayMenu.Value(Cap<DisplayDdc>(id), DisplayMenu.Preset, p) : Loc.NotRead.Text;
        string Signal() => (Now(d) is { } now ? OutputOf(now) : null) is { Width: > 0 } s ? $"{s.Width} × {s.Height} · {s.Hz} Hz" : Loc.Inactive.Text;
        bool On() => Now(d) is { } now && Lit(now);
        var picture = Area(() => (Signal(), On(), Now(d)?.Colorway), () =>
        {
            art = new MonitorArt(Signal(), AssetFor(Now(d) ?? d)) { Lit = On() };
            return Portrait(d, art.View);
        });
        // Dragging paints the picture at once. Hardware values take over again when the write has settled.
        binder.Bind(() => (Item(id, DisplayMenu.Brightness)?.Value, Item(id, DisplayMenu.Contrast)?.Value, Item(id, DisplayMenu.RedGain)?.Value, Item(id, DisplayMenu.GreenGain)?.Value,
            Item(id, DisplayMenu.BlueGain)?.Value, Item(id, DisplayMenu.Temperature)?.Value, On(), Signal()), x =>
        {
            if (art == null) return;
            (art.Brightness, art.Contrast, art.Red, art.Green, art.Blue, art.Temperature, art.Lit) = (x.Item1 ?? 80, x.Item2 ?? 75, x.Item3 ?? 100, x.Item4 ?? 100, x.Item5 ?? 100, x.Item6 ?? 5, x.Item7);
            art.Paint();
            summary.Text = !x.Item7 ? Loc.DisplayInactiveWaitingForPictureSettings.Text : Loc.BrightnessContrastRGB.Format(Shown(DisplayMenu.Brightness, "%"), Shown(DisplayMenu.Contrast, "%"), Shown(DisplayMenu.RedGain), Shown(DisplayMenu.GreenGain), Shown(DisplayMenu.BlueGain));
        }, lane: id);
        Action<int> Paint(Action<MonitorArt, int> set) => n => { if (art != null) { set(art, n); art.Paint(); } };

        var stage = V(14, Box(V(16, Pair(Heading(Loc.PicturePreview.Text, "DISPLAY"), LiveStatus(() => On() ? (Loc.ActiveLive.Text, Mint) : (Loc.Inactive.Text, P.Muted))), picture, summary), pad: 20),
            Even(12, Fact(Loc.Signal.Text, Signal), Fact(Loc.PicturePreset.Text, PresetName),
                Fact(Loc.HighDynamicRange.Text, () => Now(d) is not { } now || OutputOf(now)?.HdrSupported != true ? Loc.NotReported.Text : Hdr(now) ? Loc.HDROn.Text : Loc.HDRAvailable.Text)));
        if (Unified && d.Find<DisplayDdc>() is { } reported && (!reported.Diagnostics.IsEmpty || reported.ReadError != null))
            stage.Children.Add(Note(Loc.SomeItemsAreReadOnlySeeDetails.Text, true));
        stage.Children.Add(Fresh(() => Details("ddc-" + id, Loc.DetailsAccessAndDiagnostics.Text, () => Now(d) is { } now && now.Find<DisplayDdc>() is { } ddc
            ? V(12, Matrix(now, ddc), M("HDR " + (OutputOf(now)?.HdrSupported == true ? Loc.Supported.Text : Loc.NotReported.Text), P.Muted)) : new Border()), id));
        var inspector = Area(() => Section(id), () =>
        {
            var body = Section(id) switch
            {
                0 => DisplayPanel(d, (now, ddc) => PicturePanel(now, ddc, Paint)),
                1 => DisplayPanel(d, (now, ddc) => ColorPanel(now, ddc, Paint)),
                2 => DisplayPanel(d, GamingPanel),
                _ => ProtectionPanel(d)
            };
            Motion.Enter(body, 6);
            return body;
        });
        return Bench(stage, inspector);
    }

    Element PicturePanel(Device d, DisplayDdc ddc, Func<Action<MonitorArt, int>, Action<int>> paint)
    {
        var why = VcpBlocked(d, ddc, DisplayMenu.Preset);
        var allowed = ddc.Items.GetValueOrDefault(DisplayMenu.Preset)?.Options ?? [];
        var presets = Options(d.Id, plan.Wide ? 4 : 3, ConsoleLabels.Presets.Where(p => allowed.IsDefaultOrEmpty || allowed.Contains((int)p)).Select(p => (p, ConsoleLabels.Preset(p))).ToArray(),
            () => Item(d.Id, DisplayMenu.Preset)?.Value is int v ? (PicturePreset?)v : null, p => Put(d, new SetDisplayPicturePreset(p)), why == null);
        var sound = Group(Loc.SoundInput.Text, null, V(2, VcpSlider(d, ddc, (byte)DisplayTuning.Volume, Loc.Monitor.Text), VcpSlider(d, ddc, (byte)DisplayTuning.HeadphoneVolume, Loc.Headset.Text)), VcpOptions(d, ddc, DisplayMenu.Input, Loc.DisplayConsoleInput.Text));
        if (ddc.Items.ContainsKey(0xDC)) sound.Children.Add(VcpOptions(d, ddc, 0xDC, Loc.Mode.Text));
        return Inspector(Group(Loc.PicturePreset.Text, why == null ? null : T(why, FCaption, Amber), presets),
            Group(Loc.Picture.Text, null, V(2, VcpSlider(d, ddc, DisplayMenu.Brightness, Loc.DisplayConsoleBrightness.Text, paint((a, n) => a.Brightness = n)),
                VcpSlider(d, ddc, DisplayMenu.Contrast, Loc.Contrast.Text, paint((a, n) => a.Contrast = n)),
                VcpSlider(d, ddc, (byte)DisplayTuning.BlackEqualizer, Loc.BlackEqualizer.Text), VcpSlider(d, ddc, (byte)DisplayTuning.Sharpness, Loc.Sharpness.Text)),
                VcpOptions(d, ddc, (byte)DisplayTuning.Gamma, Loc.Gamma.Text)), sound);
    }

    Element ColorPanel(Device d, DisplayDdc ddc, Func<Action<MonitorArt, int>, Action<int>> paint)
    {
        bool canReset = new[] { DisplayMenu.RedGain, DisplayMenu.GreenGain, DisplayMenu.BlueGain }.All(c => VcpBlocked(d, ddc, c) == null);
        // The session backend owns a verified three-channel reset. The sandbox gets the same result channel by channel.
        void ResetGains()
        {
            if (Unified) Put(d, new RestoreRgbGains());
            else RunBatch(d, Loc.ResetRGBGains.Text, Loc.ResetRedGreenAndBlueGainsTo.Text, [new SetVcp(DisplayMenu.RedGain, 100), new SetVcp(DisplayMenu.GreenGain, 100), new SetVcp(DisplayMenu.BlueGain, 100)]);
        }
        (DisplayTuning Field, string Color)[] six = [(DisplayTuning.Red, ThemePalette.ChannelRed), (DisplayTuning.Yellow, ThemePalette.ChannelYellow), (DisplayTuning.Green, Mint),
            (DisplayTuning.Cyan, ThemePalette.ChannelCyan), (DisplayTuning.Blue, ThemePalette.ChannelBlue), (DisplayTuning.Magenta, ThemePalette.ChannelMagenta)];
        return Inspector(Group(Loc.WhiteBalance.Text, Btn(Loc.Reset.Text, ResetGains, enabled: canReset, height: 28), VcpOptions(d, ddc, DisplayMenu.Temperature, Loc.ColorTemp.Text),
                V(2, VcpSlider(d, ddc, DisplayMenu.RedGain, Loc.Red.Text, paint((a, n) => a.Red = n), ThemePalette.ChannelRed), VcpSlider(d, ddc, DisplayMenu.GreenGain, Loc.Green.Text, paint((a, n) => a.Green = n), Mint),
                    VcpSlider(d, ddc, DisplayMenu.BlueGain, Loc.Blue.Text, paint((a, n) => a.Blue = n), ThemePalette.ChannelBlue))),
            Group(Loc.OverallColor.Text, null, V(2, VcpSlider(d, ddc, (byte)DisplayTuning.Saturation, Loc.Saturation.Text), VcpSlider(d, ddc, (byte)DisplayTuning.Hue, Loc.Hue.Text))),
            Group(Loc.SixAxisSaturation.Text, null, V(2, six.Select(x => VcpSlider(d, ddc, (byte)x.Field, DisplayMenu.Name(x.Field), fill: x.Color)).ToArray())),
            Wrap(Loc.SomePicturePresetsLockColorSettings.Text, FCaption, Slate));
    }

    Element GamingPanel(Device d, DisplayDdc ddc)
    {
        Element Row(DisplayTuning field, string note, Func<int, Element>? glyph = null)
        {
            var (code, name, id) = ((byte)field, DisplayMenu.Name(field), d.Id);
            var why = VcpBlocked(d, ddc, code);
            var options = DisplayMenu.Options(ddc, code);
            void Set(int value) { if (value != Item(id, code)?.Value) Put(d, DisplayMenu.Command(code, value)); }
            if (options.Length == 2)
                return SwitchRow(name, why ?? note, Flip(id, name, () => Item(id, code)?.Value == options[1].Value, on => Set(options[on ? 1 : 0].Value), why == null));
            var row = Group(name, Reading(() => options.FirstOrDefault(o => o.Value == Item(id, code)?.Value).Label ?? Loc.NotRead.Text, FCaption, Slate, false), Wrap(why ?? note, FCaption, why == null ? Slate : Amber));
            if (options.IsEmpty) return row;
            if (glyph == null) row.Children.Add(Options(id, Math.Min(4, options.Length), options.Select(o => (o.Value, o.Label)).ToArray(), () => Item(id, code)?.Value, Set, why == null));
            else row.Children.Add(Area(() => Item(id, code)?.Value, () => Cells(5, 6, options.Select(o =>
            {
                bool on = o.Value == Item(id, code)?.Value;
                var b = Btn(glyph(o.Value), () => Set(o.Value), height: 40, pad: 0, enabled: why == null);
                b.Choose(on);
                b.CornerRadius = new(11);
                ToolTipService.SetToolTip(b, o.Label);
                NameOf(b, name + " " + o.Label + (on ? Loc.Selected.Text : ""));
                return (Element)b;
            })), lane: id));
            return row;
        }
        return Inspector(V(12, Row(DisplayTuning.LowLatency, Loc.SkipSomeImageProcessingToReduceLatency.Text), Row(DisplayTuning.BrightnessStability, Loc.LimitChangesInBrightnessAsLitArea.Text), Row(DisplayTuning.RefreshCounter, Loc.ShowTheActualRefreshRate.Text)),
            Row(DisplayTuning.AntiFlicker, Loc.ReduceDarkSceneFlickerHigherSettingsNarrow.Text),
            Row(DisplayTuning.Crosshair, Loc.DrawnByTheDisplayWithoutGameInjection.Text, ReticleArt),
            Row(DisplayTuning.GameTimer, Loc.ShowACountdownInACorner.Text));
    }

    static Element ReticleArt(int value)
    {
        if (value == 0) return T(Loc.DisplayConsoleOff.Text, FSmall, bold: true);
        var c = new Canvas { Width = 22, Height = 22 };
        string color = value % 2 == 1 ? Mint : ThemePalette.ChannelRed;
        switch ((value + 1) / 2)
        {
            case 1: Drop(c, Dot(color, 6), 8, 8); break;
            case 2:
                c.Children.Add(Segment(11, 2, 11, 20, color, 2));
                c.Children.Add(Segment(2, 11, 20, 11, color, 2));
                break;
            case 3: Drop(c, new Ellipse { Width = 16, Height = 16, Stroke = B(color), StrokeThickness = 2 }, 3, 3); break;
            default: Drop(c, new Rectangle { Width = 15, Height = 15, Stroke = B(color), StrokeThickness = 2 }, 3.5, 3.5); break;
        }
        return c;
    }

    Element ProtectionPanel(Device d)
    {
        var id = d.Id;
        const byte shift = (byte)DisplayTuning.PixelShift, saver = (byte)DisplayTuning.ScreenSaver;
        var care = DisplayPanel(d, (now, ddc) =>
        {
            var (shiftWhy, saverWhy) = (VcpBlocked(now, ddc, shift), VcpBlocked(now, ddc, saver));
            var shifts = DisplayMenu.Options(ddc, shift);
            var group = Group(Loc.OLEDCare.Text, null, V(2, T(Loc.PixelShift.Text, FBody, Ink, true), Wrap(shiftWhy ?? Loc.ShiftTheImagePeriodicallyToDistributeWear.Text, FCaption, shiftWhy == null ? Slate : Amber)));
            if (!shifts.IsEmpty)
                group.Children.Add(Options(id, Math.Min(4, shifts.Length), shifts.Select(o => (o.Value, o.Label)).ToArray(), () => Item(id, shift)?.Value, v => Put(now, DisplayMenu.Command(shift, v)), shiftWhy == null));
            group.Children.Add(SwitchRow(Loc.ScreenSaver.Text, saverWhy ?? Loc.DimTheScreenAfterAPeriodOf.Text, Flip(id, Loc.ScreenSaver.Text, () => Item(id, saver)?.Value == 1, on => Put(now, DisplayMenu.Command(saver, on ? 1 : 0)), saverWhy == null)));
            return group;
        });
        // A pending change must be answered within 15 seconds, so this card follows the confirmation state too.
        var size = Area(() => (Locks(id), Item(id, DisplayMenu.Size)?.Value, state.SizePreviewDevice, state.DisplayConfirmationDeadline == null), () =>
        {
            if (Now(d) is not { } now || now.Find<DisplayDdc>() is not { } ddc) return new Border();
            var item = Item(id, DisplayMenu.Size);
            bool centered = item?.Value == 1, pending = state.SizePreviewDevice == id;
            string? why = !ddc.SupportsSizePreview || item == null ? Loc.SizeSwitchingUnavailable.Text : Blocked(now, ddc.Id) ?? (!Lit(now) ? Loc.DisplayInactive.Text :
                state.DisplayConfirmationDeadline != null ? Loc.ConfirmOrRevertTheCurrentChangeFirst.Text : null);
            var mode = Group(Loc.GamingSize.Text, T(item == null ? Loc.NotRead.Text : pending ? Loc.AwaitingConfirmation.Text : centered ? Loc.Value245InCentered.Text : item.Value == 0 ? Loc.FullScreen.Text : Loc.OtherPosition.Text, FCaption, pending ? Amber : Slate),
                item?.Value is 0 or 1 ? SizeArt(centered) : T(Loc.NoPreviewForThisSize.Text, FSmall, P.Muted),
                Segmented([(Loc.FullScreen.Text, item?.Value == 0, () => Put(now, new SetDisplaySizeMode(false))), (Loc.Value245InCentered.Text, centered, () => Put(now, new SetDisplaySizeMode(true)))], enabled: why == null));
            if (pending)
                mode.Children.Add(Inner(V(12, Note(Loc.CheckTheImageBeforeTimeRunsOut.Text, true), Even(8, Btn(Loc.RevertNow.Text, () => Send(new RevertDisplaySizeMode()), CardFill),
                    Btn(Loc.KeepSize.Text, () => Send(new ConfirmDisplaySizeMode()), P.Accent, P.OnAccent))), 14));
            else mode.Children.Add(why != null ? Note(why, true) : Wrap(Loc.TheScreenWillBrieflyGoBlackChanges.Text, FCaption, Slate));
            return mode;
        }, lane: id);
        return Inspector(care, size);
    }

    // Schematic only: the lit area inside the panel outline.
    static Element SizeArt(bool centered)
    {
        const double w = 360, h = 202, k = 24.5 / 26.5;
        var c = new Canvas { Width = w, Height = h };
        Drop(c, Slab(w, h, P.Glass, 10, P.GlassEdge), 0, 0);
        double aw = centered ? w * k - 12 : w - 12, ah = centered ? h * k - 12 : h - 12;
        Drop(c, Slab(aw, ah, P.GlassLit, 6, Mint), (w - aw) / 2, (h - ah) / 2);
        var label = T(centered ? Loc.Value245InActiveArea.Text : Loc.FullActiveArea.Text, FSmall, ThemePalette.GlassText, true);
        label.Width = w; label.TextAlignment = TextAlignment.Center;
        Drop(c, label, 0, h / 2 - 10);
        return Fit(c, 170);
    }
}
