namespace UniHub.UI;

public sealed partial class MainWindow
{
    readonly IUpdateChecker? updateChecker;

    public static bool LoadAutoCheckUpdates() => UiSettings.Load(UiSettings.FilePath).AutoCheckUpdates;

    string? dismissedVersion;

    static string UpdateSummary(UpdateCheckStatus status) => Loc.AxisVersion.Format(status.CurrentVersion,
        status.State switch
        {
            UpdateCheckState.Checking => Loc.AxisChecking.Text,
            UpdateCheckState.UpToDate when status.LatestVersion == null => Loc.AxisUnpublished.Text,
            UpdateCheckState.UpToDate => Loc.AxisCurrent.Text,
            UpdateCheckState.UpdateAvailable => Loc.AxisAvailable.Format(status.LatestVersion?.TrimStart('v')),
            UpdateCheckState.Failed => Loc.AxisFailed.Text,
            _ => Loc.AxisUnchecked.Text
        });

    void BuildUpdateMenu(StackPanel menu, Flyout flyout)
    {
        if (updateChecker is not { } checker) return;
        var toggle = SwitchRow(Loc.AxisAutoCheck.Text, null, checker.AutoCheckEnabled, enabled =>
        {
            settings = settings with { AutoCheckUpdates = enabled };
            SaveSettings();
            checker.SetAutoCheck(enabled);
        }, true);
        toggle.Margin = new(12, 6, 12, 6);
        menu.Children.Add(toggle);
        var note = Wrap(UpdateSummary(checker.Status), FCaption, Slate);
        var check = Btn(V(1, T(Loc.AxisCheck.Text, FBody, Ink, true), note),
            () => { _ = checker.CheckNowAsync(default); }, P.Popup, height: 58, pad: 12, tile: true);
        check.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        menu.Children.Add(check);
        void RefreshStatus()
        {
            note.Text = UpdateSummary(checker.Status);
            check.IsEnabled = checker.Status.State != UpdateCheckState.Checking;
            NameOf(check, Loc.AxisCheck.Text + " · " + note.Text);
        }
        var dispatcher = DispatcherQueue;
        void Changed(object? sender, EventArgs args) => dispatcher.TryEnqueue(() => { if (!closed) RefreshStatus(); });
        checker.Changed += Changed;
        void Detach(object? sender, object args)
        {
            checker.Changed -= Changed;
            flyout.Closed -= Detach;
        }
        flyout.Closed += Detach;
        RefreshStatus();
    }

    void BuildUpdateStrip(StackPanel content)
    {
        if (updateChecker is not { } checker) return;
        // The banner region is keyed on hardware state. Update just this row when a check finishes.
        Border? strip = null;
        void Show()
        {
            if (strip != null) content.Children.Remove(strip);
            strip = null;
            if (content.Children.Count == 0) content.Margin = new(0, 0, 0, -10);
            if (closed || state.DisplayConfirmationDeadline != null ||
                checker.Status is not { State: UpdateCheckState.UpdateAvailable, LatestVersion: { } tag } ||
                tag == dismissedVersion) return;
            strip = Box(Columns(9, (0, Dot(Pine)), (1, T(Loc.AxisAvailable.Format(tag.TrimStart('v')), FSmall, Ink, true)),
                (0, Btn(Loc.AxisDownload.Text, checker.OpenReleasesPage, Inset)),
                (0, Btn(Loc.AxisDismiss.Text, () => { dismissedVersion = tag; Show(); }, Clear, Slate))),
                CardFill, 14, 7, Clear);
            content.Children.Add(strip);
            content.Margin = new(0, 0, 0, 2);
        }
        var dispatcher = DispatcherQueue;
        void Changed(object? sender, EventArgs args) => dispatcher.TryEnqueue(() => { if (!closed && content.IsLoaded) Show(); });
        content.Loaded += (_, _) => { checker.Changed += Changed; Show(); };
        content.Unloaded += (_, _) => checker.Changed -= Changed;
    }
}
