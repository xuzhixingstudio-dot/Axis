namespace UniHub.UI;

public sealed partial class MainWindow
{
    bool secondary, allSensors;

    static string DeviceName(Device d) => d.Category switch
    {
        DeviceCategory.Pointer => Loc.Mouse.Text,
        DeviceCategory.Keyboard => d.Find<RapidTrigger>() != null || d.Details.Length > 0 ? Loc.MagneticKeyboard.Text : Loc.MechanicalKeyboard.Text,
        DeviceCategory.Deck => d.Find<Lighting>() == null ? Loc.DesktopAccessory.Text : Loc.DynamicLighting.Text,
        DeviceCategory.Controller => Loc.Controller.Text,
        DeviceCategory.Audio => Loc.Headset.Text,
        DeviceCategory.Display => d.Find<DisplayNetworkControl>() == null ? Loc.Monitor.Text : Loc.TV.Text,
        DeviceCategory.Gpu => Loc.GPU.Text,
        DeviceCategory.System when d.Find<Telemetry>() == null && d.Find<Lighting>()?.Memory != null => Loc.RAMLighting.Text,
        DeviceCategory.System => Loc.Motherboard.Text,
        _ => d.Label
    };

    string Status(Device d) => !d.Connected ? Gray : Bad(d) ? Red : d.Handle != HandleState.Acquired || reads.Busy(d.Id) ? Amber :
        reads.Failed(d.Id) || UiPolicy.Pending(d) != null || d.Find<DisplayNetworkControl>() is { } tv && UiPolicy.Power(tv) != "Active" ? P.Muted : Mint;

    string DeviceStatus(Device d) => !d.Connected ? Loc.FocusOffline.Text : d.Handle == HandleState.Maintenance ? Loc.FocusMaintenance.Text :
        d.Handle == HandleState.Released ? Loc.Released.Text : Bad(d) ? Loc.VerifySomeReadings.Text : reads.Busy(d.Id) ? Loc.Reading.Text :
        UiPolicy.Pending(d) ?? (reads.Failed(d.Id) ? Loc.ReadFailed.Text : d.Find<DisplayNetworkControl>() is { } tv ? ConsoleLabels.TvState(tv.Status) :
            ReadOnly ? Loc.ReadOnlyMode.Text : Loc.Synced.Text);

    string Vital(Device d)
    {
        if (d.Find<Battery>() is { } battery) return battery.Percent + "%";
        if (d.Find<PollingRate>() is { } rate) return rate.Hz + " Hz";
        if (UiPolicy.SummaryTemperature(d, state.Live, TimeProvider.System.GetTimestamp()) is { } metric) return Number(metric) + "°";
        if (Unified && d.Category == DeviceCategory.Keyboard) return d.Connected ? "USB" : Loc.Offline.Text;
        var screen = OutputOf(d);
        return screen == null ? "" : screen.Width == 0 ? Loc.Inactive.Text : screen.Hz > 0 ? screen.Hz + " Hz" : "";
    }

    Element HandleAction(Device d, bool island)
    {
        if (!Unified && !d.Capabilities.Values.Any(s => s.Access == Access.ReadWrite && s.Tier == 1))
            return Tag(Loc.MonitorOnly.Text, fg: island ? P.IslandSecondary : Slate);
        return Btn(d.Handle switch
        {
            HandleState.Acquired => Loc.Release.Text,
            HandleState.Released => Loc.Resume.Text,
            _ => Loc.FocusMaintenance.Text
        }, () => Release(d), island ? P.IslandInset : CardFill, island ? P.OnIslandInset : Ink, enabled: d.Handle != HandleState.Maintenance, island: island);
    }

    static bool Secondary(Device d, Capability c) => c switch
    {
        FirmwareHealth or PlatformNetwork or PowerManagement => true,
        OnboardRemap or OnboardProfile or SwitchDebounce => d.Find<RapidTrigger>() != null,
        DeclarativeControls => d.Find<RapidTrigger>() == null,
        Battery => d.Category != DeviceCategory.Keyboard,
        _ => false
    };

    // ---- Focus page: one slim line, then a workbench and an inspector ----

    Element FocusView(Device d)
    {
        var id = d.Id;
        // Which console applies can change while the page is open, for example when a sleeping mouse wakes up.
        var view = new Grid { RowSpacing = 12 };
        view.RowDefinitions.Add(new() { Height = GridLength.Auto });
        view.RowDefinitions.Add(new() { Height = GridLength.Auto });
        view.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        var names = SectionNames(d);
        var header = Area(() => (Shape(id), Look(id), string.Join("|", SectionNames(state.Devices.GetValueOrDefault(id) ?? d))), () => FocusHeader(state.Devices.GetValueOrDefault(id) ?? d));
        var faults = Area(() => (ConflictProcesses(id), Now(d)?.Connected, string.Join("|", Faults(id).Select(f => $"{f.Name}{f.Code}"))),
            () => ConflictProcesses(id) is { Length: > 0 } processes
                ? V(8, ConflictNote(processes), FaultStrips(id)) : FaultStrips(id));
        // The section is the only thing that swaps the panes below.
        var pane = Area(() => (PaneKey(id), names.Length == 0 ? "" : Shape(id),
            Now(d)?.OnboardMacroBank?.LastSyncedUtc, Now(d)?.OnboardMacroBank?.ReadOnlyReason), () =>
        {
            switchPreview?.Pause();
            switchPreview = null;
            var body = Panes(state.Devices.GetValueOrDefault(id) ?? d, Section(id));
            Motion.Enter(body, 8);
            return body;
        });
        Grid.SetRow(faults, 1);
        Grid.SetRow(pane, 2);
        view.Children.Add(header); view.Children.Add(faults); view.Children.Add(pane);
        if (names.Length > 0) view.Tag = Workbench;
        return view;
    }
    // The display keeps its picture while the tabs only change the settings beside it.
    int PaneKey(string id) => state.Devices.GetValueOrDefault(id) is { } d && ConsoleOf(d) == Desk.Monitor && (Extras(d).Length == 0 || Section(id) != SectionNames(d).Length - 1) ? 0 : Section(id);
    string Look(string id) => state.Devices.GetValueOrDefault(id) is { } d ? $"{d.Colorway}|{d.ColorwaySource}|{d.AvailableColorways.Length}|{d.Label}" : "";

    Element FocusHeader(Device d)
    {
        var id = d.Id;
        var names = SectionNames(d);
        var parts = new List<(double, Element)> { (0, Btn(H(8, Icon("\uE72B", 11, Ink), T(Loc.Dashboard.Text, FSmall, Ink, true)), () => Navigate("desk"), CardFill)) };
        var status = LiveStatus(() => state.Devices.GetValueOrDefault(id) is not { } now ? (Loc.Removed.Text, Gray) : (DeviceStatus(now), Status(now)));
        // Consoles that lead with an instrument instead of a photograph show it here, and it is where the picture from the workbench lands.
        var model = T(d.Model, 17, Ink, true);
        ToolTipService.SetToolTip(model, d.Model);
        model.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
        var modelWidth = model.DesiredSize.Width;
        var identity = H(14, model, status);
        Element? art = null;
        if (ConsoleOf(d) is Desk.Keyboard or Desk.Graphics or Desk.Board)
            art = Art(d, 64, 40, () => new Viewbox { Width = 64, Height = 40, Child = ConsoleOf(d) switch
            {
                Desk.Graphics => GpuArt(), Desk.Board => BoardArt(), _ => KeyboardArt(KeyColor(d), d.Find<StaticBrightness>()?.Percent ?? 60)
            } }, false);
        var name = Columns(0, (0, art ?? new Border()), (1, identity));
        // Longer translated tabs can leave less room than the model and status need on one line.
        void FitIdentity()
        {
            bool showArt = art != null && name.ActualWidth >= modelWidth + 64 + 14;
            if (art != null) art.Visibility = showArt ? Visibility.Visible : Visibility.Collapsed;
            name.ColumnSpacing = showArt ? 14 : 0;
            bool stack = name.ActualWidth < modelWidth + 14 + status.ActualWidth + (showArt ? 78 : 0);
            identity.Orientation = stack ? Orientation.Vertical : Orientation.Horizontal;
            identity.Spacing = stack ? 0 : 14;
        }
        status.HorizontalAlignment = HorizontalAlignment.Left;
        name.SizeChanged += (_, _) => FitIdentity();
        status.SizeChanged += (_, _) => FitIdentity();
        parts.Add((1, name));
        if (names.Length > 1)
        {
            var tabs = SubNav(Section(id), i =>
            {
                toasts.Navigate();
                sections[id] = i;
                ClearSection();
                Render();
                if (Now(d) is { } now) Sync(MonitorRequest(now), id);
            }, names);
            binder.Bind(() => Section(id), tabs.Select);
            parts.Add((0, tabs.View));
        }
        if (ConsoleOf(d) is Desk.Keyboard or Desk.Pointer || ConsoleOf(d) == Desk.Monitor && state.Live != null)
        {
            Patch? Request(Device now) => now.Find<DisplayDdc>() != null ? MonitorRequest(now, full: true) :
                Blocked(now, now.Find<KeyboardMatrix>() != null ? CapabilityId.KeyboardMatrix : CapabilityId.PointerPro) != null
                    ? null : now.Find<KeyboardMatrix>() != null ? new RefreshKeyboardMatrix() : new RefreshPointerPro();
            var sync = Btn(Icon("\uE72C", 13, Ink), () => { if (Now(d) is { } now) Sync(Request(now), id); }, CardFill, width: 34, pad: 0);
            ToolTipService.SetToolTip(sync, Loc.SyncAgain.Text);
            NameOf(sync, Loc.SyncAgain.Text);
            binder.Bind(() => !reads.Busy(d.Id) && Now(d) is { } now && Request(now) != null, on => sync.IsEnabled = on);
            parts.Add((0, sync));
        }
        if (ColorwayPicker(d) is { } finishes) parts.Add((0, finishes));
        parts.Add((0, HandleAction(d, false)));
        var row = Columns(14, parts.ToArray());
        row.Height = 40;
        return row;
    }

    IEnumerable<(string Name, CapabilityId Id, byte? Code)> Faults(string id)
    {
        if (state.Live == null || state.Devices.GetValueOrDefault(id) is not { } d) yield break;
        foreach (var s in d.Capabilities.Values.Where(s => s.Health == Health.Degraded && s.Value is not Telemetry))
            yield return (CapName(s.Value.Id), s.Value.Id, null);
        if (d.Find<AudioRouting>() is { } audio && d.Capabilities[audio.Id].Health == Health.Healthy)
            foreach (var endpoint in audio.Endpoints.Values.Where(e => e.ReadbackFailed))
                yield return (endpoint.Label, audio.Id, null);
        if (d.Find<Lighting>() is { } light && d.Capabilities[light.Id].Health == Health.Healthy)
        {
            if (light.BoardHealth == Health.Degraded) yield return (Loc.BoardEffects.Text, light.Id, null);
            if (light.MemoryHealth == Health.Degraded) yield return (Loc.RAMEffects.Text, light.Id, null);
        }
        if (d.Find<DisplayDdc>() is { } matrix)
            foreach (var v in matrix.Items.Values.Where(v => v.Health == Health.Degraded)) yield return (DisplayMenu.Label(v), matrix.Id, v.Code);
    }
    Element FaultStrips(string id)
    {
        var faults = Faults(id).ToArray();
        if (state.Devices.GetValueOrDefault(id) is { Connected: false, Category: DeviceCategory.Keyboard }) return Note(Loc.ConnectKeyboard.Text);
        if (faults.Length == 0 || state.Devices.GetValueOrDefault(id) is not { } d) return new Border { Margin = new(0, 0, 0, -12) };
        var row = H(8, faults.Take(4).Select(f => (Element)Retry(d, f.Id, f.Code, faults.Length > 1 ? Loc.FocusReadAgain.Text + f.Name : null)).ToArray());
        if (faults.Length > 4) row.Children.Add(Btn(Loc.AllFaults.Format(faults.Length), () => Navigate("safety"), height: 28, pad: 10));
        return Box(Pair(Wrap(Loc.ReadbackUnconfirmedControlsPausedReadingAgainDoes.Format(string.Join("、", faults.Take(4).Select(f => f.Name))), FSmall, Amber), row), P.WarningPanel, 14, 7, Clear);
    }

    // Instrument on the left, its settings on the right. Both scroll on their own, so the settings never leave the screen.
    Grid Bench(Element stage, Element inspector)
    {
        stage.VerticalAlignment = VerticalAlignment.Top;
        inspector.VerticalAlignment = VerticalAlignment.Top;
        var grid = new Grid { ColumnSpacing = LayoutPlan.Gap };
        grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new() { Width = new(plan.Inspector) });
        var left = new ScrollViewer { Content = stage, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var right = new Border
        {
            Background = B(CardFill), BorderBrush = Rim(Line), BorderThickness = new(1), CornerRadius = new(20),
            Child = new ScrollViewer { Content = inspector, Padding = new(18, 16, 18, 16), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }
        };
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }
    // One full-width pane that scrolls inside the workbench.
    static Element Sheet(Element content)
    {
        content.VerticalAlignment = VerticalAlignment.Top;
        return new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }
    // Inspector group: a title line and its rows.
    static StackPanel Group(string name, Element? aside, params Element[] rows)
    {
        var group = V(10, Pair(T(name, 15, Ink, true), aside ?? new Border()));
        foreach (var row in rows) group.Children.Add(row);
        return Top(group);
    }
    static StackPanel Inspector(params Element[] groups)
    {
        var list = V(14);
        for (int i = 0; i < groups.Length; i++)
        {
            if (i > 0) list.Children.Add(Rule());
            list.Children.Add(groups[i]);
        }
        return Top(list);
    }

    // Devices without a console of their own.
    Element GenericFocus(Device d)
    {
        var slots = d.Capabilities.Values.OrderBy(s => Priority(s.Value)).ThenBy(s => s.Value.Id).ToArray();
        if (slots.Length <= 3 || !slots.Any(s => Secondary(d, s.Value))) return CapabilityRenderer(d, slots);
        var tabs = SubNav(secondary ? 1 : 0, i => { secondary = i == 1; Render(); }, Loc.Tuning.Text, Loc.ExtrasFirmware.Text);
        return V(16, tabs.View, CapabilityRenderer(d, slots.Where(s => Secondary(d, s.Value) == secondary).ToArray()));
    }
}
