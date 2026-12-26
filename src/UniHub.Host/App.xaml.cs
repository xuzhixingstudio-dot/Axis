using Microsoft.UI.Xaml;
using Microsoft.UI.Windowing;
using UniHub.Core;
using UniHub.Core.Firmware;
using UniHub.Core.Protocols;
using UniHub.MockSandbox;
using UniHub.Ipc;
using UniHub.Shared;
using UniHub.UI;

namespace UniHub.Host;

public partial class App : Application
{
    MainWindow? main;
    FloatingBatteryWindow? floating;
    StatePersistence? persistence;
    FullscreenHudWatcher? watcher;
    TrayIcon? tray;
    bool exiting;

    public App() => InitializeComponent();

    SingleInstanceGuard? instance;
    static string? Option(string key) => Environment.GetCommandLineArgs()
        .FirstOrDefault(x => x.StartsWith("--" + key + "=", StringComparison.Ordinal))?[(key.Length + 3)..];

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        if (!HostPrivilegeGuard.CanStart()) { Environment.ExitCode = 1; Exit(); return; }
        var mode = LaunchOptions.ParseMode(Option("mode"));
        var screenshot = Option("screenshot");
        if (WindowLifecycle.NeedsInstance(mode.Desk(), screenshot != null))
        {
            var dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            try { instance = new(() => dispatcher.TryEnqueue(Wake)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
            {
                System.Diagnostics.Trace.TraceError("Instance guard: {0}", e.Message);
                Environment.ExitCode = 1;
                Exit();
                return;
            }
            if (!instance.Primary)
            {
                instance.Dispose();
                if (screenshot != null) Environment.ExitCode = 1;
                Exit();
                return;
            }
        }
        OpenDesk(mode, screenshot, LaunchOptions.Minimized(Environment.GetCommandLineArgs()));
    }

    void Wake()
    {
        if (exiting || main == null) return;
        Restore();
        if (tray is { IsRegistered: false }) tray.OnWake();
    }

    void Restore()
    {
        if (exiting || main is not { } window) return;
        if (window.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
            presenter.Restore();
        window.AppWindow.Show();
        window.Activate();
        SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(window));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool SetForegroundWindow(nint hwnd);

    // Register lazy actions only. No I/O or hardware discovery during shell construction.
    static partial void AddBoardBenefits(ref IBoardBenefitSource? source);
    static partial void AddBoardSetup(IBoardBenefitSource? source, ref IBoardSetup? setup, ref Func<DaemonServiceState>? state);
    static partial void AddImages(Func<nint> owner, ref IDeviceAssetActions? actions);
    static partial void AddPackImporter(Func<nint> owner, ref IProtocolPackImporter? importer);

    async void OpenDesk(LaunchMode mode, string? screenshot = null, bool minimized = false)
    {
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UniHub");
        persistence = screenshot == null ? new StatePersistence(mode == LaunchMode.Mock ? Path.Combine(directory, "Mock") : directory) : null;
        WindowTheme.Select(Option("theme") ?? persistence?.Load().State.Theme ?? ThemeIds.Light);
        var client = new DeskClient(mode, persistence, screenshot != null);
        var firmware = mode.Desk() == null ? null : FirmwareUpdateCoordinator.TryCreate(client,
            HardwareInventory.Identify, FirmwareTools.Create(mode == LaunchMode.Mock), simulate: mode == LaunchMode.Mock);
        nint hwnd = 0;
        IUpdateChecker? checker = null;
        IBoardSetup? setup = null;
        IDeviceAssetActions? images = null;
        IProtocolPackImporter? importer = null;
        if (screenshot == null && mode is LaunchMode.Control or LaunchMode.ReadOnly)
        {
            IBoardBenefitSource? benefits = null;
            Func<DaemonServiceState>? service = null;
            AddUpdateChecker(MainWindow.LoadAutoCheckUpdates(), ref checker);
            AddBoardBenefits(ref benefits);
            AddBoardSetup(benefits, ref setup, ref service);
            client.ReadServiceState = service;
            AddImages(() => hwnd, ref images);
            AddPackImporter(() => hwnd, ref importer);
        }
        var window = main = new MainWindow(client, mode.Desk(), client.Mismatch, ToggleBattery, firmware,
            setup, images, importer, checker);
        hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        HardwareLease? lease = null;
        client.Busy = () => window.Busy;
        window.ThemeToggle += ChangeTheme;
        window.LanguageChanged += () => tray?.RefreshLanguage();
        window.SnapshotChanged += snapshot => floating?.UpdateSnapshot(snapshot);
        window.RestoreRequested += Restore;
        window.LeaveApproved += next =>
        {
            lease?.Dispose();
            DisposeTray();
            floating?.Close();
            if (next != null && screenshot == null)
                OpenDesk(LaunchOptions.FromDesk(next.Value), minimized: !window.AppWindow.IsVisible ||
                    window.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized });
        };
        window.Closed += (_, _) => { if (main == window) Cleanup(); };
        WindowTheme.Apply(window);
        try { window.AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "assets", "brand", "axis.ico")); }
        catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("Using embedded window icon: {0}", ex.Message); }
        if (screenshot == null)
        {
            try
            {
                tray = new TrayIcon(hwnd, Restore, window.ToggleBattery, window.RequestClose);
                minimized = TrayRegistrationState.CanStartHidden(minimized, tray.IsRegistered);
            }
            catch (InvalidOperationException e) { System.Diagnostics.Trace.TraceError(e.Message); }
        }
        else window.Content.IsHitTestVisible = false;
        if (tray == null || !minimized) window.Activate();

        // No probe, diagnostics or device handle before the shell and the machine lease.
        if (mode is LaunchMode.Control or LaunchMode.ReadOnly)
        {
            lease = new HardwareLease(active =>
            {
                if (!active) client.Revoke();
                window.DispatcherQueue.TryEnqueue(() =>
                {
                    if (main != window || exiting) return;
                    if (screenshot != null)
                    {
                        if (!active) { Environment.ExitCode = 1; window.RequestClose(); }
                        return;
                    }
                    if (active) window.ResumeSession();
                    else window.PauseAfterLeave(() =>
                    {
                        lease?.Release();
                        floating?.Close();
                    }, inactive: true);
                });
            });
            client.Ownership = lease.Acquire(hwnd);
            if (!client.Ownership.Owned)
            {
                window.Paused(client.Ownership);
                if (screenshot != null) { Environment.ExitCode = 1; window.RequestClose(); }
                return;
            }
        }

        try
        {
            var first = await client.StartAsync();
            if (exiting || main != window || client.Stopped) return;
            window.Present(first.Baseline, first.Snapshot, Option("page"), first.Device);
            if (mode is LaunchMode.Control or LaunchMode.ReadOnly && Environment.GetEnvironmentVariable("UNIHUB_LIVE_SUMMARY") == "1")
                await WriteLiveSummary(first.Baseline);
            if (screenshot == null || main != window || exiting) return;
            if (mode == LaunchMode.Mock && Option("press") == "active") window.ShowPressSample();
            await Capture.SaveAsync(window, screenshot, int.TryParse(Option("scroll"), out var y) ? y : 0);
        }
        catch (Exception e)
        {
            if (exiting || main != window || client.Stopped) return;
            System.Diagnostics.Trace.TraceError("Opening desk: {0}", e.Message);
            if (screenshot != null) { Console.Error.WriteLine(e); Environment.ExitCode = 1; }
            else window.PauseAfterLeave(() => lease?.Dispose(), inactive: false);
        }
        finally
        {
            if (screenshot != null && !exiting && main == window) window.RequestClose();
        }
    }

    // One lifetime per desk, including the first read. The frozen capture view still
    // shuts down its real owner. Mock and daemon views have no local hardware to release.
    private sealed class DeskClient(LaunchMode mode, StatePersistence? store, bool capture) : ISafeShutdownHubClient
    {
        private IHubIpcClient? inner;
        private HubSnapshot? frozen;
        private DeckListener? deck;
        private Task? startup;
        private readonly CancellationTokenSource stop = new();
        public bool Stopped => stop.IsCancellationRequested;
        public Func<DaemonServiceState>? ReadServiceState { get; set; }
        public Func<bool>? Busy { get; set; }
        public HardwareOwnershipState? Ownership { get; set; } = mode == LaunchMode.Mock ? new(false, false, false, true) : null;
        public void Revoke() => stop.Cancel();

        public void Mismatch(string device, CapabilityId capability, byte? code)
        {
            if (inner is MockHubClient sandbox) sandbox.Simulation.FailNextReadback(device, capability, code);
        }

        public Task<(HubSnapshot Baseline, HubSnapshot Snapshot, string? Device)> StartAsync()
        {
            var task = Task.Run(InitializeAsync);
            startup = task;
            return task;
        }

        private async Task<(HubSnapshot, HubSnapshot, string?)> InitializeAsync()
        {
            var token = stop.Token;
            token.ThrowIfCancellationRequested();
            if (mode == LaunchMode.Mock) inner = new MockHubClient();
            else if (mode == LaunchMode.Daemon) inner = new DaemonViewClient(new NamedPipeHubClient());
            else if (mode == LaunchMode.DaemonDev) inner = new DaemonViewClient(NamedPipeHubClient.ForConsole());
            else
            {
                if (Ownership?.Owned != true) throw new InvalidOperationException("Hardware lease required.");
                var diagnostics = PeripheralReads.Diagnostics();
                token.ThrowIfCancellationRequested();
                var desktop = new DesktopSession(!capture) { ReadServiceState = ReadServiceState };
                deck = new DeckListener();
                var protocols = new ProtocolDiagnostics(new(), HardwareInventory.Scan,
                    ignoredStore: capture ? null : new IgnoredDeviceStore());
                var local = LiveAdapters.CreateControlled(Option("wol-mac"), store, Option("tv-ip"), desktop, deck, protocols);
                inner = local;
                inner = new UnifiedLiveHubClient(local, mode == LaunchMode.ReadOnly, DaemonViewClient.ForLiveControl(),
                    diagnostics, protocols, desktop, new DeviceAppearance(new(), new ColorwayStore(), HardwareInventory.Identify));
                if (!capture) deck.Client = this;
            }
            token.ThrowIfCancellationRequested();
            var baseline = await PullAsync(token);
            var device = Option("device");
            if (device == "monitor") device = baseline.Devices.Values.FirstOrDefault(d => d.Find<DisplayDdc>() != null)?.Id;
            if (capture && mode == LaunchMode.Control && Option("page")?.Split(':')[0] == "focus" &&
                device != null && baseline.Devices.TryGetValue(device, out var keyboard) &&
                keyboard.Connected && keyboard.Handle == HandleState.Acquired && keyboard.Find<KeyboardMatrix>() is { Keys.IsEmpty: true })
                baseline = (await ExecuteAsync(new Write(device, new RefreshKeyboardMatrix()), token)).State;
            var sandbox = inner as MockHubClient;
            if (sandbox != null && Option("demo") == "true")
            {
                foreach (var d in baseline.Devices.Values)
                {
                    if (d.Find<Dpi>() is { } dpi && dpi.Stages.Contains(1600))
                        await sandbox.ExecuteAsync(new Write(d.Id, new SetDpi(dpi.Stages, dpi.Stages.IndexOf(1600))));
                    if (d.Find<RapidTrigger>()?.Settings is { } rt)
                        await sandbox.ExecuteAsync(new Write(d.Id, new ApplyTrigger(rt with
                        { Enabled = true, Default = rt.Default with { Actuation = 0.15m } })));
                    if (d.Find<Eq>() is { } eq && eq.Presets.TryGetValue("脚步", out var bands))
                        await sandbox.ExecuteAsync(new Write(d.Id, new SetEq(bands)));
                    if (d.Find<GameAudio>()?.Presets.FirstOrDefault(p => p.Preset == EqPreset.Fps1) is { } profile)
                        await sandbox.ExecuteAsync(new Write(d.Id, new SetEqProfile(profile)));
                }
            }
            if (capture && sandbox == null) frozen = baseline;
            return (baseline, sandbox == null ? baseline : await PullAsync(token), device);
        }

        private HubSnapshot Stamp(HubSnapshot state) => state.Live == null || Ownership == null ? state :
            state with { Live = state.Live with { Ownership = Ownership } };

        public async ValueTask<HubSnapshot> PullAsync(CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(Stopped, this);
            return frozen ?? Stamp(await inner!.PullAsync(cancellationToken).ConfigureAwait(false));
        }

        public async ValueTask<Reply> ExecuteAsync(HubCommand command, CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(Stopped, this);
            if (frozen != null) return new(Outcome.Locked, frozen, []);
            var reply = await inner!.ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
            return reply with { State = Stamp(reply.State) };
        }

        public async Task<SafeLeaveResult> PrepareLeaveAsync(CancellationToken ct = default)
        {
            if (deck != null) deck.Client = null;
            var until = Environment.TickCount64 + 5000;
            // Give queued UI commands time to settle before closing admission. A
            // revoked session has already stopped admitting new commands.
            while (!Stopped && Busy?.Invoke() == true && Environment.TickCount64 < until) await Task.Delay(40, ct);
            if (!Stopped && Busy?.Invoke() == true) return StartupLabels.Pending();
            Revoke();
            if (startup is { IsCompleted: false } task)
            {
                await Task.WhenAny(task, Task.Delay(5000, ct));
                if (!task.IsCompleted) return StartupLabels.Pending();
            }
            if (inner is ISafeShutdownHubClient safe) return await safe.PrepareLeaveAsync(ct);
            (inner as IDisposable)?.Dispose();
            inner = null;
            return new(true, null, []);
        }
    }

    // One opt-in, local deployment check. Exclude paths, serials, process names and audio endpoints.
    private static async Task WriteLiveSummary(HubSnapshot snapshot)
    {
        try
        {
            var service = await DaemonViewClient.ForLiveControl().PullAsync();
            var board = snapshot.Devices.GetValueOrDefault("board")?.Find<Lighting>();
            var report = new
            {
                Environment.ProcessId, snapshot.Live?.Unified, snapshot.Live?.DaemonConnected, snapshot.Live?.ReadOnly,
                service.Live?.Diagnostics, snapshot.Live?.Unavailable,
                Devices = snapshot.Devices.Values.Select(d => new
                {
                    Category = d.Category.ToString(), d.Connected, Handle = d.Handle.ToString(),
                    Battery = d.Find<Battery>()?.Percent,
                    Capabilities = d.Capabilities.Keys.Select(k => k.ToString())
                }),
                Board = board?.Status, Memory = board?.Memory?.Modules,
                Sensors = service.Devices.Values.Where(d => d.Find<Telemetry>() != null)
                    .Select(d => new { d.Model, d.Find<Telemetry>()!.Metrics })
            };
            await Console.Out.WriteLineAsync(System.Text.Json.JsonSerializer.Serialize(report));
        }
        catch (IOException) { /* A closed output stream must not prevent window activation. */ }
    }

    void ChangeTheme()
    {
        if (exiting || persistence == null) return;
        var next = WindowTheme.Next;
        WindowTheme.Select(next);
        if (main != null)
        {
            WindowTheme.Apply(main);
            main.RefreshTheme();
        }
        if (floating != null)
        {
            floating.RefreshTheme(main!.Snapshot);
            WindowTheme.Apply(floating);
        }
        persistence.TrySaveTheme(next);
    }

    void DisposeTray()
    {
        var previous = tray;
        tray = null;
        previous?.Dispose();
    }

    void Cleanup()
    {
        if (exiting) return;
        exiting = true;
        instance?.Dispose();
        DisposeTray();
        floating?.Close();
    }

    void ToggleBattery(HubSnapshot snapshot)
    {
        if (exiting || persistence == null) return;
        if (floating != null) { floating.Close(); return; }
        var store = persistence;
        var hud = floating = new FloatingBatteryWindow(snapshot);
        WindowTheme.Apply(hud);
        var window = hud.AppWindow;
        if (persistence.Load().State.FloatingHudPosition is { } saved)
        {
            var area = DisplayArea.GetFromPoint(new(saved.X, saved.Y), DisplayAreaFallback.Nearest).WorkArea;
            var pos = FloatingHudPosition.ClampToWorkArea(saved.X, saved.Y, window.Size.Width, window.Size.Height,
                new(area.X, area.Y, area.X + area.Width, area.Y + area.Height));
            window.Move(new(pos.X, pos.Y));
        }
        var last = window.Position;
        var save = hud.DispatcherQueue.CreateTimer();
        save.Interval = TimeSpan.FromMilliseconds(350);
        save.IsRepeating = false;
        void Save() => store.TrySavePosition(new(last.X, last.Y));
        save.Tick += (_, _) => Save();
        window.Changed += (_, change) =>
        {
            if (!change.DidPositionChange || floating != hud ||
                window.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized }) return;
            last = window.Position;
            save.Stop();
            save.Start();
        };
        hud.Closed += (_, _) =>
        {
            floating = null;
            watcher?.Dispose();
            watcher = null;
            save.Stop();
            Save();
            if (!exiting) main?.BatteryClosed();
        };
        watcher = new FullscreenHudWatcher(full =>
        {
            if (floating != hud) return;
            if (full) window.Hide(); else window.Show(false);
        });
        hud.Activate();
    }
}
