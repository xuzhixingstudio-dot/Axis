namespace UniHub.UI;

public sealed partial class MainWindow
{
    void ExplainReadOnly()
    {
        toasts.Show(Loc.LiveReadOnlyModeKeepsAllSettings.Text, key: "readonly", seconds: 5);
    }

    Device? LiveDevice(string id) => state.Devices.GetValueOrDefault(id);
    Border ReadOnlyCard(Element content, double pad = 22)
    {
        var card = Box(content, pad: pad);
        card.Tapped += (_, _) => ExplainReadOnly();
        return card;
    }
    static Metric? FindMetric(Device? d, string key) =>
        d?.Find<Telemetry>()?.Metrics.FirstOrDefault(m => m.Key == key);

    // Keep updating numeric text in place between inventory refreshes.
    bool LiveLayoutChanged(HubSnapshot previous)
    {
        if (previous.Devices.Count != state.Devices.Count || !previous.Live!.Diagnostics.SequenceEqual(state.Live!.Diagnostics) ||
            !previous.Live!.Unavailable.SequenceEqual(state.Live!.Unavailable)) return true;
        foreach (var d in Devices)
        {
            var old = previous.Devices.GetValueOrDefault(d.Id);
            if (old == d) continue;
            // Pipe deserialization creates new immutable collections on every pull.
            if (old?.FriendlyName != d.FriendlyName || old?.PhysicalGroupKey != d.PhysicalGroupKey) return true;
            if (daemon && old != null && old.Model == d.Model && old.Label == d.Label &&
                old.Connected == d.Connected && Bad(old) == Bad(d) &&
                old.Find<Telemetry>() is { } oldData && d.Find<Telemetry>() is { } newData &&
                oldData.Source == newData.Source && oldData.Metrics.SequenceEqual(newData.Metrics)) continue;
            if (old?.Find<AudioRouting>() is { } a && d.Find<AudioRouting>() is { } b &&
                a.DefaultEndpoint == b.DefaultEndpoint && a.Endpoints.Count == b.Endpoints.Count &&
                a.Endpoints.Values.All(e => b.Endpoints.GetValueOrDefault(e.Id) == e)) continue;
            if (d.Category != DeviceCategory.Gpu || old == null || old.Model != d.Model || Bad(old) != Bad(d)
                || old.Find<Telemetry>() is not { } prior || d.Find<Telemetry>() is not { } current
                || prior.Source != current.Source
                || FindMetric(old, "pcie") != FindMetric(d, "pcie")
                || !prior.Metrics.Select(m => m.Key).SequenceEqual(current.Metrics.Select(m => m.Key)))
                return true;
        }
        return false;
    }

    Element LiveView()
    {
        var title = page switch { "focus" => Loc.GPUSystem.Text, "av" => Loc.AudioVideo.Text, "safety" => Loc.SafetyDiagnostics.Text, _ => Loc.LiveDevices.Text };
        var missing = state.Live!.Unavailable;
        if (daemon && state.Devices.IsEmpty && page != "safety")
            return Box(V(16, T(Loc.Service.Text, FBody, P.IslandUnit, true),
                T(missing.Length > 0 ? Loc.DaemonDisconnected.Text : Loc.ConnectingToUniHubDaemon.Text, 28, P.IslandText, true),
                T(Loc.RetryingAutomaticallyCheckThatTheServiceIs.Text, 15, P.IslandText)), P.Island, 28, 30, P.IslandEdge);
        var heading = Pair(T(title, FTitle, Ink, true),
            missing.Length == 0 ? H(9, Dot(), M(Environment.MachineName, Ink, 13), T(daemon ? Loc.ServiceData.Text : Loc.LocalData.Text, 13, Slate))
                : Tag(page == "safety" ? Loc.ReadUnavailable.Text + string.Join(" · ", missing) : Loc.PartialData.Text, P.MissingPanel, Amber));
        var body = page switch
        {
            "desk" when daemon => Columns(18, (56, V(18, GraphicsCard(), PeripheralCard())),
                (44, V(18, BoardCard(false), GraphicsDetails()))),
            "focus" when daemon => Even(18, V(18, GraphicsCard(), GraphicsDetails()), V(18, BoardCard(true))),
            "focus" => Even(18, V(18, GraphicsCard(), GraphicsDetails()), V(18, BoardCard(true), NetworkCard())),
            "av" => Even(18, AudioCard(), V(18, DisplayCard(true), PeripheralCard())),
            "safety" => LiveSafety(),
            _ => Columns(18, (56, V(18, GraphicsCard(), Even(18, BoardCard(false), PeripheralCard()))),
                (44, V(18, AudioCard(), DisplayCard(false))))
        };
        foreach (var column in body.Children.OfType<StackPanel>()) column.VerticalAlignment = VerticalAlignment.Top;
        var view = V(20, heading, body);
        if (page == "desk" && LiveDevice("network") is { } network)
        {
            var items = new List<Element> { V(6, T(Loc.Power.Text, FCaption, Slate), T(Loc.LivePowerPlan.Text + network.Model, 16, Ink, true)) };
            foreach (var link in network.Find<Telemetry>()?.Metrics.Take(4) ?? [])
                items.Add(V(6, T(link.Label, 12, Slate), M(Speed(link), link.Status == null ? P.Tone : Amber, 16)));
            view.Children.Add(ReadOnlyCard(Even(24, items.ToArray())));
        }
        return view;
    }

    Element GraphicsCard()
    {
        var gpu = LiveDevice("gpu");
        Element Gauge(string key, string label, double size)
        {
            var metric = FindMetric(gpu, key);
            return V(3, T(label, 14, P.IslandCaption), metric == null ? T("—", size, P.IslandSecondary)
                : Baseline(8, LiveValue(gpu!, metric, size, P.IslandText), M(metric.Unit, P.IslandUnit, 16)));
        }
        Element top = H(12, Icon("\uE950", 22, P.IslandUnit), T(gpu == null ? Loc.GPUUnavailable.Text : FirstScreenPolicy.Name(gpu), 21, P.IslandText, true));
        if (page != "focus") top = Pair(top, Btn(Loc.SystemDetails.Text, () => Navigate("focus"), P.IslandAction, P.OnIslandAction));
        var footer = Pair(M(FindMetric(gpu, "pcie")?.Status ?? Loc.PCIeLinkUnavailable.Text, P.IslandText, 13),
            M(gpu?.Label ?? Loc.NoDeviceDetected.Text, P.IslandUnit, 13));
        return Box(V(24, top, Even(14, Gauge("core", Loc.CoreTemp.Text, 55), Gauge("board", Loc.BoardPower.Text, 55)),
            new Border { Height = 1, Background = B(P.IslandInset) },
            Even(14, Gauge("clock", Loc.CoreClock.Text, 28), Gauge("vram", Loc.VRAMUsed.Text, 28), Gauge("fan", Loc.Fan1.Text, 28)),
            footer), P.Island, 28, 30, P.IslandEdge);
    }

    Element GraphicsDetails()
    {
        var gpu = LiveDevice("gpu");
        var t = gpu?.Find<Telemetry>();
        var panel = V(15, Heading(Loc.GPUSettings.Text, "THERMAL"), M(t == null ? Loc.LiveReadUnavailable.Text : Loc.DisplayConsoleReadOnly.Text), Rule());
        foreach (var metric in t?.Metrics ?? [])
        {
            if (metric.Key is "core" or "board" or "clock" or "vram" or "fan" or "pcie") continue;
            panel.Children.Add(Pair(T(metric.Label), H(6, LiveValue(gpu!, metric, 15, Ink), M(metric.Unit, P.Tone))));
        }
        return ReadOnlyCard(panel);
    }

    string BoardStatus()
    {
        var d = LiveDevice("board");
        if (d == null) return Loc.PlatformUnavailable.Text;
        if (!Bad(d)) return Loc.SensorDataComplete.Text;
        return d.Find<Telemetry>()?.Source.Split(" · ").Last() switch
        {
            "ElevationRequired" => Loc.LimitedPermissionsSomeSensorsUnavailable.Text,
            "PawnIoReadUnavailable" => Loc.PawnIOReadingsUnavailable.Text,
            "PawnIoNotRunning" or "PawnIOUnavailable" => Loc.PawnIONotReadySensorsLimited.Text,
            _ => Loc.SomeSensorsUnavailable.Text
        };
    }

    Element BoardCard(bool full)
    {
        var d = LiveDevice("board");
        var panel = V(15, Pair(Heading(Loc.LiveSystem.Text, "SYSTEM"), full ? Tag(Loc.DisplayConsoleReadOnly.Text) :
            Btn(Loc.Details.Text, () => Navigate("focus"), height: 28)),
            T(d == null ? Loc.BoardUnavailable.Text : FirstScreenPolicy.Name(d), 17, Ink, true), T(d?.Label ?? Loc.CPUUnavailable.Text, 14, Slate),
            M(FindMetric(d, "bios")?.Status ?? Loc.BIOSDataUnavailable.Text), Rule(),
            H(9, Dot(d == null || Bad(d) ? Amber : Mint), T(BoardStatus(), 13, Slate)));
        var metrics = d?.Find<Telemetry>()?.Metrics ?? [];
        static string Field(Metric metric) => metric.Key.Split('.')[0];
        static bool IsDrive(Metric metric) => Field(metric) is "nvme" or "health" or "nvmeWarning" or "nvmeCritical" or "smart";
        var drives = metrics.Where(IsDrive).GroupBy(m => m.Key[Field(m).Length..]).ToArray();
        if (drives.Length > 0 && !full && !daemon)
        {
            var temps = drives.Take(3).Select(g => g.FirstOrDefault(m => Field(m) == "nvme"))
                .Select(m => m == null ? "—" : Number(m) + " °C");
            panel.Children.Add(Pair(M("NVMe"), M(string.Join("  /  ", temps), P.Tone, 13)));
        }
        if (full)
        {
            foreach (var drive in drives)
            {
                var health = drive.FirstOrDefault(m => Field(m) == "health");
                var temp = drive.FirstOrDefault(m => Field(m) == "nvme");
                var name = (health ?? temp ?? drive.First()).Label;
                var end = name.LastIndexOf(' ');
                var label = end > 0 ? name[..end] : name;
                var detail = drive.Where(m => m != health && m != temp)
                    .Select(m => $"{(m.Label.StartsWith(label, StringComparison.Ordinal) ? m.Label[label.Length..].Trim() : m.Label)}  {Number(m)} {m.Unit}");
                var info = V(4, T(label, 14, Ink, true));
                if (detail.Any()) info.Children.Add(T(string.Join("    ·    ", detail), 12, Slate));
                panel.Children.Add(Columns(14, (1, info),
                    (0, M(temp == null ? "—" : $"{Number(temp)} °C", Ink, 18)),
                    (0, Tag(health?.Status ?? Loc.Unknown.Text, Inset, health?.Value == 0 ? P.Tone : Amber))));
            }
        }
        if (daemon || full)
        {
            foreach (var m in full ? metrics : metrics.Where(m => m.Key is "cpu.tctl" or "cpu.power" or "cpu.ccd1" or "cpu.ccd2" or "tctl" or "package" or "vrm" or "ddr5"))
            {
                if (m.Key is "bios" or "pcie" || IsDrive(m)) continue;
                panel.Children.Add(Pair(T(m.Label), Tag(m.Status ?? $"{Number(m)} {m.Unit}")));
            }
        }
        return Box(panel);
    }

    static string Speed(Metric m) => m.Value == 0 ? m.Status ?? "—" :
        m.Value >= 1000 ? $"{m.Value / 1000:0.###} Gbps" : $"{m.Value} Mbps";

    Element NetworkCard()
    {
        var d = LiveDevice("network");
        var panel = V(15, Pair(Heading(Loc.PowerNetwork.Text), Tag(Loc.LivePowerPlan.Text + (d?.Model ?? Loc.Unavailable.Text))), Rule());
        foreach (var m in d?.Find<Telemetry>()?.Metrics ?? [])
        {
            panel.Children.Add(Pair(T(m.Label), M(Speed(m), m.Status == null ? P.Tone : Amber, 14)));
            if (m.Value > 0 && m.Status != null) panel.Children.Add(T(m.Status, 12, Amber));
        }
        return ReadOnlyCard(panel);
    }

    Element PeripheralCard()
    {
        var screen = FirstScreenPolicy.Create(state);
        var body = V(12, Pair(Heading(Loc.Devices.Text), Tag(Loc.DisplayConsoleReadOnly.Text)));
        foreach (var d in screen.Primary.Where(d => d.Category is DeviceCategory.Pointer or DeviceCategory.Audio or DeviceCategory.Keyboard))
            body.Children.Add(Columns(13, (0, Box(Icon(Symbol(d), 20), Inset, 14, 12)),
                (1, V(5, T(FirstScreenPolicy.Name(d), 16, Ink, true), T(DeviceName(d), 13, Slate))), (0, Dot(Mint))));
        if (screen.Discovered.Length > 0)
        {
            body.Children.Add(T(Loc.Discovered.Text, FSmall, Slate));
            foreach (var d in screen.Discovered) body.Children.Add(T(FirstScreenPolicy.Name(d), FBody, Ink));
        }
        if (body.Children.Count == 1) body.Children.Add(T(Loc.NoDeviceDetected.Text, FSmall, Slate));
        return ReadOnlyCard(body);
    }

    Element AudioCard()
    {
        var audio = With<AudioRouting>()?.Find<AudioRouting>();
        var panel = V(P.Dark ? 7 : 14, Pair(Heading(Loc.PlaybackDevice.Text, "AUDIO"), Tag(Loc.LiveReadOnly.Format(audio?.Endpoints.Count ?? 0))));
        if (audio == null || audio.Endpoints.IsEmpty) panel.Children.Add(T(Loc.NoPlaybackEndpointFound.Text, 14, Slate));
        else foreach (var e in audio.Endpoints.Values.OrderByDescending(e => e.Id == audio.DefaultEndpoint).ThenBy(e => e.Label))
        {
            bool active = e.Id == audio.DefaultEndpoint;
            var volume = e.Muted ? Loc.LiveMuted.Format(e.Volume) : $"{e.Volume}%";
            var row = Columns(10, (0, Icon(e.Muted ? "\uE74F" : "\uE767", 15, active ? P.Tone : Slate)),
                (1, T(e.Label, 14, Ink, active)),
                (0, M(active ? Loc.LiveDefault.Text + volume : volume, active ? Ink : Slate, 13)));
            if (active && P.Dark)
            {
                var meter = Track(e.Volume, 0, 100, 1, _ => { }, true);
                EnableTrack(meter, false);
                var highlight = Box(V(0, row, meter), P.Island, 16, 7, P.IslandEdge);
                highlight.Padding = new(12, 9, 12, 5);
                panel.Children.Add(highlight);
            }
            else panel.Children.Add(active ? Box(row, Inset, 16, 15, Pine) : AudioRow(row, 4));
        }
        return ReadOnlyCard(panel, pad: 24);
    }

    Element DisplayCard(bool full)
    {
        var panel = V(15, Pair(Heading(Loc.DisplayOutputs.Text, "DISPLAY"), Tag(Loc.DDCCIReadOnly.Text)));
        var outputs = Devices.Where(d => d.Category == DeviceCategory.Display && d.Find<DisplayTopology>() != null && !FirstScreenPolicy.HiddenTv(state, d)).ToArray();
        if (outputs.Length == 0) panel.Children.Add(T(Loc.NoActiveDisplayFound.Text, 14, Slate));
        foreach (var d in outputs)
        {
            var screen = d.Find<DisplayTopology>()?.Outputs.FirstOrDefault();
            if (screen == null) continue;
            panel.Children.Add(Pair(V(6, T(FirstScreenPolicy.Name(d), 17, Ink, true), M($"{screen.Width} × {screen.Height}  /  {d.Label}")),
                Baseline(6, T(screen.Hz > 0 ? screen.Hz.ToString() : "—", 32, Ink, true, true), M("Hz", P.Tone, 15))));
            panel.Children.Add(Rule());
            var items = d.Find<DisplayDdc>()?.Items.Values.OrderBy(v => v.Code).ToArray() ?? [];
            if (items.Length == 0) panel.Children.Add(T(Loc.DDCCIReadingsUnavailable.Text, 14, Slate));
            else if (full)
                foreach (var v in items)
                    panel.Children.Add(Pair(T(DisplayMenu.Label(v)), M(DisplayMenu.Value(d.Find<DisplayDdc>(), v.Code, v.Value), Ink, 14)));
            else panel.Children.Add(Even(8, items.Select(v => Box(V(4, T(DisplayMenu.Label(v), 12, Slate),
                M(DisplayMenu.Value(d.Find<DisplayDdc>(), v.Code, v.Value).Split(" (")[0], Ink, 18)), Inset, 13, 11)).ToArray()));
        }
        return ReadOnlyCard(panel, pad: 24);
    }

    Grid LiveSafety()
    {
        var policy = Box(V(20, H(10, Icon("\uE72E", 20, P.Tone), T(Loc.DisplayConsoleReadOnly.Text, FBody, P.Tone, true)),
            T(Loc.LiveReadOnlyMode.Text, 28, Ink, true),
            T(Loc.OnlyAvailableOSAndDeviceReadingsAre.Text, 15, Slate),
            Btn(Loc.AboutThisMode.Text, ExplainReadOnly, P.Accent, P.OnAccent)), CardFill, 25, 28);
        var guards = Box(V(19, Heading(Loc.ControlPermissions.Text, "SAFETY"), Rule(),
            Pair(T(Loc.VolumeMuteAndDefaultPlayback.Text), Tag(Loc.DisplayConsoleReadOnly.Text)),
            Pair(T(Loc.BrightnessInputAndLayout.Text), Tag(Loc.DisplayConsoleReadOnly.Text)),
            Pair(T(Loc.PowerPlanAndNetworkAdapters.Text), Tag(Loc.DisplayConsoleReadOnly.Text)),
            Pair(T(Loc.MouseHeadset.Text), Tag(Loc.HIDEnumerationOnly.Text)),
            Pair(T(Loc.PowerLimitsFanCurvesAndThermalControl.Text), Tag(Loc.DesktopInactive.Text)),
            Rule(), T(Loc.StartWithModeMockToTryControls.Text, 14, Slate)));
        var checks = V(18, Heading(Loc.CollectionDiagnostics.Text, "SENSOR"), Rule());
        foreach (var d in Devices)
        {
            var status = !d.Connected ? Loc.NotDetected.Text : Bad(d) ? Loc.SomeDataUnavailable.Text : Loc.DisplayConsoleReadOnly.Text;
            if (d.Find<AudioRouting>() is { } a) status = Loc.PlaybackDevices.Format(a.Endpoints.Count);
            if (d.Find<Telemetry>() is { } t && !Bad(d))
                status = d.Id == "network" ? Loc.Links.Format(t.Metrics.Length) : Loc.Readings.Format(t.Metrics.Length);
            if (d.Category is DeviceCategory.Pointer or DeviceCategory.Audio) status = d.Label;
            if (d.Category == DeviceCategory.Display) status = Loc.DDCCIValues.Format(d.Find<DisplayDdc>()?.Items.Count ?? 0);
            checks.Children.Add(Columns(12, (0, Dot(Bad(d) || !d.Connected ? Amber : Mint)),
                (1, T(d.Id == "network" ? Loc.PowerNetwork.Text : d.Model, 15, Ink, true)), (0, T(status, 13, Slate))));
        }
        if (!Devices.Any()) checks.Children.Add(T(Loc.NoAdapterAvailableRetryingAutomatically.Text));
        var limits = V(16, Heading(Loc.DataCoverage.Text), T(BoardStatus(), 14, Slate));
        foreach (var source in Devices.Select(d => d.Find<Telemetry>()?.Source).OfType<string>().Distinct())
            limits.Children.Add(T(source, FSmall, Slate));
        foreach (var line in state.Live!.Diagnostics) limits.Children.Add(T(line, 14, Slate));
        if (FindMetric(LiveDevice("board"), "cpu.tctl") == null && FindMetric(LiveDevice("board"), "tctl") == null)
            limits.Children.Add(T(Loc.CPUTctlUnavailableMissingReadingsStayBlank.Text, 14, Slate));
        limits.Children.Add(T(Loc.AnOnlineHIDInterfaceDoesNotMean.Text, 14, Slate));
        return Even(18, V(18, policy, guards), V(18, Box(checks, pad: 28), Box(limits, pad: 28)));
    }
}
