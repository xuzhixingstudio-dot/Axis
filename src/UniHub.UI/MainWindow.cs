using Microsoft.UI.Windowing;
namespace UniHub.UI;

public sealed partial class MainWindow : Window
{
    UiSettings settings = UiSettings.Load(UiSettings.FilePath);
    string assetRevision = "";
    readonly ISafeShutdownHubClient hub;
    readonly IBoardSetup? boardSetup;
    readonly IDeviceAssetActions? imageActions;
    readonly IProtocolPackImporter? packImporter;
    readonly bool daemon;
    bool Unified => state.Live?.Unified == true;
    bool ReadOnly => state.Live is { ReadOnly: true } || daemon;
    HubSnapshot initial;
    HubSnapshot state
    {
        get;
        set { field = value; fanDrafts.Observe(value); SnapshotChanged?.Invoke(value); }
    }
    public event Action<HubSnapshot>? SnapshotChanged;
    readonly Action<string, CapabilityId, byte?> fail;
    readonly Action<HubSnapshot> battery;
    readonly Grid root = new();
    readonly ScrollViewer scroll = new() { HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    readonly StackPanel head = V(10);
    // Live readings along the bottom edge. Only the wide layout has room for them.
    readonly Border foot = new();
    LayoutPlan plan = LayoutPlan.For(1440);
    readonly Border drag = new() { Background = B(Clear), Height = 62 };
    Grid? dragHost;
    readonly ToastHost toasts = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    readonly Dictionary<string, List<double>> history = [];
    string page, focus, sceneReport = "";
    bool floating, polling, closed;
    SwitchPressVisualizer? switchPreview;
    int ticks;
    ProgressBar? countdown;
    TextBlock? seconds;
    Device Focused => state.Devices[focus];
    IEnumerable<Device> Devices => state.Devices.Values.OrderBy(d => d.Category).ThenBy(d => d.Id);
    Device? With<C>() where C : Capability => Devices.FirstOrDefault(d => d.Find<C>() != null);
    static bool Bad(Device d) => d.Capabilities.Values.Any(s => s.Health == Health.Degraded)
        || d.Find<DisplayDdc>()?.Items.Values.Any(v => v.Health == Health.Degraded) == true;
    static string? LockReason(Device d, CapabilityId id, bool friendly = false)
    {
        if (!d.Capabilities.TryGetValue(id, out var s)) return Loc.UnavailableOnThisDevice.Text;
        if (!d.Connected) return Loc.FocusOffline.Text;
        if (d.Handle != HandleState.Acquired) return Loc.ReleasedOrUnderMaintenance.Text;
        if (s.Health == Health.Degraded) return Loc.VerifyReadback.Text;
        if (s.Tier > 1 && s.Value is not (FanCurve or GpuPowerLimit)) return Loc.ExtendedProtocolLocked.Text;
        if (s.Access != Access.Read) return null;
        if (d.Find<DeckControls>()?.Connection == "VendorActive" || s.Value is Lighting { CanTakeOver: true }) return Loc.VendorBusy.Text;
        return friendly ? Loc.DeviceReadOnly.Text : Loc.DisplayConsoleReadOnly.Text;
    }

    public MainWindow(ISafeShutdownHubClient client, AppRunMode? mode, Action<string, CapabilityId, byte?> mismatch,
        Action<HubSnapshot> show, IFirmwareCenter? firmwareCenter, IBoardSetup? boardSetup = null,
        IDeviceAssetActions? imageActions = null, IProtocolPackImporter? packImporter = null,
        IUpdateChecker? updateChecker = null)
    {
        Loc.Select(settings);
        this.mode = mode;
        daemon = mode == null;
        this.firmwareCenter = firmwareCenter;
        this.boardSetup = boardSetup;
        this.imageActions = imageActions;
        this.packImporter = packImporter;
        this.updateChecker = updateChecker;
        hub = client;
        state = initial = new(ImmutableDictionary<string, Device>.Empty, [], [], null, null, false, false, []);
        fail = mismatch;
        battery = show;
        focus = "";
        page = "desk";
        Title = Loc.ProductName.Text;
        ExtendsContentIntoTitleBar = true;
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        root.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        Grid.SetRow(scroll, 1);
        Grid.SetRow(toasts.View, 1);
        Grid.SetRow(foot, 2);
        root.Children.Add(head); root.Children.Add(scroll); root.Children.Add(foot); root.Children.Add(toasts.View);
        Grid.SetRowSpan(shield, 3);
        shield.Margin = new(0, 62, 0, 0);
        root.Children.Add(shield);
        Content = root;
        var scale = Math.Max(1, GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96d);
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        var bounds = LayoutPlan.Fit(area.X, area.Y, area.Width, area.Height, scale);
        plan = LayoutPlan.For(bounds.Width / scale, bounds.Height / scale);
        var presenter = (OverlappedPresenter)AppWindow.Presenter;
        presenter.PreferredMinimumWidth = Math.Min(bounds.Width, (int)(900 * scale));
        presenter.PreferredMinimumHeight = Math.Min(bounds.Height, (int)(490 * scale));
        AppWindow.MoveAndResize(new(bounds.X, bounds.Y, bounds.Width, bounds.Height));
        scroll.SizeChanged += (_, _) => FitPage();
        root.SizeChanged += (_, _) => Replan();
        queue.Drained += Settled;
        DragGuard.Released += AfterDrag;
        Build();
        SetTitleBar(drag);
        root.AddHandler(UIElement.PreviewKeyDownEvent, new Microsoft.UI.Xaml.Input.KeyEventHandler(
            (_, e) => switchPreview?.Respond(e, true)), true);
        root.AddHandler(UIElement.PreviewKeyUpEvent, new Microsoft.UI.Xaml.Input.KeyEventHandler(
            (_, e) => switchPreview?.Respond(e, false)), true);
        AppWindow.Closing += (_, args) =>
        {
            if (permitted) return;
            args.Cancel = true;
            RequestClose();
        };
        timer.Tick += Tick;
        Activated += (_, args) =>
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated) switchPreview?.Pause();
        };
        Closed += (_, _) => { closed = true; downloadCancellation?.Cancel(); queue.Close(); DragGuard.Released -= AfterDrag; switchPreview?.Pause(); timer.Stop(); };
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    internal static extern uint GetDpiForWindow(IntPtr hwnd);

    public void Present(HubSnapshot baseline, HubSnapshot snapshot, string? start, string? device)
    {
        if (closed || leaving || blocked != null) return;
        initial = baseline;
        state = snapshot;
        ready = true;
        focus = FirstScreenPolicy.Select(state, device);
        var route = (start ?? "desk").Split(':', 2);
        page = route[0];
        if (route.Length == 2 && int.TryParse(route[1], out var section)) sections[focus] = section;
        RecordHistory();
        Build();
        timer.Start();
        if (state.Devices.TryGetValue(focus, out var opened)) Sync(SyncRequest(opened));
    }

    async void Tick(object? sender, object args)
    {
        switchPreview?.CheckTimeout();
        var left = state.DisplayConfirmationDeadline - DateTimeOffset.UtcNow;
        if (left != null && countdown != null && seconds != null)
        {
            countdown.Value = Math.Max(0, left.Value.TotalSeconds);
            seconds.Text = Loc.Seconds.Format($"{Math.Ceiling(countdown.Value):0}");
        }
        if (queue.Busy || polling || (++ticks % (state.Competitive ? 50 : 22) != 0 && !(left <= TimeSpan.Zero))) return;
        var prior = state;
        polling = true;
        HubSnapshot latest;
        try { latest = await hub.PullAsync(); }
        catch (ObjectDisposedException) { return; }
        finally { polling = false; }
        // A write that started meanwhile knows better than this older reading.
        if (Suspended || queue.Busy || !ReferenceEquals(prior, state)) return;
        bool rollback = state.DisplayConfirmationDeadline != null && latest.DisplayConfirmationDeadline == null;
        state = latest;
        if (page is "desk" or "focus" && state.Devices.TryGetValue(focus, out var shown))
        {
            var revision = DeviceAssetResolver.Revision(shown);
            if (revision != assetRevision)
            {
                assetRevision = revision;
                DeviceAssetResolver.RefreshFiles();
            }
        }
        RecordHistory();
        if (rollback && state.Live?.DisplayRollbackFailed != true) Notify(Loc.DisplaySettingsReverted.Text);
        Refresh();
    }

    void Navigate(string tab, string? id = null)
    {
        if (page != tab || id != null && focus != id) toasts.Navigate();
        secondary = expanded = allSensors = false;
        ledDraft = null;
        ClearDrafts();
        if (page == "desk" && tab == "focus") TakeOff(id ?? focus);
        page = tab; focus = id ?? focus;
        Render();
        if (state.Devices.TryGetValue(focus, out var opened)) Sync(SyncRequest(opened));
    }
    public HubSnapshot Snapshot => state;
    public event Action? ThemeToggle;
    public event Action? LanguageChanged;
    // The same shell rebuild replaces theme brushes and translated captions.
    public void RefreshTheme() => Build();
    public void ShowPressSample() => switchPreview?.ShowSample();
    public void ToggleBattery()
    {
        if (Suspended) return;
        floating = !floating;
        battery(state);
        Refresh();
    }
    public void BatteryClosed() { floating = false; Refresh(); }

    // ---- Shell. The bar, navigation and device strip survive page changes. ----

    void Build()
    {
        switchPreview?.Pause();
        switchPreview = null;
        Motion.Competitive = state.Competitive;
        binder = new();
        // A denied hardware lease rebuilds the startup page before the first layout.
        // Parent can still be null even though the old grid owns the title bar.
        dragHost?.Children.Remove(drag);
        head.Children.Clear();
        head.Margin = new(plan.Gutter, 0, plan.Gutter, 0);
        // Constrain the viewport. A MaxWidth on its content makes ScrollViewer offset the stretched
        // page by its measured (intrinsic) width and can push the inspector past the right edge.
        scroll.MaxWidth = plan.Content + 2 * plan.Gutter;
        if (!ready) { foot.Child = null; StartupPage(); return; }
        head.Children.Add(TopBar());
        head.Children.Add(Area(() => (state.DisplayConfirmationDeadline, state.SizePreviewDevice, state.GlobalMaintenance,
            string.Join(" · ", state.MaintenanceVendors.Order()), state.Live?.DisplayRollbackFailed == true, batch, ShowSetup,
            state.Live?.ServiceState, state.Live?.Protocols?.Unmatched), Banners));
        head.Children.Add(FirstScreenHeader());
        // The title bar runs the full width of the window, everything below it keeps to the content column.
        foreach (var strip in head.Children.OfType<Border>()) strip.MaxWidth = plan.Content;
        foot.Child = plan.Wide ? Area(() => string.Join("|", Vitals().Select(v => v.Name + v.Unit)), VitalsBar) : null;
        binder.Region(() => (page, page == "focus" ? focus : "", state.Devices.ContainsKey(focus), assetRevision,
            page == "focus" && state.Devices.TryGetValue(focus, out var shown) ? ConsoleOf(shown) : Desk.None), OpenPage);
    }

    // Crossing the breakpoint is the only size change that rebuilds. Everything else stretches.
    void Replan()
    {
        if (closed || DragGuard.Active || LayoutPlan.For(root.ActualWidth, root.ActualHeight) == plan) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            var next = LayoutPlan.For(root.ActualWidth, root.ActualHeight);
            if (closed || next == plan) return;
            plan = next;
            Build();
        });
    }

    // Temperatures and power of processor and graphics card, whatever page is open.
    (string Name, string Unit, Func<string> Read)[] Vitals()
    {
        var found = new List<(string, string, Func<string>)>();
        void Add(DeviceCategory kind, string name, params string[] keys)
        {
            Metric? Now() => Devices.Where(d => d.Category == kind).Select(d => Pick(d, keys)).FirstOrDefault(m => m != null);
            if (Now() is { } first) found.Add((name, first.Unit, () => Now() is { } m ? Number(m) : "—"));
        }
        Add(DeviceCategory.System, Loc.CPU.Text, "cpu.tctl", "tctl");
        Add(DeviceCategory.System, Loc.CPUPower.Text, "cpu.power", "package");
        // Keep both readings on the same GPU, even when one adapter lacks a sensor.
        Device? Graphics() => Devices.FirstOrDefault(d => d.Category == DeviceCategory.Gpu &&
            (UiPolicy.Temperature(d) != null || UiPolicy.PowerReading(d) != null));
        void AddGraphics(string label, Func<Device?, Metric?> select)
        {
            if (select(Graphics()) is { } first)
                found.Add((label, first.Unit, () => select(Graphics()) is { } m && m.Unit == first.Unit ? Number(m) : "—"));
        }
        AddGraphics(Loc.GPU.Text, UiPolicy.Temperature);
        AddGraphics(Loc.GPUPower.Text, UiPolicy.PowerReading);
        Add(DeviceCategory.System, Loc.MainWindowVRM.Text, "vrm");
        Add(DeviceCategory.System, Loc.Pump.Text, "pump.1");
        return [.. found];
    }
    Element VitalsBar()
    {
        var shown = Vitals();
        if (shown.Length == 0) return new Border();
        var line = H(34);
        foreach (var (name, unit, read) in shown)
            line.Children.Add(H(10, T(name, FCaption, P.Muted), Baseline(4, Reading(read, 15, mono: true), T(unit, FCaption, Slate))));
        var bar = Pair(line, LiveStatus(Source));
        (bar.Height, bar.MaxWidth) = (44, plan.Content);
        return new Border { Child = bar, Background = B(CardFill), BorderBrush = Rim(Line), BorderThickness = new(0, 1, 0, 0), Padding = new(plan.Gutter, 0, plan.Gutter, 0) };
    }

    void OpenPage()
    {
        switchPreview?.Pause();
        switchPreview = null;
        var body = FirstScreenBody();
        if (plan.Narrow) StackPage(body);
        body.Margin = new(plan.Gutter, 12, plan.Gutter, body.Tag is Workbench ? 18 : 30);
        body.VerticalAlignment = VerticalAlignment.Top;
        scroll.Content = body;
        scroll.ChangeView(null, 0, null, true);
        FitPage();
        Motion.Enter(body, 12, MotionSpec.Ceremony);
        Land();
    }

    // Only change the page-level columns. Sliders, key grids and button rows keep their geometry.
    // Area replaces its child on a tab/device change, so reflow the replacement as well.
    void StackPage(Element body)
    {
        static void Rows(Grid pair)
        {
            if (pair.ColumnDefinitions.Count != 2 || pair.Children.Count != 2 || pair.Children[1] is not Element second) return;
            pair.RowSpacing = pair.ColumnSpacing;
            pair.ColumnDefinitions.Clear();
            pair.RowDefinitions.Add(new() { Height = GridLength.Auto });
            pair.RowDefinitions.Add(new() { Height = GridLength.Auto });
            Grid.SetColumn(second, 0);
            Grid.SetRow(second, 1);
        }

        void Follow(Border area, Action<Element> arrange) =>
            binder.Bind(() => area.Child, child => { if (child is Element view) arrange(view); });

        static void Pane(Element element)
        {
            if (element is ScrollViewer sheet)
            {
                sheet.VerticalScrollMode = ScrollMode.Disabled;
                if (sheet.Content is Grid pair && pair.Children.All(c => c is StackPanel)) Rows(pair);
                return;
            }
            if (element is Grid bench && bench.Children.Count == 2 &&
                bench.Children[0] is ScrollViewer left && bench.Children[1] is Border { Child: ScrollViewer right })
            {
                left.VerticalScrollMode = right.VerticalScrollMode = ScrollMode.Disabled;
                Rows(bench);
            }
            // Macro slots sit next to the editor inside a separate two-row page.
            else if (element is Grid { Children.Count: 2 } macros &&
                macros.Children[1] is Grid { Children.Count: 2 } columns &&
                columns.Children[0] is Border { Child: ScrollViewer slots })
            {
                slots.VerticalScrollMode = ScrollMode.Disabled;
                Rows(columns);
            }
        }

        static void Header(Element element)
        {
            if (element is not Grid header || header.Children.Count < 3 ||
                header.Children[2] is not Border tabs || double.IsNaN(tabs.Width)) return;
            header.Height = double.NaN;
            header.RowSpacing = 8;
            header.RowDefinitions.Add(new() { Height = GridLength.Auto });
            header.RowDefinitions.Add(new() { Height = GridLength.Auto });
            tabs.Width = double.NaN;
            tabs.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetRow(tabs, 1);
            Grid.SetColumn(tabs, 0);
            Grid.SetColumnSpan(tabs, header.ColumnDefinitions.Count);
        }

        if (daemon && body is Border service)
            Follow(service, child => { if (child is StackPanel stack && stack.Children.ElementAtOrDefault(1) is Grid pair) Rows(pair); });
        else if (page == "desk" && body is Grid desktop) Rows(desktop);
        else if (page == "focus" && body is Grid focusPage && focusPage.Children.Count == 3)
        {
            if (focusPage.Children[0] is Border header) Follow(header, Header);
            if (focusPage.Children[2] is Border panes)
                binder.Bind(() => panes.Child is Border wrapper ? wrapper.Child : panes.Child,
                    child => { if (child is Element view) Pane(view); });
        }
        else if (page == "av" && body is StackPanel studio && studio.Children.FirstOrDefault() is Grid pair) Rows(pair);
        else if (page == "lighting" && body is StackPanel lights && lights.Children.ElementAtOrDefault(1) is Border cards)
            Follow(cards, child => { if (child is Grid columns) Rows(columns); });
        else if (page is "safety" or "firmware" && body is Border safety)
            Follow(safety, child =>
            {
                if (child is not StackPanel panel) return;
                var ledger = panel.Children.LastOrDefault() as StackPanel ?? panel;
                if (ledger.Children.LastOrDefault() is Grid columns) Rows(columns);
            });
        else if (page == "scenes" && body is Border scenes)
            Follow(scenes, child =>
            {
                if (child is StackPanel list)
                    foreach (var row in list.Children.OfType<Grid>().Where(g => g.ColumnSpacing == 18)) Rows(row);
            });
    }

    const string Workbench = "workbench";
    // A workbench is exactly as tall as the window. Its two panes scroll on their own, so the inspector never leaves the screen.
    void FitPage()
    {
        if (!plan.Narrow && scroll.Content is Element { Tag: Workbench } body && scroll.ActualHeight > 0)
            body.Height = Math.Max(520, scroll.ActualHeight - body.Margin.Top - body.Margin.Bottom);
    }

    static Viewbox HorizonMark()
    {
        // Keep the SVG's 64-unit coordinate system. Only the outer Viewbox scales.
        const string geometry = "M9 44C18.27 35.57 35.36 31.76 58.47 33.47C58.49 32.98 58.5 32.49 58.5 32C58.5 16.1 47.9 5.5 32 5.5C16.1 5.5 5.5 16.1 5.5 32C5.5 47.9 16.1 58.5 32 58.5C45.49 58.5 55.16 50.87 57.79 38.86C37.98 36.11 21.18 37.91 9 44Z";
        var mark = (PathShape)Microsoft.UI.Xaml.Markup.XamlReader.Load(
            $"<Path xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Data='{geometry}'/>");
        mark.Fill = B(P.BrandMark);
        var canvas = new Canvas { Width = 64, Height = 64, Children = { mark } };
        return new Viewbox { Width = 32, Height = 32, Child = canvas };
    }

    Element TopBar()
    {
        (string Id, string Name)[] pages = daemon ? [("desk", Loc.Desktop.Text), ("av", Loc.AudioVideo.Text), ("focus", Loc.GPUSystem.Text), ("safety", Loc.Safety.Text)]
            : [("desk", Loc.Dashboard.Text), ("av", Loc.AudioVideo.Text), ("lighting", Loc.ConsolesLighting.Text), ("scenes", Loc.Scenes.Text)];
        int Here() => Array.FindIndex(pages, p => p.Id == page || !daemon && page == "focus" && p.Id == "desk");
        var nav = new Segments(pages.Select(p => (Element)SegmentLabel(p.Name)).ToArray(), Here(), i => Navigate(pages[i].Id), height: 40, mark: true);
        if (!plan.Narrow) nav.View.Width = pages.Length * 104;
        nav.View.VerticalAlignment = VerticalAlignment.Center;
        binder.Bind(Here, nav.Select);

        var actions = H(8);
        if (daemon) actions.Children.Add(Btn(H(8, Icon("\uE72E", 14, P.Tone), T(Loc.MainWindowReadOnly.Text, FSmall, P.Tone, true)), ExplainReadOnly, CardFill));
        else
        {
            var lamp = Dot(P.Inactive, 6);
            var arena = Btn(H(8, lamp, T(Loc.Competitive.Text, FSmall, Ink, true)), () => Send(new SetCompetitive(!state.Competitive)), CardFill);
            ToolTipService.SetToolTip(arena, Loc.ReduceMotionAndPollingIndependentCoolingSafeguards.Text);
            binder.Bind(() => state.Competitive, on => { lamp.Background = B(on ? Mint : P.Inactive); NameOf(arena, Loc.CompetitiveMode.Text + (on ? Loc.MainWindowOn.Text : Loc.MainWindowOff.Text)); });
            actions.Children.Add(arena);
        }
        actions.Children.Add(ToolMenu());
        var theme = Btn(Icon(P.Dark ? "\uE708" : "\uE706", 14, Ink), () => ThemeToggle?.Invoke(), CardFill, width: 34, pad: 0);
        ToolTipService.SetToolTip(theme, P.Dark ? Loc.SwitchToLightMode.Text : Loc.SwitchToDarkMode.Text);
        NameOf(theme, P.Dark ? Loc.SwitchToLightMode.Text : Loc.SwitchToDarkMode.Text);
        actions.Children.Add(theme);
        actions.Margin = new(0, 0, 140, 0);

        Element mode = Unified ? ReadOnly ? Tag(Loc.DisplayConsoleReadOnly.Text) : new Border() : daemon ? Tag(Loc.ServiceReadOnly.Text) : Tag(Loc.Sandbox.Text);
        var logo = H(11, HorizonMark(), T(Loc.ProductName.Text, 20, Ink, true), mode);
        if (plan.Narrow)
        {
            var compact = dragHost = Columns(10, (1, drag), (0, actions));
            logo.IsHitTestVisible = false;
            compact.Children.Add(logo);
            return V(2, compact, nav.View);
        }
        var bar = dragHost = Columns(14, (1, drag), (0, nav.View), (0, new Border { Width = 22 }), (0, actions));
        logo.HorizontalAlignment = HorizontalAlignment.Left; logo.IsHitTestVisible = false; bar.Children.Add(logo);
        return bar;
    }

    // Reasons to look at the safety page. Sensor gaps on the graphics card are routine and stay out of it.
    (int Faults, bool Attention) Alerts() => (Devices.Count(d => Bad(d) && (!Unified || d.Category != DeviceCategory.Gpu)) + (state.Live?.DisplayRollbackFailed == true ? 1 : 0),
        ServiceNeedsAttention || Unified && !state.Live!.Unavailable.IsEmpty);

    // Rarely used tools share one key. It lights up by itself as soon as something needs attention.
    Element ToolMenu()
    {
        var alert = T("", FCaption, Red, true);
        var lamp = Dot(Red, 6);
        var tools = Btn(H(8, Icon("\uE713", 14, Ink), T(Loc.Tools.Text, FSmall, Ink, true), lamp, alert), () => { }, CardFill);
        if (daemon)
        {
            lamp.Visibility = alert.Visibility = Visibility.Collapsed;
            NameOf(tools, Loc.Tools.Text);
        }
        else binder.Bind(() => (Alerts(), state.GlobalMaintenance || state.MaintenanceVendors.Count > 0 || firmwareCenter?.Session.UpdatingDeviceId != null), x =>
        {
            var ((faults, attention), maintenance) = x;
            lamp.Visibility = faults > 0 || attention || maintenance ? Visibility.Visible : Visibility.Collapsed;
            lamp.Background = B(faults > 0 ? Red : Amber);
            alert.Visibility = faults > 0 ? Visibility.Visible : Visibility.Collapsed;
            alert.Text = $"{faults}";
            NameOf(tools, Loc.Tools.Text + (faults > 0 ? Loc.Alerts.Format(faults) : attention ? Loc.ServiceNeedsAttention.Text : maintenance ? Loc.MainWindowFirmwareMaintenance.Text : ""));
        });
        var menu = V(4);
        menu.Width = 344;
        var viewport = new ScrollViewer { Content = menu };
        var flyout = Popup(viewport);
        flyout.Opening += (_, _) =>
        {
            viewport.MaxHeight = Math.Clamp(root.ActualHeight - 118, 180, 620);
            menu.Children.Clear();
            void Choose(Language language)
            {
                flyout.Hide();
                SetLanguage(language);
            }
            var languages = Segmented([
                (Loc.LanguageName.Zh, Loc.Current == Language.Zh, () => Choose(Language.Zh)),
                (Loc.LanguageName.En, Loc.Current == Language.En, () => Choose(Language.En))
            ]);
            var row = Columns(12, (0, T(Loc.InterfaceLanguage.Text, FBody, Ink, true)), (1, languages));
            row.Margin = new(12, 6, 12, 6);
            menu.Children.Add(row);
            if (daemon) return;
            ModeRows(menu, flyout);
            if (!ready) return;

            menu.Children.Add(Rule());
            var (faults, attention) = Alerts();
            void Item(string glyph, string name, string note, string color, Action open)
            {
                var item = Btn(Columns(14, (0, Icon(glyph, 16, Slate)), (1, V(1, T(name, FBody, Ink, true), T(note, FCaption, color)))),
                    () => { flyout.Hide(); open(); }, P.Popup, height: 52, pad: 12, tile: true);
                item.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                NameOf(item, name + "  ·  " + note);
                menu.Children.Add(item);
            }
            Item("\uE72E", Loc.SafetyDiagnostics.Text, faults > 0 ? Loc.DevicesNeedVerification.Format(faults) : attention ? Loc.ServiceOrSomeReadingsUnavailable.Text : Loc.DriversConflictsAndVerification.Text, faults > 0 ? Red : attention ? Amber : Slate, () => Navigate("safety"));
            BuildBoardSetupEntry(menu, flyout);
            if (updateChecker != null) BuildUpdateMenu(menu, flyout);
            var updating = firmwareCenter?.Session.UpdatingDeviceId != null;
            Item("\uE90F", firmwareCenter == null ? Loc.FirmwareMaintenance.Text : Loc.UpdateMenu.Text,
                updating ? Loc.UpdateInProgress.Text : state.GlobalMaintenance ? Loc.AllDevicesUnderMaintenance.Text : state.MaintenanceVendors.Count > 0 ? string.Join(" · ", state.MaintenanceVendors) + Loc.UnderMaintenance.Text : Loc.ReleaseDevicesForTheVendorApp.Text,
                updating || state.GlobalMaintenance || state.MaintenanceVendors.Count > 0 ? Amber : Slate, OpenFirmwareCenter);
            Item("\uE83F", Loc.BatteryOverlay.Text, floating ? Loc.VisibleClickToClose.Text : Loc.AlwaysOnTopHiddenInFullScreen.Text, Slate, ToggleBattery);
        };
        tools.Flyout = flyout;
        return tools;
    }

    static Flyout Popup(Element content)
    {
        var style = new Style(typeof(FlyoutPresenter));
        style.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, 500d));
        style.Setters.Add(new Setter(FrameworkElement.MaxHeightProperty, 680d));
        style.Setters.Add(new Setter(Microsoft.UI.Xaml.Controls.Control.PaddingProperty, new Thickness(10)));
        style.Setters.Add(new Setter(Microsoft.UI.Xaml.Controls.Control.BackgroundProperty, B(P.Popup)));
        style.Setters.Add(new Setter(Microsoft.UI.Xaml.Controls.Control.BorderBrushProperty, Rim(P.PopupEdge)));
        style.Setters.Add(new Setter(Microsoft.UI.Xaml.Controls.Control.CornerRadiusProperty, new CornerRadius(18)));
        style.Setters.Add(new Setter(FrameworkElement.RequestedThemeProperty, WindowTheme.Requested));
        return new Flyout { Content = content, FlyoutPresenterStyle = style };
    }

    // Only states that need an answer or limit what can be done take space here. Results are toasts.
    bool ShowSetup => page == "desk" && UiPolicy.NeedsSetup(state, settings.SetupDismissed);
    void SaveSettings()
    {
        if (!settings.Save(UiSettings.FilePath)) Notify(Loc.CouldNotSavePreferencesPreviousSettingsWill.Text, fault: true);
    }
    void SetLanguage(Language language)
    {
        settings = settings with { Language = language };
        Loc.Select(settings);
        Title = Loc.ProductName.Text;
        LanguageChanged?.Invoke();
        sceneReport = lightReport = "";
        toasts.RefreshLanguage();
        Build();
        SnapshotChanged?.Invoke(state);
        SaveSettings();
    }

    Element Banners()
    {
        var list = V(8);
        if (ShowSetup && state.DisplayConfirmationDeadline == null)
        {
            var setup = Columns(12, (0, Dot(Amber)),
                (1, plan.Narrow ? V(3, T(Loc.FirstRunSetupDriverFreeMode.Text, FBody, Ink, true),
                    Wrap(Loc.PeripheralsAudioAndDisplaysWorkWithoutA.Text, FSmall, Slate))
                    : Columns(12, (0, T(Loc.FirstRunSetupDriverFreeMode.Text, FBody, Ink, true)),
                        (1, Wrap(Loc.PeripheralsAudioAndDisplaysWorkWithoutA.Text, FSmall, Slate)))),
                (0, Btn(Loc.SafetyDiagnostics.Text, () => Navigate("safety"), Inset)),
                (0, Btn(Loc.Collapse.Text, () => { settings = settings with { SetupDismissed = true }; SaveSettings(); Refresh(); }, Clear, Slate)));
            list.Children.Add(Box(setup, CardFill, 16, 10));
        }
        if (state.DisplayConfirmationDeadline == null)
        {
            BuildBoardSetupBanner(list);
            BuildUnmatchedStrip(list);
            BuildExperimentalRecoveryStrip(list);
            if (updateChecker != null) BuildUpdateStrip(list);
        }
        countdown = null;
        seconds = null;
        void Strip(string text, string bg, string fg, Element action) => list.Children.Add(Box(Columns(9, (0, Dot(fg)), (1, T(text, FSmall, fg, true)), (0, action)), bg, 14, 7, Clear));
        if (state.DisplayConfirmationDeadline is { } deadline)
        {
            bool size = state.SizePreviewDevice != null;
            countdown = new() { Maximum = 15, Value = Math.Max(0, (deadline - DateTimeOffset.UtcNow).TotalSeconds), Foreground = B(Amber) };
            seconds = M(Loc.Seconds.Format($"{Math.Ceiling(countdown.Value):0}"), Amber, 14);
            list.Children.Add(Box(Columns(16, (0, T(size ? Loc.ConfirmNewScreenSize.Text : Loc.ConfirmDisplayLayout.Text, 14, Amber, true)), (1, countdown), (0, seconds),
                (0, Btn(Loc.KeepChanges.Text, () => Send(size ? new ConfirmDisplaySizeMode() : new ResolveDisplay(true)), P.Accent, P.OnAccent)),
                (0, Btn(Loc.RevertNow.Text, () => Send(size ? new RevertDisplaySizeMode() : new ResolveDisplay(false)), CardFill))), P.WarningPanel, 16, 8, Clear));
        }
        if (state.GlobalMaintenance || state.MaintenanceVendors.Count > 0)
            Strip(Loc.MainWindowFirmwareMaintenanceLabel.Text + (state.GlobalMaintenance ? Loc.AllDevices.Text : string.Join(" · ", state.MaintenanceVendors)), P.WarningPanel, Amber, Btn(Loc.Manage.Text, Maintenance, CardFill, height: 28));
        if (state.Live?.DisplayRollbackFailed == true)
            Strip(Loc.DisplayRollbackFailed.Text, P.FaultPanel, Red, Btn(Loc.RetryRollback.Text, () => Send(new ResolveDisplay(false)), CardFill, height: 28));
        if (batch is { } run)
            list.Children.Add(Box(Columns(16, (0, T(keyBatch == null ? Loc.WritingChanges.Text : Loc.WritingKeys.Text, FSmall, Ink, true)),
                (1, new ProgressBar { IsIndeterminate = keyBatch != null, Maximum = run.Total, Value = run.Done, Foreground = B(Mint) }),
                (0, Num(keyBatch == null ? $"{run.Done} / {run.Total}" : Loc.Keys.Format(run.Total), FSmall)),
                (0, Btn(Loc.Stop.Text, () => { if (keyBatch != null) keyBatch.Cancel(); else stopBatch = true; }, height: 28))), CardFill, 14, 7));
        list.Margin = new(0, 0, 0, list.Children.Count > 0 ? 2 : -10);
        return list;
    }

    bool asking;
    async Task<bool> Confirm(string title, object content, string yes)
    {
        // Windows shows one dialog per window. A second question is answered with no instead of failing.
        if (asking || closed) return false;
        asking = true;
        try
        {
            var dialog = new ContentDialog
            {
                Title = title,
                Content = content is string text ? Wrap(text, FBody, Ink) : content,
                PrimaryButtonText = yes,
                CloseButtonText = Loc.Cancel.Text,
                XamlRoot = root.XamlRoot,
                CornerRadius = new(24)
            };
            WindowTheme.StyleDialog(dialog);
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }
        finally { asking = false; }
    }
    async void Release(Device device)
    {
        var now = state.Devices.GetValueOrDefault(device.Id) ?? device;
        bool pause = now.Handle == HandleState.Acquired;
        if (await Confirm(pause ? Loc.Release.Text : Loc.Resume.Text, now.Model + "\n" + (pause ? Loc.ReleasingTheHandleStopsWritesSavedOnboard.Text : Loc.ReacquireThisDevice.Text), pause ? Loc.HardwareSessionRelease.Text : Loc.Resume.Text))
            Send(new SetReleased(now.Id, pause));
    }
    async void Maintenance()
    {
        switchPreview?.Pause();
        var scopes = Devices.GroupBy(d => d.VendorKey).OrderBy(g => g.Key).ToArray();
        var list = V(4);
        var group = new RadioButtons();
        group.Items.Add(Loc.AllDevices.Text + (state.GlobalMaintenance ? Loc.MainWindowMaintenance.Text : ""));
        foreach (var s in scopes) group.Items.Add(Loc.MainWindowDevices.Format(s.Key.ToUpperInvariant(), s.Count()) + (state.MaintenanceVendors.Contains(s.Key) ? Loc.MainWindowMaintenance.Text : ""));
        var affected = Wrap("", FSmall, Slate);
        group.SelectionChanged += (_, _) =>
        {
            var selected = group.SelectedIndex;
            var devices = selected > 0 ? scopes[selected - 1].AsEnumerable() : Devices;
            affected.Text = Loc.Affects.Format(string.Join(" · ", devices.Select(d => Loc.Reported(d.Model))));
        };
        group.SelectedIndex = 0;
        list.Children.Add(group);
        list.Children.Add(affected);
        if (await Confirm(Loc.FirmwareMaintenance.Text, list, Loc.ToggleSelection.Text))
        {
            var key = group.SelectedIndex <= 0 ? null : scopes[group.SelectedIndex - 1].Key;
            Send(new SetMaintenance(key == null ? !state.GlobalMaintenance : !state.MaintenanceVendors.Contains(key), key));
        }
    }
}
