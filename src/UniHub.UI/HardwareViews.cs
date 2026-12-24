namespace UniHub.UI;

public sealed partial class MainWindow
{
    static Metric? Pick(Device? d, params string[] keys) =>
        keys.Select(k => FindMetric(d, k)).FirstOrDefault(m => m != null);

    static DeviceAsset? AssetFor(Device d) => DeviceAssetResolver.Find(d);
    Element Art(Device d, double width, double height, Func<Element> vector, bool island, double lift = .045)
        => Portrait(d, Product(AssetFor(d), width, height, vector, island, lift));

    // The photographs on screen, by device. On the way from the workbench to the focus page the same picture flies across.
    readonly Dictionary<string, Element> portraits = [];
    string? flying;
    Element Portrait(Device d, Element art) => portraits[d.Id] = art;
    void TakeOff(string id)
    {
        flying = portraits.TryGetValue(id, out var art) && art.IsLoaded && Motion.TakeOff(art) ? id : null;
        portraits.Clear();
    }
    // Called once the new page stands. Without a counterpart on it the picture is let go.
    void Land()
    {
        if (flying is not { } id) return;
        flying = null;
        if (portraits.TryGetValue(id, out var art) && !art.IsLoaded) Motion.Land(art); else Motion.Abort();
    }
    // Only reached when no console applies, for example a keyboard that returned no onboard data.
    Element HardwareFocus(Device d)
    {
        if (d.Category is DeviceCategory.Deck or DeviceCategory.Controller) return DeckFocus(d);
        var card = V(14, Heading(DeviceName(d)), Wrap(d.Connected ? Loc.NoValidOnboardDataCheckTheConnection.Text : Loc.DeviceDisconnected.Text, FBody, Slate));
        foreach (var detail in d.Details) card.Children.Add(T(detail, FBody, Slate));
        return Box(card);
    }

    Element GraphicsReadings(Device d)
    {
        var id = d.Id;
        return Area(() => string.Join("|", Cap<Telemetry>(id)?.Metrics.Select(m => m.Key + m.Unit) ?? []), () =>
        {
            var columns = new[] { Top(V(10)), Top(V(10)), Top(V(10)) };
            int i = 0;
            foreach (var m in Cap<Telemetry>(id)?.Metrics.Where(m => !m.Key.StartsWith("health")) ?? [])
                columns[i++ % 3].Children.Add(Pair(T(m.Label, FSmall, Slate), m.Unit == "" || m.Status != null
                    ? Reading(() => FindMetric(Now(d), m.Key) is { } live ? UiPolicy.TelemetryText(live) : "—", FSmall)
                    : H(5, LiveValue(d, m, FSmall, Ink), M(m.Unit, P.Muted))));
            return Box(V(18, Pair(Heading(Loc.Telemetry.Text, "SENSOR"), StatusOf(d, CapabilityId.Telemetry)), Columns(32, (1, columns[0]), (1, columns[1]), (1, columns[2]))), pad: 24);
        });
    }

    // Power plan and the scenes that change it, next to what they influence.
    Element PowerBench(Device d)
    {
        var id = d.Id;
        var scenes = Whole(() =>
        {
            var card = V(14, Pair(Heading(Loc.PerformanceScenes.Text, "SCENE"), Btn(Loc.HardwareViewsRestoreBaseline.Text, () => Send(new RevertScene()), enabled: state.ActiveScene is "performance" or "balanced" or "quiet")));
            var known = state.Scenes.Where(s => s.Id is "performance" or "balanced" or "quiet").ToArray();
            if (known.Length == 0) card.Children.Add(Note(Loc.NoPerformanceScenesAvailable.Text));
            else foreach (var scene in known)
            {
                var issue = SceneIssue(scene);
                var button = Btn(scene.Id == "balanced" ? Loc.BalancedRecommended.Text : Loc.Reported(scene.Name),
                    () => Send(new ApplyScene(scene.Id)), enabled: !ReadOnly && state.ActiveScene == null && issue == null);
                button.Choose(state.ActiveScene == scene.Id);
                card.Children.Add(V(4, button, Wrap(state.ActiveScene == null && issue != null ? issue : SceneScope(scene), FCaption, Slate)));
            }
            card.Children.Add(Wrap(Loc.ChangesTheWindowsPowerPlanAndGPU.Text, FSmall, Slate));
            return Box(card);
        });
        var plan = Card(id, () =>
        {
            var card = V(14, Pair(Heading(Loc.PowerPlan.Text, "POWER"), Reading(() => Cap<PowerPlan>(id) is { } p ? Loc.HardwareViewsUSBSelectiveSuspend.Text + (p.UsbStatusKnown ? OnOff(p.UsbSelectiveSuspend) : Loc.Unknown.Text) : "", FCaption, Slate, false)));
            if (Cap<PowerPlan>(id) is not { } now) { card.Children.Add(Note(Loc.PowerPlanUnavailable.Text)); return Box(card); }
            card.Children.Add(Strip(id, Enum.GetValues<Plan>().Select(m => (m, PlanName(m))).ToArray(), () => Cap<PowerPlan>(id)?.Mode,
                mode => { if (Cap<PowerPlan>(id) is { } p) Put(d, new SetPowerPlan(mode, p.UsbSelectiveSuspend)); }, Blocked(Now(d) ?? d, now.Id) == null));
            card.Children.Add(Wrap(now.Guidance, FSmall, Slate));
            if (Blocked(Now(d) ?? d, now.Id) is { } why) card.Children.Add(Note(why, true));
            return Box(card);
        });
        var right = V(16);
        right.Children.Add(Fresh(() =>
        {
            var links = V(12, Heading(Loc.Ethernet.Text, "SYSTEM"));
            if (Now(d)?.Find<PlatformNetwork>() is not { } net) { links.Children.Add(Note(Loc.NoWiredConnectionDetected.Text)); return Box(links); }
            foreach (var link in net.Links)
                links.Children.Add(Pair(T(link.Label, FBody), M(Speed(link) + (link.Status != null && link.Value > 0 ? Loc.ReducedSpeed.Text : ""), link.Status == null ? Ink : Amber, FSmall)));
            links.Children.Add(Pair(T(net.WakeTarget == "" ? Loc.NoWakeTarget.Text : Loc.WakeTargetRegistered.Text, FSmall, Slate), Btn(Loc.WakeOverLAN.Text, () => Put(d, new WakeTv()), enabled: Blocked(Now(d)!, net.Id) == null)));
            return Box(links);
        }, id));
        if (!d.Details.IsEmpty)
        {
            var attached = V(10, Heading(Loc.OnboardDesktopDevices.Text, "SYSTEM"));
            foreach (var detail in d.Details) attached.Children.Add(Wrap(Humanize(detail) is { Length: > 0 } h ? h : detail, FSmall, Slate));
            right.Children.Add(Box(attached));
        }
        return Sheet(Columns(16, (11, Top(V(16, scenes, plan))), (9, Top(right))));
    }

    Element SensorSheet(Device d)
    {
        var id = d.Id;
        return Area(() => (epoch, string.Join("|", Cap<Telemetry>(id)?.Metrics.Select(m => m.Key + (m.Unit == "RPM" && m.Value == 0)) ?? [])), () =>
        {
            var list = V(10, Pair(Heading(Loc.AllSensors.Text, "SENSOR"), StatusOf(d, CapabilityId.Telemetry, Loc.Service.Text)));
            if (Cap<Telemetry>(id) is { } telemetry) BoardReadings(list, d, telemetry);
            return Box(list, pad: 24);
        });
    }

    Element BoardLights(Device d) => Fresh(() =>
    {
        if (Now(d) is not { } now || now.Find<Lighting>() is not { } l) return Box(Note(Loc.NoBoardLightingInterface.Text));
        var ram = Memory(l);
        var left = LightCard(Loc.BoardLightingZones.Text, l.CanTakeOver ? StatusLine(Loc.LightingBusy.Text, Amber) : StatusOf(now, l.Id, l.EffectsWritable ? Loc.Adjustable.Text : Loc.DisplayConsoleReadOnly.Text), BoardLight(now, l));
        return !ram.Present ? left : Columns(16, (11, left), (9, LightCard(Loc.RAMLighting.Text, StatusLine(ram.Online ? Loc.ConsolesOnline.Text : Loc.Offline.Text, ram.Online ? Mint : P.Muted), MemoryLight(now, l))));
    }, d.Id);

    void BoardReadings(StackPanel left, Device device, Telemetry data)
    {
        left.Spacing = 8;
        var metrics = data.Metrics;
        Element Value(Metric metric)
        {
            string name = metric.Key switch
            {
                "board.aux" => Loc.BoardAuxiliary.Text,
                "pump.1" => Loc.Pump.Text,
                _ => metric.Label.Replace("System Fan #", Loc.SystemFan.Text).Replace(Loc.HardwareViewsTemperature.Zh, "").Replace(Loc.Voltage.Zh, "")
            };
            return Pair(T(name, FSmall, Slate), H(5, LiveValue(device, metric, FBody, Ink), M(metric.Unit, P.Muted)));
        }
        void Group(string label, IEnumerable<Metric> items, int columns = 2)
        {
            var rows = items.Chunk(columns).ToArray();
            if (rows.Length == 0) return;
            var head = T(label, FCaption, P.Muted, true);
            head.Margin = new(0, 8, 0, 0);
            left.Children.Add(head);
            foreach (var row in rows)
                left.Children.Add(Even(24, row.Select(Value).Concat(Enumerable.Range(0, columns - row.Length)
                    .Select(_ => (Element)new Border())).ToArray()));
        }
        Group(Loc.CPU.Text, metrics.Where(m => m.Key.StartsWith("cpu.")));
        Group(Loc.BoardTemperatures.Text, metrics.Where(m => m.Unit == "°C" && !m.Key.StartsWith("cpu.") && !m.Key.StartsWith("nvme")));
        Group(Loc.FansPump.Text, metrics.Where(m => m.Unit == "RPM" && m.Value > 0));
        Group(Loc.HardwareViewsVoltage.Text, metrics.Where(m => m.Unit == "V"));
        Group(Loc.Storage.Text, metrics.Where(m => m.Key is "nvme" or "nvme.1" or "nvme.2"), 1);
        var idle = metrics.Where(m => m.Unit == "RPM" && m.Value == 0).ToArray();
        left.Children.Add(Btn(allSensors ? Loc.HideDetails.Text : Loc.MoreReadingsStoppedOrDisconnected.Format(idle.Length),
            () => { allSensors = !allSensors; Render(); }, height: 34));
        if (!allSensors) return;
        Group(Loc.StoppedHeaders.Text, idle);
        foreach (var m in metrics.Where(m => m.Key is "bios" or "pcie" or "board.chip" || m.Key.StartsWith("health")))
            left.Children.Add(Pair(T(m.Label, FSmall, Slate), M(m.Status ?? "—", Ink)));
        Group(Loc.Other.Text, metrics.Where(m => m.Unit is not ("°C" or "V" or "RPM") && m.Status == null && !m.Key.StartsWith("cpu.")));
    }

    static string FormTitle(Device d) => UiPolicy.Form(d) switch
    {
        Accessory.Lighting => Loc.DynamicLighting.Text,
        Accessory.Keys => Loc.DesktopKeyDeck.Text,
        Accessory.Cooler => Loc.CoolerDisplay.Text,
        Accessory.Panel => Loc.AuxiliaryDisplay.Text,
        _ => DeviceName(d)
    };

    Element AccessoryArt(Device d) => UiPolicy.Form(d) switch
    {
        Accessory.Keys => KeyGridArt(3, 5, d.Connected),
        Accessory.Cooler => CoolerScreenArt(Pick(Devices.FirstOrDefault(x => x.Category == DeviceCategory.System &&
            x.Find<Telemetry>() != null), "cpu.tctl", "tctl") is { } cpu ? $"{cpu.Value:0}°" : "—", d.Connected),
        Accessory.Panel => StripScreenArt(d.Connected),
        _ => Icon(Symbol(d), 96, Slate)
    };

    Element DeckFocus(Device d)
    {
        var info = V(14, Pair(Heading(Loc.Status.Text, "SYSTEM"), StatusLine(d.Connected ? Humanize(d.Label) is { Length: > 0 } s ? s : Loc.ConsolesOnline.Text : Loc.Offline.Text, d.Connected ? Mint : P.Muted)));
        info.VerticalAlignment = VerticalAlignment.Top;
        foreach (var line in d.Details.Skip(1))
        {
            var human = Humanize(line);
            if (human.Length > 0) info.Children.Add(Inner(Columns(12, (0, Dot(d.Connected ? Mint : P.Muted, 6)), (1, Wrap(human, FBody, Ink))), 14, 14));
        }
        if (d.Category == DeviceCategory.Controller && d.Details.Length == 1)
            info.Children.Add(Inner(Wrap(Humanize(d.Details[0]), FBody, Ink), 14, 14));
        if (d.Find<Lighting>() is { } light)
        {
            Element Row(string text) => Inner(Columns(12, (0, Dot(d.Connected ? Mint : P.Muted, 6)), (1, Wrap(text, FBody, Ink))), 14, 14);
            info.Children.Add(Row(Loc.AddressableLEDsWindowsDynamicLighting.Format(LampCount(d))));
            info.Children.Add(Row(light.CanRelease ? Loc.UniHubHasControlReleaseToWindowsAt.Text : Loc.ForegroundAppHasPriorityUniHubWillNot.Text));
            info.Children.Add(Row(Loc.StaticColorAndOffOnlyNoReceiver.Text));
        }
        info.Children.Add(Details("deck-" + d.Id, Loc.TechnicalDetails.Text, () => Lines(d.Details)));
        Element stage;
        if (d.Find<Lighting>() is { } lamp)
            stage = V(18, Pair(Heading(Loc.DynamicLighting.Text, "LIGHT"), StatusOf(d, lamp.Id, Loc.Adjustable.Text)),
                M(Loc.HardwareViewsLEDs.Format(d.Model, LampCount(d)), Slate), LampLight(d, lamp, 230));
        else
        {
            var art = AccessoryArt(d);
            string note = UiPolicy.Form(d) switch
            {
                Accessory.Keys => Loc.Value35KeysDetectionOnlyNoInput.Text,
                Accessory.Cooler or Accessory.Panel => Loc.StreamingSafeguardsReadyTheScreenStaysBlack.Text,
                _ => Loc.HardwareViewsDetectionOnly.Text
            };
            var frame = Inner(art, 28, 20);
            stage = V(18, Pair(Heading(FormTitle(d), "SYSTEM"), StatusLine(d.Connected ? Loc.Detected.Text : Loc.Offline.Text, d.Connected ? Mint : P.Muted)),
                M(d.Model, Slate), frame, M(note, P.Muted));
        }
        stage.VerticalAlignment = VerticalAlignment.Top;
        return Columns(18, (11, Box(stage)), (9, Box(info)));
    }
}
