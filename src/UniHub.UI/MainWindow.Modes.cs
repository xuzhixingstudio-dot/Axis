namespace UniHub.UI;

public sealed partial class MainWindow
{
    readonly AppRunMode? mode;
    bool ready, leaving, permitted;
    SafeLeaveResult? blocked;
    readonly Border shield = new() { Visibility = Visibility.Collapsed };

    public event Action<AppRunMode?>? LeaveApproved;
    public event Action? RestoreRequested;

    public void Paused(HardwareOwnershipState ownership)
    {
        if (closed || leaving || blocked != null) return;
        ready = false;
        toasts.Navigate();
        state = new(ImmutableDictionary<string, Device>.Empty, [], [], null, null, false, false, [])
            { Live = new([]) { Ownership = ownership, Unified = true, ReadOnly = true } };
        Build();
    }

    void StartupPage()
    {
        var logo = H(10, HorizonMark(), T(Loc.ProductName.Text, 20, Ink, true));
        logo.IsHitTestVisible = false;
        var bar = dragHost = Columns(12, (1, drag), (0, ToolMenu()), (0, new Border { Width = 140 }));
        bar.Children.Add(logo);
        head.Children.Add(bar);
        var owner = state.Live?.Ownership;
        var body = V(18);
        body.MaxWidth = 540;
        body.Margin = new(24, 36, 24, 24);
        if (owner is { Owned: false })
        {
            var reason = owner.PausedByOtherSession ? Loc.PausedDesk :
                owner.OwnerHint == "inactive" ? Loc.InactiveDesk : Loc.UnavailableDesk;
            body.Children.Add(Wrap(reason.Text, FTitle, Ink));
            var buttons = H(10, Btn(Loc.Retry.Text, () => RequestLeave(mode), P.Accent, P.OnAccent));
            if (mode != AppRunMode.Mock && !daemon)
                buttons.Children.Add(Btn(Loc.MockMode.Text, () => RequestLeave(AppRunMode.Mock), CardFill));
            body.Children.Add(buttons);
        }
        else
        {
            body.Children.Add(T(mode == AppRunMode.Mock ? Loc.PreparingDesk.Text : Loc.ReadingDesk.Text, FTitle, Ink, true));
            body.Children.Add(new ProgressBar { IsIndeterminate = true, Foreground = B(Mint) });
            body.Children.Add(Box(V(12, Box(new Border { Height = 36 }, Inset), Box(new Border { Height = 18 }, Inset))));
        }
        scroll.Content = body;
    }

    void ModeRows(StackPanel menu, Flyout flyout)
    {
        menu.Children.Add(Rule());
        foreach (var next in Enum.GetValues<AppRunMode>())
        {
            var selected = next == mode;
            var label = Loc.ModeName(next).Text;
            var button = Btn(Pair(T(label, FBody, Ink, selected), selected ? Icon("\uE73E", 14, Mint) : new Border()),
                () => { flyout.Hide(); if (!selected) RequestLeave(next); }, selected ? Inset : P.Popup, height: 34, tile: true);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            NameOf(button, label);
            menu.Children.Add(button);
        }
    }

    public void RequestClose() => RequestLeave(null);

    public void PauseAfterLeave(Action release, bool inactive) =>
        RequestLeave(mode, () =>
        {
            queue.Close();
            downloadCancellation?.Cancel();
            release();
            leaving = false;
            blocked = null;
            shield.Visibility = Visibility.Collapsed;
            head.IsHitTestVisible = scroll.IsHitTestVisible = toasts.View.IsHitTestVisible = true;
            Paused(new(false, false, true, false, inactive ? "inactive" : null));
        });

    public void ResumeSession()
    {
        if (state.Live?.Ownership is { Owned: false } && blocked == null) RequestLeave(mode);
    }

    // The host replaces the whole desk after a successful leave. No old draft,
    // queued write, timer, undo entry or firmware session follows into a new mode.
    async void RequestLeave(AppRunMode? next, Action? pause = null)
    {
        if (closed || leaving || permitted) return;
        leaving = true;
        timer.Stop();
        switchPreview?.Pause();
        head.IsHitTestVisible = scroll.IsHitTestVisible = toasts.View.IsHitTestVisible = false;
        shield.Background = B(P.Canvas);
        shield.Visibility = Visibility.Visible;
        shield.Child = T(Loc.LeavingDesk.Text, FTitle, Ink, true);
        shield.Padding = new(30);
        // Defer Close until the cancellable native Closing callback has returned.
        await Task.Yield();
        var result = await WindowLifecycle.LeaveAsync(hub, () =>
        {
            if (pause != null) { pause(); return; }
            permitted = true;
            LeaveApproved?.Invoke(next);
            Close();
        });
        if (result.Allowed) return;
        root.IsHitTestVisible = true;
        blocked = result;
        leaving = false;
        var retry = Btn(Loc.Retry.Text, () => RequestLeave(next, pause), P.Accent, P.OnAccent);
        shield.Child = V(14, T(Loc.LeaveBlocked.Text, FTitle, Red, true),
            new ScrollViewer { Content = Wrap(Loc.LeaveFailure(result), FBody, Ink), MaxHeight = 200 }, retry);
        RestoreRequested?.Invoke();
        retry.Focus(FocusState.Programmatic);
    }

    public bool Busy => queue.Busy || asking;
    bool Suspended => closed || leaving || blocked != null || !ready;
}
