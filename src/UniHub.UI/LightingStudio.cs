using System.Text.RegularExpressions;

namespace UniHub.UI;

// Lighting is a first-class console. Every card is chosen by capability, never by vendor or model.
public sealed partial class MainWindow
{
    uint masterColor = ThemePalette.MintRgb, boardColor = ThemePalette.MintRgb;
    readonly Dictionary<string, string> boardZones = [];
    string lightReport = "";
    IndicatorMode[]? ledDraft;
    readonly Dictionary<string, uint?> lampPreview = [];
    readonly HashSet<string> openDetails = [];

    static string CapName(CapabilityId id) => id switch
    {
        CapabilityId.Battery => Loc.DesktopBattery.Text, CapabilityId.Dpi => "DPI", CapabilityId.PollingRate => Loc.PollingRate.Text,
        CapabilityId.MouseSensor => Loc.Sensors.Text, CapabilityId.PowerManagement => Loc.PowerManagement.Text, CapabilityId.FirmwareHealth => Loc.Firmware.Text,
        CapabilityId.DeclarativeControls => Loc.ExtraControls.Text, CapabilityId.Anc => Loc.ANC.Text, CapabilityId.AudioBalance => Loc.ChannelBalance.Text,
        CapabilityId.Eq => Loc.Equalizer.Text, CapabilityId.DisplayDdc => Loc.DisplaySettings.Text, CapabilityId.Telemetry => Loc.LightingStudioTelemetry.Text,
        CapabilityId.FanCurve => Loc.Fans.Text, CapabilityId.GpuPowerLimit => Loc.PowerLimit.Text, CapabilityId.PowerPlan => Loc.PowerPlan.Text,
        CapabilityId.PlatformNetwork => Loc.Network.Text, CapabilityId.Rgb => Loc.Effects.Text, CapabilityId.RapidTrigger => Loc.DesktopRapidTrigger.Text,
        CapabilityId.OnboardRemap => Loc.Remap.Text, CapabilityId.OnboardProfile => Loc.OnboardProfile.Text, CapabilityId.SwitchDebounce => Loc.LightingStudioDebounce.Text,
        CapabilityId.AudioRouting => Loc.AudioRouting.Text, CapabilityId.DisplayTopology => Loc.DisplayLayout.Text, CapabilityId.GamepadTuning => Loc.Controller.Text,
        CapabilityId.AdaptiveTrigger => Loc.Triggers.Text, CapabilityId.DisplayNetworkControl => Loc.TVControls.Text, CapabilityId.Sidetone => Loc.Sidetone.Text,
        CapabilityId.LowBattery => Loc.LowBatteryAlert.Text, CapabilityId.ReceiverIndicators => Loc.DesktopReceiverLEDs.Text,
        CapabilityId.StaticBrightness => Loc.DeviceLighting.Text, CapabilityId.MagneticControls => Loc.LightingStudioMagneticSwitches.Text,
        CapabilityId.KeyboardMatrix => Loc.KeyMatrix.Text, CapabilityId.PointerPro => Loc.AdvancedMouseSettings.Text, CapabilityId.AmbientSound => Loc.Ambient.Text,
        CapabilityId.GameAudio => Loc.AudioProfile.Text, CapabilityId.DeckControls => Loc.KeyDeck.Text, CapabilityId.HidSummary => Loc.InterfaceSummary.Text, _ => id.ToString()
    };
    static string OutcomeName(Outcome o) => o switch
    {
        Outcome.Applied => Loc.LightingStudioApplied.Text, Outcome.Invalid => Loc.InvalidSetting.Text, Outcome.NotFound => Loc.DeviceNotFound.Text, Outcome.Locked => Loc.BusyOrLocked.Text,
        Outcome.Disconnected => Loc.DeviceOffline.Text, Outcome.Unapproved => Loc.Unauthorized.Text, Outcome.RateLimited => Loc.TooManyRequests.Text,
        Outcome.ReadbackMismatch => Loc.ReadbackMismatch.Text, Outcome.ConfirmationRequired => Loc.ConfirmationRequired.Text, Outcome.PolicyDisabled => Loc.PolicyDisabled.Text,
        Outcome.Partial => Loc.PartiallyApplied.Text, _ => o.ToString()
    };

    // Quiet fold for raw protocol detail. Collapsed by default.
    Element Details(string key, string title, Func<Element> body)
    {
        bool open = openDetails.Contains(key);
        var head = Btn(H(8, T(title, FSmall, Slate, true), Icon(open ? "\uE70E" : "\uE70D", 10, Slate)),
            () => { if (!openDetails.Remove(key)) openDetails.Add(key); Render(); }, Clear, height: 28, pad: 4);
        head.HorizontalAlignment = HorizontalAlignment.Left;
        var panel = V(10, head);
        if (open) panel.Children.Add(Inner(body()));
        return panel;
    }
    static Element Lines(IEnumerable<string> lines)
    {
        var p = V(6);
        foreach (var l in lines) p.Children.Add(M(l, Slate, FCaption));
        return p;
    }

    static uint? KeyColor(Device d)
    {
        if (d.Find<StaticBrightness>()?.Color is uint c) return c;
        var text = d.Find<ProfileSlot>()?.BodyLighting;
        var m = text == null ? null : Regex.Match(text, "#([0-9A-Fa-f]{6})");
        return m is { Success: true } ? Convert.ToUInt32(m.Groups[1].Value, 16) : null;
    }
    static (bool Present, bool Online, int Count, string Text) Memory(Lighting l)
    {
        if (l.Memory is { } ram) return (true, ram.Count > 0, ram.Count, ram.Notice ?? ram.Mode);
        return (false, false, 0, "");
    }
    static int LampCount(Device d)
    {
        var m = Regex.Match(d.Label, @"^\s*(\d+)\b");
        return int.TryParse(m.Groups[1].Value, out var count) ? Math.Clamp(count, 1, 1024) : 81;
    }

    Element SwatchRow(uint? current, bool enabled, Action<uint> pick, bool island = false) => H(2, LightPalette.Select(c =>
        (Element)Swatch(c.Rgb, current == c.Rgb, () => pick(c.Rgb), enabled, c.Name, 26, island)).ToArray());

    static Border LightCard(string title, Element status, params Element[] body)
    {
        var panel = V(16, Pair(Heading(title), status));
        foreach (var b in body) panel.Children.Add(b);
        panel.VerticalAlignment = VerticalAlignment.Top;
        return Box(panel);
    }

    Element KeyboardLight(Device d, StaticBrightness sb)
    {
        bool can = LockReason(d, sb.Id) == null;
        var color = KeyColor(d);
        var (stage, light) = KeyboardStage(d, color, sb.Percent, false);
        var value = M(color is uint c ? $"#{c:X6}" : Loc.NotRead.Text, Slate);
        return V(16, stage,
            Pair(SwatchRow(color, can, x => Put(d, new SetOnboard(OnboardField.Color, (int)x))), value),
            Level(Loc.DisplayConsoleBrightness.Text, sb.Percent, 0, 100, can, n => Put(d, new SetStaticBrightness(n)), n => $"{n}%",
                n => light.Opacity = ProductPreview.Intensity(color, n)),
            can ? Btn(Loc.KeyboardOff.Text, () => Put(d, new SetStaticBrightness(0))) : Retry(d, sb.Id));
    }

    Element BoardLight(Device d, Lighting l)
    {
        bool can = Blocked(d, l.Id) == null;
        bool writable = can && l.EffectsWritable && l.BoardHealth == Health.Healthy;
        bool solid = writable && l.SupportedEffects.Contains(LightEffect.Static);
        var zones = Appearance.Zones(l.Status);
        var choices = l.Zones.Split('|', StringSplitOptions.RemoveEmptyEntries);
        var zone = boardZones.GetValueOrDefault(d.Id);
        if (zone != null && !choices.Contains(zone)) zone = null;
        var selected = zones.Where(z => zone == null || z.Zone.Equals(zone, StringComparison.OrdinalIgnoreCase)).ToArray();
        var shown = selected.Length > 0 && selected.All(z => !z.Lit) ? Appearance.LightKind.Off :
            selected.Length > 0 && selected.All(z => z.Lit && Appearance.Kind(z.Mode) == Appearance.Kind(selected[0].Mode)) ? Appearance.Kind(selected[0].Mode) : Appearance.LightKind.Other;
        int current = shown switch { Appearance.LightKind.Static => 0, Appearance.LightKind.Breathing => 1, Appearance.LightKind.Rainbow => 2, Appearance.LightKind.Off => 3, _ => -1 };
        var picker = Picker(new[] { ("", Loc.AllZones.Text) }.Concat(choices.Select(z => (z, z.ToUpperInvariant()))).ToArray(),
            z => z == (zone ?? ""), z => { if (z == "") boardZones.Remove(d.Id); else boardZones[d.Id] = z; Render(); }, writable, Loc.BoardLightingZones.Text);
        void Apply(LightEffect effect) => Put(d, new SetLightEffect(effect, effect == LightEffect.Rainbow ? 0 : boardColor, zone));
        var panel = V(16, ZoneStrip(zones.Select(z => (z.Zone, z.Rgb, z.Lit)).ToArray()));
        if (l.CanTakeOver)
            panel.Children.Add(Inner(Pair(V(4, T(Loc.TheVendorLightingServiceHasControl.Text, FBody, Amber, true), M(Loc.OnlyTheLightingProcessInThisSession.Text, Slate)),
                Btn(Loc.TakeOverBoardAndRAMLighting.Text, () => Send(new TakeOverLighting()), P.Accent, P.OnAccent,
                    enabled: !ReadOnly && d.Handle == HandleState.Acquired && state.Live?.DaemonConnected == true)), 14));
        var effects = new List<(string, bool, Action)>();
        if (l.SupportedEffects.Contains(LightEffect.Static))
            effects.Add((Loc.Static.Text, current == 0, () => Apply(LightEffect.Static)));
        if (l.SupportedEffects.Contains(LightEffect.Breathing))
            effects.Add((Loc.Breathing.Text, current == 1, () => Apply(LightEffect.Breathing)));
        if (l.SupportedEffects.Contains(LightEffect.Rainbow))
            effects.Add((Loc.Rainbow.Text, current == 2, () => Apply(LightEffect.Rainbow)));
        // A bridge-wide LightsOff also affects memory. Keep the board-only action local.
        if (l.SupportedEffects.Contains(LightEffect.Static))
            effects.Add((zone == null ? Loc.BoardOff.Text : Loc.ZoneOff.Text, current == 3,
                () => Put(d, zone == null ? new SetLightEffect(LightEffect.Static, 0) : new LightsOff(zone))));
        if (effects.Count != 0) panel.Children.Add(Segmented([.. effects], enabled: writable));
        panel.Children.Add(Columns(12, (0, SwatchRow(boardColor, solid, x => { boardColor = x; Apply(LightEffect.Static); })), (1, picker)));
        if (solid) panel.Children.Add(Wrap(Loc.BoardSwatches.Text, FCaption, Slate));
        var restore = Btn(l.Memory == null ? Loc.RestoreLighting.Text : Loc.RestoreBoardRam.Text, () => Put(d, new RestoreLighting()), enabled: can && l.CanRestore && l.BoardHealth == Health.Healthy && l.MemoryHealth == Health.Healthy);
        panel.Children.Add(zone == null ? restore : Even(8, restore,
            Btn(Loc.BoardOff.Text, () => Put(d, new SetLightEffect(LightEffect.Static, 0)), enabled: solid)));
        panel.Children.Add(Details("board-light", Loc.TechnicalDetails.Text, () => Lines(l.Status.Split('\n'))));
        return panel;
    }

    Element LampLight(Device d, Lighting l, double size = 150)
    {
        bool can = LockReason(d, l.Id) == null;
        var preview = lampPreview.GetValueOrDefault(d.Id);
        void Pick(uint c) { lampPreview[d.Id] = c; Put(d, new StaticColor(c)); }
        return V(16, LampMatrix(LampCount(d), preview, size),
            Wrap(Humanize(l.Status) is { Length: > 0 } s ? s : Loc.ManagedByWindowsDynamicLighting.Text, FSmall, Slate),
            SwatchRow(preview, can, Pick),
            Even(8, Btn(Loc.LightsOff.Text, () => { lampPreview[d.Id] = null; Put(d, new LightsOff()); }, enabled: can),
                Btn(Loc.ReleaseControl.Text, () => { lampPreview.Remove(d.Id); Put(d, new ReleaseLighting()); }, enabled: can && l.CanRelease)),
            Btn(Loc.OpenWindowsLightingSettings.Text, async () =>
            {
                if (!await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:personalization-lighting")))
                    Notify(Loc.CannotOpenLightingSettings.Text, fault: true);
            }));
    }

    Element MemoryLight(Device board, Lighting l)
    {
        var mem = Memory(l);
        bool can = LockReason(board, l.Id) == null && mem.Online && l.Memory?.Writable != false;
        if (l.Memory is { SupportsEffects: true } ram) return MemoryBench(board, l, ram);
        var preview = lampPreview.GetValueOrDefault(board.Id + "/memory");
        void Pick(uint c) { lampPreview[board.Id + "/memory"] = c; Put(board, new StaticColor(c)); }
        var panel = V(16, DimmArt(mem.Count, preview, mem.Online, 150));
        if (mem.Online)
        {
            panel.Children.Add(M(Loc.StaticColorAppliesWithBoardEffects.Text, Slate));
            panel.Children.Add(SwatchRow(preview, can, Pick));
        }
        else panel.Children.Add(Inner(V(4, T(Loc.RAMLightingDisconnected.Text, FBody, Ink, true), Wrap(mem.Text, FSmall, Slate)), 14));
        return panel;
    }

    Element ReceiverLight(Device d, ReceiverIndicators r)
    {
        bool can = LockReason(d, r.Id) == null;
        var draft = ledDraft ??= [r.Left, r.Middle, r.Right];
        var panel = V(14, ReceiverLeds(draft.Select(m => (IndicatorMode?)m).ToArray()));
        string[] sides = [Loc.LeftLED.Text, Loc.CenterLED.Text, Loc.RightLED.Text];
        for (int i = 0; i < 3; i++)
        {
            int index = i;
            panel.Children.Add(Columns(12, (0, T(sides[i], FSmall, Slate)), (1, Segmented(Enum.GetValues<IndicatorMode>()
                .Select(m => (LedName(m), draft[index] == m, (Action)(() => { draft[index] = m; Render(); }))), enabled: can))));
        }
        bool dirty = draft[0] != r.Left || draft[1] != r.Middle || draft[2] != r.Right;
        panel.Children.Add(Even(8, Btn(Loc.Restore.Text, () => { ledDraft = null; Render(); }, enabled: dirty),
            Btn(Loc.ApplyLEDSettings.Text, () => Put(d, new SetIndicators(draft[0], draft[1], draft[2])), P.Accent, P.OnAccent, enabled: can && dirty)));
        return panel;
    }


    Element LightingStudio() => V(16, Area(() => (epoch, LightCards().Count, LightScope(masterColor)), MasterBar), Area(() => string.Join("|", LightCards().Select(c => c.Key)), () =>
    {
        var cards = LightCards().Select(c => c.Card()).ToArray();
        if (cards.Length == 0) return Box(T(Loc.NoAdjustableLightingFound.Text, FBody, Slate));
        var (left, right) = (Top(V(16)), Top(V(16)));
        for (int i = 0; i < cards.Length; i++) (i % 2 == 0 ? left : right).Children.Add(cards[i]);
        return Even(16, left, right);
    }));

    // One card per light a device offers. Each follows its own device, so changing one lamp leaves the others alone.
    List<(string Key, Func<Element> Card)> LightCards()
    {
        var found = new List<(int Rank, string Key, Func<Element> Card)>();
        foreach (var d in Devices)
        {
            void Add(int rank, string kind, Func<Device, Element> build) => found.Add((rank, d.Id + ":" + kind, () => Fresh(() => Now(d) is { } now ? build(now) : new Border(), d.Id)));
            if (d.Find<KeyboardMatrix>() is { } matrix && CurrentBank(matrix) != null)
                Add(0, "effects", now =>
                {
                    if (now.Find<KeyboardMatrix>() is not { } m || CurrentBank(m) is not { } bank) return new Border();
                    var (stage, controls) = KeyboardEffects(now, m, bank, wide: false);
                    return LightCard(Loc.Keyboard.Text, StatusOf(now, m.Id), M(now.Model, Slate), stage, controls);
                });
            else if (d.Find<StaticBrightness>() != null)
                Add(0, "body", now => now.Find<StaticBrightness>() is not { } sb ? new Border() : LightCard(Loc.Keyboard.Text, StatusOf(now, sb.Id), M(now.Model, Slate), KeyboardLight(now, sb),
                    now.Find<KeyboardMatrix>() == null ? new Border() : Btn(Loc.Read10BuiltInEffects.Text, () => Sync(new RefreshKeyboardMatrix(), now.Id), enabled: !reads.Busy(now.Id) && Blocked(now, CapabilityId.KeyboardMatrix) == null)));
            if (d.Find<Lighting>() is { } l)
            {
                if (l.SupportsEffects)
                    Add(1, "board", now => now.Find<Lighting>() is not { } x ? new Border() : LightCard(Loc.BoardLightingZones.Text, x.CanTakeOver ? StatusLine(Loc.LightingBusy.Text, Amber) : StatusOf(now, x.Id, x.EffectsWritable ? Loc.Adjustable.Text : Loc.DisplayConsoleReadOnly.Text),
                        M(now.Model, Slate), BoardLight(now, x)));
                if ((l.SupportsEffects || l.Memory != null) && Memory(l).Present)
                    Add(2, "memory", now => now.Find<Lighting>() is not { } x ? new Border() : LightCard(Loc.RAMLighting.Text, StatusLine(Memory(x).Online ? Loc.ConsolesOnline.Text : Loc.Offline.Text, Memory(x).Online ? Mint : P.Muted), MemoryLight(now, x)));
                if (!l.SupportsEffects && l.Memory == null)
                    Add(3, "lamps", now => now.Find<Lighting>() is not { } x ? new Border() : LightCard(Loc.DynamicLighting.Text, StatusOf(now, x.Id, Loc.Adjustable.Text), M(now.Model + "  ·  " + LampCount(now) + Loc.LightingStudioLEDs.Text, Slate), LampLight(now, x)));
            }
            if (d.Find<Rgb>() != null)
                Add(4, "rgb", now => now.Find<Rgb>() is not { } rgb ? new Border() : LightCard(ShortName(now) + Loc.LightingZones.Text, StatusOf(now, rgb.Id), LightStrip(rgb.Colors.GetValueOrDefault(colorZone), rgb.Brightness), Lighting(now, rgb)));
            if (d.Find<ReceiverIndicators>() != null)
                Add(5, "receiver", now => now.Find<ReceiverIndicators>() is not { } r ? new Border() : LightCard(Loc.DesktopReceiverLEDs.Text, StatusOf(now, r.Id), M(now.Model, Slate), ReceiverLight(now, r)));
        }
        return found.OrderBy(f => f.Rank).Select(f => (f.Key, f.Card)).ToList();
    }

    Element MasterBar()
    {
        int count = LightCards().Count;
        var strip = new Border { Child = LightStrip(masterColor, 100, 58) };
        var hex = Entry(Loc.HexColor.Text, $"{masterColor:X6}", 6, mono: true);
        hex.Width = 92;
        hex.TextChanged += (_, _) =>
        {
            if (hex.Text.Length == 6 && uint.TryParse(hex.Text, System.Globalization.NumberStyles.HexNumber, null, out var c))
            { masterColor = c; strip.Child = LightStrip(c, 100, 58); }
        };
        var actions = H(8, Btn(Loc.ApplyToAll.Text, () => ApplyAllLights(masterColor), P.Accent, P.OnAccent), Btn(Loc.LightingStudioAllOff.Text, BlackoutAll), Btn(Loc.RestoreLighting.Text, RestoreAllLights, enabled: RestorePlan().Any(item => item.Patch != null)));
        var panel = V(16, Pair(Heading(Loc.DeskLighting.Text, "LIGHT"), StatusLine(Loc.LightGroups.Format(count), count > 0 ? Mint : P.Muted)),
            strip, Columns(14, (0, SwatchRow(masterColor, true, c => { masterColor = c; Render(); })),
                (0, H(6, T("#", FBody, Slate), hex)), (1, new Border()), (0, actions)));
        var scope = Wrap(LightScope(masterColor), FSmall, Slate);
        hex.TextChanged += (_, _) => scope.Text = LightScope(masterColor);
        panel.Children.Add(scope);
        if (undo.Current is { Retry: true } retry) panel.Children.Add(Btn(Loc.Retry.Text, () => TakeBack(retry)));
        if (lightReport != "") panel.Children.Add(Wrap(lightReport, FSmall, Slate));
        return Box(panel, pad: 24);
    }

    // A bridge that only drives memory has no board zones, so it takes the memory command directly.
    static bool MemoryOnly(Lighting l) => !l.SupportsEffects && l.Memory != null;
    static bool Effects(Device d) => d.Find<KeyboardMatrix>() is { Effects.IsEmpty: false } && d.Find<StaticBrightness>() == null;

    static string LightTarget(Lighting light) => MemoryOnly(light) ? Loc.RAMEffects.Text :
        !light.SupportsEffects ? Loc.DynamicLighting.Text : light.Memory?.Writable == true
            ? light.EffectsWritable ? Loc.BoardAndRAMEffects.Text : Loc.RAMEffects.Text : Loc.BoardEffects.Text;

    List<(Device D, string Name, Patch? Patch, string? Skip)> ColorPlan(uint color)
    {
        var plan = new List<(Device, string, Patch?, string?)>();
        foreach (var d in Devices)
        {
            if (d.Find<StaticBrightness>() is { } sb)
                plan.Add((d, Loc.Keyboard.Text, Skip(d, sb.Id) == null ? new SetOnboard(OnboardField.Color, (int)color, true) : null, Skip(d, sb.Id)));
            else if (Effects(d))
                plan.Add((d, Loc.Keyboard.Text, Skip(d, CapabilityId.KeyboardMatrix) == null ? new SetKeyboardEffect(KeyboardEffect.Static, Color: color, Confirmed: true) : null, Skip(d, CapabilityId.KeyboardMatrix)));
            if (d.Find<Lighting>() is { } l)
            {
                var why = Skip(d, l.Id);
                plan.Add((d, LightTarget(l), why != null ? null : MemoryOnly(l) ? new SetMemoryLight(MemoryAction.Static, color) : new StaticColor(color), why));
            }
            if (d.Find<Rgb>() is { } rgb)
            {
                var why = Skip(d, rgb.Id);
                var patch = why == null ? Appearance.SolidColor(rgb, color) : null;
                plan.Add((d, ShortName(d), patch, patch == null ? why ?? Loc.DevicePaletteDoesNotSupportThisColor.Text : null));
            }
        }
        return plan;
    }
    string? Skip(Device d, CapabilityId id) => Blocked(d, id);

    void ApplyAllLights(uint color)
    {
        RunLighting(Loc.LightingStudioAll.Format($"{color:X6}"), ColorPlan(color), id => lampPreview[id] = color);
    }
    string LightScope(uint color)
    {
        string Targets(List<(Device D, string Name, Patch? Patch, string? Skip)> plan)
        {
            var names = plan.Where(p => p.Patch != null).Select(p => $"{p.D.Model} ({p.Name})").Distinct().ToArray();
            return names.Length == 0 ? Loc.NoneFound.Text : string.Join(" · ", names);
        }
        return Loc.LightScope.Format(Targets(ColorPlan(color)), Targets(BlackoutPlan()), Targets(RestorePlan()));
    }

    void BlackoutAll() => RunLighting(Loc.LightingStudioAllOff.Text, BlackoutPlan(), id => lampPreview[id] = null);
    List<(Device D, string Name, Patch? Patch, string? Skip)> BlackoutPlan()
    {
        var plan = new List<(Device, string, Patch?, string?)>();
        foreach (var d in Devices)
        {
            if (d.Find<StaticBrightness>() is { } sb) plan.Add((d, Loc.Keyboard.Text, Skip(d, sb.Id) == null ? new SetStaticBrightness(0, true) : null, Skip(d, sb.Id)));
            else if (Effects(d)) plan.Add((d, Loc.Keyboard.Text, Skip(d, CapabilityId.KeyboardMatrix) == null ?
                new SetKeyboardEffect(d.Find<KeyboardMatrix>()!.CurrentEffect, Brightness: 0, Confirmed: true) : null, Skip(d, CapabilityId.KeyboardMatrix)));
            if (d.Find<Lighting>() is { } l) plan.Add((d, LightTarget(l),
                Skip(d, l.Id) != null ? null : MemoryOnly(l) ? new SetMemoryLight(MemoryAction.Off) : new LightsOff(), Skip(d, l.Id)));
            if (d.Find<Rgb>() is { } rgb) plan.Add((d, ShortName(d), Skip(d, rgb.Id) == null ? new LightsOff() : null, Skip(d, rgb.Id)));
        }
        return plan;
    }
    void RestoreAllLights() => RunLighting(Loc.LightingBaseline.Text, RestorePlan(), id => lampPreview.Remove(id));
    List<(Device D, string Name, Patch? Patch, string? Skip)> RestorePlan()
    {
        var plan = new List<(Device, string, Patch?, string?)>();
        foreach (var d in Devices)
        {
            var origin = initial.Devices.GetValueOrDefault(d.Id);
            if (d.Find<StaticBrightness>() is { } sb && origin?.Find<StaticBrightness>() is { } before)
            {
                var skip = Skip(d, sb.Id);
                if (KeyColor(origin) is uint c && c != KeyColor(d)) plan.Add((d, Loc.KeyboardColor.Text, skip == null ? new SetOnboard(OnboardField.Color, (int)c, true) : null, skip));
                if (before.Percent != sb.Percent) plan.Add((d, Loc.LightingStudioKeyboardBrightness.Text, skip == null ? new SetStaticBrightness(before.Percent, true) : null, skip));
            }
            else if (Effects(d) && CurrentBank(origin?.Find<KeyboardMatrix>()) is { } was && CurrentBank(d.Find<KeyboardMatrix>()) is { } now &&
                (was.Effect, was.Color, was.Brightness) != (now.Effect, now.Color, now.Brightness))
                plan.Add((d, Loc.Keyboard.Text, Skip(d, CapabilityId.KeyboardMatrix) == null ?
                    new SetKeyboardEffect(was.Effect, Color: was.Color, Brightness: was.Brightness, Confirmed: true) : null, Skip(d, CapabilityId.KeyboardMatrix)));
            if (d.Find<Lighting>() is { } l)
            {
                var skip = Skip(d, l.Id);
                if (MemoryOnly(l)) { if (l.Memory!.CanRestore) plan.Add((d, Loc.RAMEffects.Text, skip == null ? new SetMemoryLight(MemoryAction.Restore) : null, skip)); }
                else if (l.CanRestore) plan.Add((d, LightTarget(l), skip == null ? new RestoreLighting() : null, skip));
                else if (l.CanRelease) plan.Add((d, Loc.DynamicLightingReleaseToWindows.Text, skip == null ? new ReleaseLighting() : null, skip));
            }
            if (d.Find<Rgb>() is { } rgb && origin?.Find<Rgb>() is { } first && !SameValues(first, rgb))
                plan.Add((d, ShortName(d), Skip(d, rgb.Id) == null ? new SetRgb(first.Colors, first.Brightness) : null, Skip(d, rgb.Id)));
        }
        return plan;
    }

    // Applies straight away. Every light it touched can be put back in one step.
    void RunLighting(string title, List<(Device D, string Name, Patch? Patch, string? Skip)> plan, Action<string> succeeded)
    {
        if (ReadOnly) { ExplainReadOnly(); return; }
        var go = plan.Where(p => p.Patch != null).ToList();
        var skipped = plan.Where(p => p.Patch == null).Select(p => $"{p.Name}（{p.Skip ?? Loc.NoChanges.Text}）").ToList();
        if (go.Count == 0)
        {
            lightReport = plan.Count == 0 ? Loc.NoLightsNeedAdjusting.Text : Loc.NoWritableLightsSkipped.Text + string.Join("、", skipped);
            if (page == "desk") Notify(lightReport, key: "look");
            Render();
            return;
        }
        Post(WriteQueue.Everything, "lighting", async () =>
        {
            var done = new List<string>();
            var fixedOnes = new List<string>();
            var back = ImmutableArray.CreateBuilder<Write>();
            foreach (var p in go)
            {
                if (state.Devices.GetValueOrDefault(p.D.Id) is not { } before) { skipped.Add(Loc.LightingStudioRemoved.Format(p.Name)); continue; }
                var steps = Appearance.Undo(before, p.Patch!);
                Reply reply;
                try { reply = await hub.ExecuteAsync(new Write(p.D.Id, Appearance.Approve(p.Patch!))); }
                catch (ObjectDisposedException) { return; }
                if (closed) return;
                state = reply.State;
                if (!reply.Success) { skipped.Add($"{p.Name}（{OutcomeName(reply.Outcome)}）"); continue; }
                done.Add(p.Name);
                succeeded(p.D.Id);
                if (steps.IsEmpty) fixedOnes.Add(p.Name);
                // Undo runs backwards, so two changes to one device end where they began.
                else back.InsertRange(0, steps.Select(x => new Write(p.D.Id, x)));
            }
            lightReport = (done.Count > 0 ? Loc.LightingStudioAppliedLabel.Text + string.Join("、", done.Distinct()) : Loc.NoLightingChangesApplied.Text) +
                (skipped.Count > 0 ? Loc.LightingStudioSkipped.Text + string.Join("、", skipped) : "");
            epoch++;
            if (done.Count == 0) { Notify(Loc.NoLightingChangesApplied.Text, fault: true, key: "look"); return; }
            undo.RecordBatch(back.ToImmutable(), fixedOnes.Count);
            var note = Loc.AppliedLightGroups.Format(title, done.Count) +
                (skipped.Count > 0 ? Loc.SkippedGroupsSeeLightingStudio.Format(skipped.Count) : "") +
                (fixedOnes.Count > 0 ? Loc.CannotBeUndone.Format(string.Join("、", fixedOnes)) : "");
            if (undo.Current is { } entry) toasts.Show(note, Loc.Undo, () => TakeBack(entry), key: "look");
            else toasts.Show(note, key: "look");
        });
    }
}
