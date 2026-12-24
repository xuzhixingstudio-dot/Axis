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

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        string? Option(string key) => Environment.GetCommandLineArgs()
            .FirstOrDefault(x => x.StartsWith("--" + key + "="))?[(key.Length + 3)..];
        var mode = LaunchOptions.ParseMode(Option("mode"));
        var screenshot = Option("screenshot");
        if (screenshot == null)
        {
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UniHub");
            persistence = new StatePersistence(mode == LaunchMode.Mock ? Path.Combine(directory, "Mock") : directory);
        }
        WindowTheme.Select(Option("theme") ?? persistence?.Load().State.Theme ?? ThemeIds.Light);
        var sandbox = mode == LaunchMode.Mock ? new MockHubClient() : null;
        var desktop = new DesktopSession(screenshot == null);
        var deck = new DeckListener();
        var protocols = new ProtocolDiagnostics(new(), HardwareInventory.Scan);
        IHubIpcClient hub = mode switch
        {
            LaunchMode.Daemon => new DaemonViewClient(new NamedPipeHubClient()),
            LaunchMode.DaemonDev => new DaemonViewClient(NamedPipeHubClient.ForConsole()),
            LaunchMode.Mock => sandbox!,
            _ => new UnifiedLiveHubClient(LiveAdapters.CreateControlled(Option("wol-mac"), persistence, Option("tv-ip"), desktop, deck, protocols),
                mode == LaunchMode.ReadOnly, DaemonViewClient.ForLiveControl(),
                await Task.Run(PeripheralReads.Diagnostics), protocols,
                desktop,
                new DeviceAppearance(new(), new ColorwayStore(), HardwareInventory.Identify))
        };
        deck.Client = hub;
        var baseline = await hub.PullAsync();
        var device = Option("device");
        if (device == "monitor") device = baseline.Devices.Values.FirstOrDefault(d => d.Find<DisplayDdc>() != null)?.Id;
        // The frozen screenshot client cannot perform the focus page's on-demand read.
        if (screenshot != null && mode == LaunchMode.Control && Option("page")?.Split(':')[0] == "focus" &&
            device != null && baseline.Devices.TryGetValue(device, out var keyboard) &&
            keyboard.Connected && keyboard.Handle == HandleState.Acquired && keyboard.Find<KeyboardMatrix>() is { Keys.IsEmpty: true })
            baseline = (await hub.ExecuteAsync(new Write(device, new RefreshKeyboardMatrix()))).State;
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
        var client = screenshot != null && sandbox == null ? new FrozenView(baseline) : hub;
        var firmware = hub is DaemonViewClient ? null : FirmwareUpdateCoordinator.TryCreate(client,
            HardwareInventory.Identify, FirmwareTools.Create(sandbox != null), simulate: sandbox != null);
        main = new MainWindow(client, baseline, sandbox == null ? baseline : await sandbox.PullAsync(), Option("page"), device,
            sandbox == null ? (_, _, _) => { } : sandbox.Simulation.FailNextReadback, ToggleBattery, hub is DaemonViewClient, firmware);
        main.ThemeToggle += ChangeTheme;
        main.LanguageChanged += () => tray?.RefreshLanguage();
        main.SnapshotChanged += snapshot => floating?.UpdateSnapshot(snapshot);
        main.Closed += (_, _) => { Cleanup(); (hub as IDisposable)?.Dispose(); };
        if (sandbox != null && screenshot != null && Option("press") == "active") main.ShowPressSample();
        await ShowAsync(main, main.ToggleBattery, screenshot);
        if (hub is UnifiedLiveHubClient && Environment.GetEnvironmentVariable("UNIHUB_LIVE_SUMMARY") == "1")
            await WriteLiveSummary(baseline);

        async Task ShowAsync(Window window, Action toggle, string? path)
        {
            WindowTheme.Apply(window);
            try { window.AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "assets", "brand", "axis.ico")); }
            catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("Using embedded window icon: {0}", ex.Message); }
            if (path != null) window.Content.IsHitTestVisible = false;
            if (path == null)
            {
                void Restore()
                {
                    if (window.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } p)
                        p.Restore();
                    window.AppWindow.Show();
                    window.Activate();
                }
                try
                {
                    tray = new TrayIcon(WinRT.Interop.WindowNative.GetWindowHandle(window), Restore, toggle);
                }
                catch (InvalidOperationException e) { System.Diagnostics.Trace.TraceError(e.Message); }
                if (tray == null || !LaunchOptions.Minimized(Environment.GetCommandLineArgs())) window.Activate();
                return;
            }
            window.Activate();
            try { await Capture.SaveAsync(window, path, int.TryParse(Option("scroll"), out var y) ? y : 0); }
            catch (Exception e) { Console.Error.WriteLine(e); Environment.ExitCode = 1; }
            finally { if (!exiting) window.Close(); }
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

    private sealed class FrozenView(HubSnapshot snapshot) : IHubIpcClient
    {
        public ValueTask<HubSnapshot> PullAsync(CancellationToken cancellationToken = default) => new(snapshot);
        public ValueTask<Reply> ExecuteAsync(HubCommand command, CancellationToken cancellationToken = default)
            => new(new Reply(Outcome.Locked, snapshot, []));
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

    void Cleanup()
    {
        if (exiting) return;
        exiting = true;
        tray?.Dispose();
        floating?.Close();
    }

    void ToggleBattery(HubSnapshot snapshot)
    {
        if (exiting || persistence == null) return;
        if (floating != null) { floating.Close(); return; }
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
        void Save() => persistence.TrySavePosition(new(last.X, last.Y));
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
