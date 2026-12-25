using static UniHub.Shared.BoardSetupPhase;

namespace UniHub.UI;

public sealed partial class MainWindow
{
    Task<BoardSetupStatus>? firstBoardCheck;
    readonly CancellationTokenSource boardLifetime = new();

    BoardTelemetryState BoardState => UiPolicy.BoardTelemetry(state, TimeProvider.System.GetTimestamp());
    bool ServiceNeedsAttention => Unified && Loc.SetupAttention(state.Live!.ServiceState, state.Live.DaemonConnected);
    static string BoardColor(BoardTelemetryState sensors) => sensors.Warning ? Amber : sensors.HasReadings ? Slate : P.Muted;
    (string, string) Source()
    {
        if (!Unified) return (ReadOnly ? Loc.ReadOnlyMode.Text : Loc.Simulated.Text, P.Muted);
        var sensors = BoardState;
        return (Loc.BoardLabel(sensors, boardSetup?.Status).Text, sensors.HasReadings ? Mint : BoardColor(sensors));
    }

    void BuildBoardSetupEntry(StackPanel menu, Flyout flyout)
    {
        if (boardSetup == null || !Unified) return;
        menu.Children.Add(Btn(Loc.SetupTitle.Text, () => { flyout.Hide(); OpenBoardSetupSheet(); }, P.Popup, height: 40));
    }

    void BuildBoardSetupBanner(StackPanel list)
    {
        if (boardSetup == null || !Unified || Suspended) return;
        if (firstBoardCheck == null)
        {
            Closed += (_, _) => boardLifetime.Cancel();
            SnapshotChanged += snapshot =>
            {
                if (snapshot.Live?.Ownership is { Owned: false }) boardLifetime.Cancel();
            };
            firstBoardCheck = boardSetup.RefreshAsync(boardLifetime.Token);
        }
        list.Children.Add(Area(() => (page, boardSetup.Status, BoardState), () =>
        {
            var status = boardSetup.Status;
            var sensors = BoardState;
            if (page != "desk" || !sensors.Warning && (status.Benefit == BoardBenefit.None ||
                status.Phase == Running && sensors.Source == BoardSource.Service))
                return new Border { Visibility = Visibility.Collapsed };
            var label = Loc.BoardSummary(sensors, status);
            var color = BoardColor(sensors);
            var ring = new Border { Width = 9, Height = 9, CornerRadius = new(5), BorderThickness = new(1.5), BorderBrush = B(sensors.HasReadings ? Mint : color) };
            var button = Btn(H(8, ring, T(label, FSmall, color)), OpenBoardSetupSheet, CardFill, height: 28);
            button.HorizontalAlignment = HorizontalAlignment.Left;
            NameOf(button, label);
            return button;
        }));
    }

    void BuildBoardSetupDiagnostics(StackPanel channels)
    {
        if (boardSetup == null || !Unified) return;
        channels.Children.Add(Area(() => (boardSetup.Status, BoardState), () =>
        {
            var sensors = BoardState;
            var messages = V(4, Wrap(Loc.BoardSummary(sensors, boardSetup.Status), FSmall, BoardColor(sensors)));
            if (sensors.ServiceWarning) messages.Children.Add(Wrap(Loc.ServiceOffline.Text, FSmall, Amber));
            return Columns(10, (1, messages),
                (0, Btn(Loc.SetupTitle.Text, OpenBoardSetupSheet, height: 28)));
        }));
    }

    async void OpenBoardSetupSheet()
    {
        if (boardSetup is not { } setup || asking || Suspended || !Unified || queue.Busy) return;
        asking = true;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(boardLifetime.Token);
        var token = lifetime.Token;
        var body = V(12);
        var dialog = new ContentDialog
        {
            XamlRoot = root.XamlRoot, Title = Loc.SetupTitle.Text,
            Content = new ScrollViewer { Content = body, MaxHeight = Math.Max(180, root.ActualHeight - 300) },
            CloseButtonText = Loc.SetupClose.Text, CornerRadius = new(24)
        };
        WindowTheme.StyleDialog(dialog);
        bool working = false;
        void Open(Action action)
        {
            try { action(); }
            catch (Exception) { if (!Suspended) Notify(Loc.ToolOpenFailed.Text, fault: true); }
        }
        dialog.Closing += (_, args) =>
        {
            if (working && !Suspended && setup.Status.Phase is Installing or Starting) args.Cancel = true;
        };
        async void Run(BoardSetupPhase? operation = null)
        {
            if (working || token.IsCancellationRequested || Suspended) return;
            working = true;
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(token);
            var current = setup.Status;
            Show(current with { Phase = operation ?? Starting }, operation == Downloading ? cancel : null);
            var progress = new Progress<BoardSetupStatus>(s =>
            {
                if (working && !cancel.IsCancellationRequested && !token.IsCancellationRequested && setup.Status.Phase == Downloading) Show(s, cancel);
            });
            try
            {
                var result = operation switch
                {
                    Downloading => await setup.PrepareAsync(progress, cancel.Token),
                    Installing => await setup.InstallAsync(cancel.Token),
                    Starting => await setup.EnableServiceAsync(cancel.Token),
                    _ => await setup.RefreshAsync(cancel.Token)
                };
                if (!token.IsCancellationRequested && !Suspended) Show(result);
            }
            catch (Exception) { if (!token.IsCancellationRequested) Show(current with { Phase = Failed }); }
            finally { working = false; }
        }
        void Show(BoardSetupStatus s, CancellationTokenSource? cancel = null)
        {
            body.Children.Clear();
            Element Gain(string label, BoardBenefit benefit, IEnumerable<string> keys) =>
                Inner(V(6, T(label, FBody, Ink, true), Wrap(Loc.SetupGain(benefit, keys), FSmall, Slate)), 12);
            var report = s.BenefitReport;
            body.Children.Add(Even(10, Gain(Loc.BoardRail.Text, report.Board, report.BoardReadings),
                Gain(Loc.CPU.Text, report.Cpu, report.CpuReadings)));
            if (s.IsPortable && s.Phase is not (Running or Starting))
                body.Children.Add(Wrap(Loc.SetupPortable.Text, FBody, Ink));
            if (!s.IsPortable || s.Phase != Offer)
                body.Children.Add(Wrap(Loc.SetupMessage(s).Text, FBody, Ink));
            if (s.Phase == Downloading && cancel != null)
            {
                var p = s.Progress;
                var total = p?.TotalBytes ?? 0;
                body.Children.Add(new ProgressBar { Maximum = Math.Max(1, total), Value = p?.ReceivedBytes ?? 0,
                    IsIndeterminate = total <= 0, Foreground = B(Pine), Background = B(Line) });
                if (total > 0) body.Children.Add(Num($"{p!.ReceivedBytes * 100 / total}%  ·  {p.BytesPerSecond / 1024:N0} KB/s", FSmall));
                body.Children.Add(Btn(Loc.Cancel.Text, cancel.Cancel));
                return;
            }
            if (s.Phase == Installing) body.Children.Add(Wrap(Loc.SetupRisk.Text, FSmall, Slate));
            if (s.Phase is Installing or Starting) return;
            if (!ReadOnly && !s.IsPortable && s.Benefit != BoardBenefit.None)
            {
                if (s.Detail == nameof(DaemonServiceState.NotInstalled) && s.Phase != RestartRequired)
                {
                    var readyToInstall = s.Phase == ReadyToInstall;
                    body.Children.Add(Wrap(Loc.SetupRisk.Text, FSmall, Slate));
                    body.Children.Add(Btn((readyToInstall ? Loc.SetupInstall : Loc.SetupDownload).Text,
                        () => Run(readyToInstall ? Installing : Downloading), P.Accent, P.OnAccent));
                }
                if (s.ServiceCanEnable)
                {
                    body.Children.Add(Wrap(Loc.SetupServiceInfo.Text, FSmall, Slate));
                    body.Children.Add(Btn((s.ServiceInstalled ? Loc.SetupStart : Loc.SetupEnable).Text, () => Run(Starting), P.Accent, P.OnAccent));
                }
            }
            if (ReadOnly) body.Children.Add(Wrap(Loc.ReadOnlyMode.Text, FSmall, P.Muted));
            if (s.Phase == NoReadings) body.Children.Add(Btn(Loc.SetupApps.Text, () => Open(setup.OpenInstalledApps)));
            body.Children.Add(Even(8, Btn(Loc.Refresh.Text, () => Run()), Btn(Loc.SetupWebsite.Text, () => Open(setup.OpenOfficialSite))));
        }
        try
        {
            if (firstBoardCheck != null) await firstBoardCheck;
            if (Suspended) return;
            Show(setup.Status);
            await dialog.ShowAsync();
        }
        catch (Exception) { if (!Suspended) Notify(Loc.SetupFailed.Text, fault: true); }
        finally { lifetime.Cancel(); asking = false; if (!Suspended) Render(); }
    }
}
