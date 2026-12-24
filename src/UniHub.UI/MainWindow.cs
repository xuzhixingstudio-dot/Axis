using Microsoft.UI.Windowing;
namespace UniHub.UI;

public sealed partial class MainWindow : Window
{
    UiSettings settings = UiSettings.Load(UiSettings.FilePath);
    string assetRevision = "";
    readonly IHubIpcClient hub;
    readonly bool daemon;
    bool Unified => state.Live?.Unified == true;
    bool ReadOnly => state.Live is { ReadOnly: true } || daemon;
    readonly HubSnapshot initial;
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

    public MainWindow(IHubIpcClient client, HubSnapshot baseline, HubSnapshot snapshot, string? start, string? device,
        Action<string, CapabilityId, byte?> mismatch, Action<HubSnapshot> show, bool daemon = false,
        IFirmwareCenter? firmwareCenter = null)
    {
        Loc.Select(settings);
        this.daemon = daemon;
        this.firmwareCenter = firmwareCenter;
        hub = client; initial = baseline; state = snapshot; fail = mismatch; battery = show;
        focus = device != null && state.Devices.TryGetValue(device, out var target) && target.Category != DeviceCategory.Session
            ? device : Devices.FirstOrDefault(d => d.Category != DeviceCategory.Session)?.Id ?? "";
        // "focus:2" opens the third section directly, so acceptance captures can reach every section.
        var route = (start ?? "desk").Split(':', 2);
        page = route[0];
        if (route.Length == 2 && int.TryParse(route[1], out var section)) sections[focus] = section;
        Title = Loc.ProductName.Text;
        ExtendsContentIntoTitleBar = true;
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        root.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        Grid.SetRow(scroll, 1);
        Grid.SetRow(toasts.View, 1);
        Grid.SetRow(foot, 2);
        root.Children.Add(head); root.Children.Add(scroll); root.Children.Add(foot); root.Children.Add(toasts.View);
        Content = root;
        var scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96d;
        AppWindow.ResizeClient(new((int)(1440 * scale), (int)(900 * scale)));
        root.Loaded += (_, _) =>
        {
            var heightDelta = (int)Math.Round((root.ActualHeight - 900) * scale);
            if (heightDelta != 0) AppWindow.Resize(new(AppWindow.Size.Width, AppWindow.Size.Height - heightDelta));
            if (state.Devices.TryGetValue(focus, out var opened)) Sync(SyncRequest(opened));
        };
        var presenter = (OverlappedPresenter)AppWindow.Presenter;
        presenter.PreferredMinimumWidth = (int)(1230 * scale);
        scroll.SizeChanged += (_, _) => FitPage();
        root.SizeChanged += (_, _) => Replan();
        queue.Drained += Settled;
        DragGuard.Released += AfterDrag;
        RecordHistory();
        Build();
        SetTitleBar(drag);
        root.AddHandler(UIElement.PreviewKeyDownEvent, new Microsoft.UI.Xaml.Input.KeyEventHandler(
            (_, e) => switchPreview?.Respond(e, true)), true);
        root.AddHandler(UIElement.PreviewKeyUpEvent, new Microsoft.UI.Xaml.Input.KeyEventHandler(
            (_, e) => switchPreview?.Respond(e, false)), true);
        AppWindow.Closing += (_, args) =>
        {
            if (!Unified) return;
            if (queue.Busy)
            {
                args.Cancel = true;
                Notify(reads.AnyBusy ? Loc.WaitSync.Text : queue.Running("firmware") ? Loc.WaitFirmware.Text :
                    queue.Running("restore-all") || queue.Running("take-back") ? Loc.WaitRestore.Text : Loc.WaitWrite.Text, key: "closing");
                return;
            }
            if (state.DisplayConfirmationDeadline == null && state.Live?.DisplayRollbackFailed != true) return;
            args.Cancel = true;
            Notify(Loc.WaitDisplay.Text, key: "closing");
            Send(new ResolveDisplay(false), closeOnSuccess: true);
        };
        timer.Tick += Tick;
        timer.Start();
        Activated += (_, args) =>
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated) switchPreview?.Pause();
        };
        Closed += (_, _) => { closed = true; downloadCancellation?.Cancel(); queue.Close(); DragGuard.Released -= AfterDrag; switchPreview?.Pause(); timer.Stop(); };
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    internal static extern uint GetDpiForWindow(IntPtr hwnd);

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
        if (closed || queue.Busy || !ReferenceEquals(prior, state)) return;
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
        if (drag.Parent is Panel old) old.Children.Remove(drag);
        head.Children.Clear();
        head.Margin = new(plan.Gutter, 0, plan.Gutter, 0);
        // Constrain the viewport. A MaxWidth on its content makes ScrollViewer offset the stretched
        // page by its measured (intrinsic) width and can push the inspector past the right edge.
        scroll.MaxWidth = plan.Content + 2 * plan.Gutter;
        head.Children.Add(TopBar());
        head.Children.Add(Area(() => (state.DisplayConfirmationDeadline, state.SizePreviewDevice, state.GlobalMaintenance,
            string.Join(" · ", state.MaintenanceVendors.Order()), state.Live?.DisplayRollbackFailed == true, batch, ShowSetup), Banners));
        head.Children.Add(Area(() => page is "desk" or "focus" && !daemon ? string.Join("|", PrimaryDevices().Select(d => d.Id)) : "", DeviceRail));
        // The title bar runs the full width of the window, everything below it keeps to the content column.
        foreach (var strip in head.Children.OfType<Border>()) strip.MaxWidth = plan.Content;
        foot.Child = plan.Wide ? Area(() => string.Join("|", Vitals().Select(v => v.Name)), VitalsBar) : null;
        binder.Region(() => (page, page == "focus" ? focus : "", state.Devices.ContainsKey(focus), assetRevision,
            page == "focus" && state.Devices.TryGetValue(focus, out var shown) ? ConsoleOf(shown) : Desk.None), OpenPage);
    }

    // Crossing the breakpoint is the only size change that rebuilds. Everything else stretches.
    void Replan()
    {
        if (closed || DragGuard.Active || LayoutPlan.For(root.ActualWidth) == plan) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            var next = LayoutPlan.For(root.ActualWidth);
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
        Add(DeviceCategory.Gpu, Loc.GPU.Text, "core");
        Add(DeviceCategory.Gpu, Loc.GPUPower.Text, "board");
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
        if (!state.Devices.ContainsKey(focus))
        {
            if (page is "desk" or "focus") toasts.Navigate();
            focus = Devices.FirstOrDefault(d => d.Category != DeviceCategory.Session)?.Id ?? "";
        }
        var body = daemon ? Area(() => (epoch, state), LiveView, (a, b) => a.epoch == b.epoch && !LiveLayoutChanged(a.state))
            : focus == "" && page is "focus" or "desk" ? Box(T(Loc.WaitingForHardware.Text))
            : page switch { "focus" => FocusView(Focused), "av" => Studio(), "lighting" => LightingStudio(), "scenes" => Scenes(), "safety" or "firmware" => Safety(), _ => Desktop() };
        body.Margin = new(plan.Gutter, 12, plan.Gutter, body.Tag is Workbench ? 18 : 30);
        body.VerticalAlignment = VerticalAlignment.Top;
        scroll.Content = body;
        scroll.ChangeView(null, 0, null, true);
        FitPage();
        Motion.Enter(body, 12, MotionSpec.Ceremony);
        Land();
    }

    const string Workbench = "workbench";
    // A workbench is exactly as tall as the window. Its two panes scroll on their own, so the inspector never leaves the screen.
    void FitPage()
    {
        if (scroll.Content is Element { Tag: Workbench } body && scroll.ActualHeight > 0)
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
        nav.View.Width = pages.Length * 104;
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
        actions.Margin = new(0, 0, 123, 0);

        Element mode = Unified ? ReadOnly ? Tag(Loc.DisplayConsoleReadOnly.Text) : new Border() : daemon ? Tag(Loc.ServiceReadOnly.Text) : Tag(Loc.Sandbox.Text);
        var logo = H(11, HorizonMark(), T(Loc.ProductName.Text, 20, Ink, true), mode);
        var bar = Columns(14, (1, drag), (0, nav.View), (0, new Border { Width = 22 }), (0, actions));
        logo.HorizontalAlignment = HorizontalAlignment.Left; logo.IsHitTestVisible = false; bar.Children.Add(logo);
        return bar;
    }

    // Reasons to look at the safety page. Sensor gaps on the graphics card are routine and stay out of it.
    (int Faults, bool Attention) Alerts() => (Devices.Count(d => Bad(d) && (!Unified || d.Category != DeviceCategory.Gpu)) + (state.Live?.DisplayRollbackFailed == true ? 1 : 0),
        Unified && (state.Live!.DaemonConnected == false || !state.Live.Unavailable.IsEmpty));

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
        menu.Width = 300;
        var flyout = Popup(menu);
        flyout.Opening += (_, _) =>
        {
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
        if (ShowSetup)
        {
            var setup = Columns(12, (0, Dot(Amber)), (0, T(Loc.FirstRunSetupDriverFreeMode.Text, FBody, Ink, true)),
                (1, Wrap(Loc.PeripheralsAudioAndDisplaysWorkWithoutA.Text, FSmall, Slate)),
                (0, Btn(Loc.SafetyDiagnostics.Text, () => Navigate("safety"), Inset)),
                (0, Btn(Loc.Collapse.Text, () => { settings = settings with { SetupDismissed = true }; SaveSettings(); Refresh(); }, Clear, Slate)));
            list.Children.Add(Box(setup, CardFill, 16, 10));
        }
        countdown = null;
        seconds = null;
        void Strip(string text, string bg, string fg, Element action) => list.Children.Add(Box(Pair(H(9, Dot(fg), T(text, FSmall, fg, true)), action), bg, 14, 7, Clear));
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
