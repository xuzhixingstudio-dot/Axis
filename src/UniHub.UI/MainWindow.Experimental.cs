using System.Runtime.CompilerServices;
using static UniHub.Shared.ExperimentalOperation;

namespace UniHub.UI;

public sealed partial class MainWindow
{
    // Host attaches typed input data to the exact in-process state. A JSON
    // snapshot or a community device card cannot create these actions.
    public sealed record ExperimentalPanel(ExperimentalDeviceFingerprint? Fingerprint,
        int? Dpi, ImmutableArray<RangeSpec> Ranges, int? Hz, ImmutableArray<int> Rates,
        bool Onboard, int? Target, int? Actual, Func<ExperimentalOperation, int, HubCommand> Edit,
        Func<HubCommand> Retry);
    static readonly ConditionalWeakTable<ExperimentalDeviceState, ExperimentalPanel> panels = new();
    public static void BindExperimental(ExperimentalDeviceState state, ExperimentalPanel panel) => panels.Add(state, panel);

    static string TrialName(ExperimentalOperation op) => op == LogitechDpi ? Loc.TrialDpi.Text : Loc.PollingRate.Text;

    void TrialCommand(HubCommand command)
    {
        if (ReadOnly || Suspended) return;
        if (command is ConfirmExperimentalChange or RevertExperimentalChange)
        {
            _ = AnswerNow();
            return;
        }
        if (queue.Running("experiment")) { Notify(Loc.TrialBusy.Text); return; }
        Post(WriteQueue.Everything, "experiment", Run);

        async Task AnswerNow()
        {
            try { await Run(); }
            catch (ObjectDisposedException) { }
            catch (Exception) { if (!closed) Notify(Loc.TrialFailure.Text, fault: true); }
        }

        async Task Run()
        {
            var reply = await hub.ExecuteAsync(command);
            if (closed) return;
            state = reply.State;
            if (!reply.Success) Notify(reply.Outcome == Outcome.Invalid ? Loc.TrialInvalid.Text :
                Loc.TrialFailure.Text, fault: true);
            Refresh();
        }
    }

    void BuildExperimentalBanner(StackPanel content, Device device)
    {
        if (ReadOnly || device.Category != DeviceCategory.Pointer) return;
        var id = device.Id;
        ExperimentalDeviceState? Current() => state.ExperimentalDevices?.GetValueOrDefault(id);
        // The outer island key does not change on grant, timeout or recovery.
        // Keep an edited number intact across harmless inventory refreshes.
        string Key()
        {
            if (Current() is not { } s || !panels.TryGetValue(s, out var p)) return "";
            return $"{s}|{string.Join(',', s.AllowedOperations)}|{p.Fingerprint}|{p.Dpi}|{p.Hz}|{p.Onboard}|" +
                $"{string.Join(',', p.Ranges)}|{string.Join(',', p.Rates)}|{p.Target}|{p.Actual}";
        }
        StackPanel? card = null;
        binder.Region(Key, () =>
        {
            if (card != null) content.Children.Remove(card);
            if (Current() is not { } s || !panels.TryGetValue(s, out var p)) return;
            card = V(9);
            content.Children.Add(card);
            void NoteTrial(string text) => card.Children.Add(Wrap(text, FSmall, P.IslandSecondary));
            if (s.Consented || s.PendingConfirm != null)
                card.Children.Add(Pair(Pill(Loc.Trial.Text), Btn(Loc.TrialExit.Text,
                    () => TrialCommand(new RevokeExperimentalConsent(id)), P.IslandInset, P.OnIslandInset, height: 28)));
            if (s.BlockedByConflict) NoteTrial(Loc.TrialStop.Text);
            if (s.NoticeCode == "Storage") NoteTrial(Loc.TrialStorage.Text);
            else if (s.BlockedByFaultLock)
            {
                NoteTrial(Loc.TrialFault.Text);
                if (s.NoticeCode == "Mismatch" && !s.BlockedByConflict)
                    card.Children.Add(Btn(Loc.ReadAgain.Text, () => TrialCommand(p.Retry())));
            }
            if (p.Target != null) NoteTrial(Loc.TrialResult.Format(p.Target, p.Actual?.ToString() ?? Loc.Unknown.Text));
            if (s.PendingConfirm is { } pending)
            {
                var clock = T("", FSmall, P.IslandText, true);
                var ticker = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
                void Count() => clock.Text = Loc.Seconds.Format(Math.Max(0, Math.Ceiling(
                    (pending.DeadlineUtc - DateTimeOffset.UtcNow).TotalSeconds)));
                ticker.Tick += (_, _) => Count();
                clock.Loaded += (_, _) => { Count(); ticker.Start(); };
                clock.Unloaded += (_, _) => ticker.Stop();
                NoteTrial($"{TrialName(pending.Operation)}  {pending.PreviousSummary} → {pending.AppliedSummary}");
                card.Children.Add(H(8, clock, Btn(Loc.TrialKeep.Text, () => TrialCommand(
                    new ConfirmExperimentalChange(id, pending.Operation, pending.DeadlineUtc)), P.Accent, P.OnAccent),
                    Btn(Loc.TrialUndo.Text, () => TrialCommand(new RevertExperimentalChange(id,
                        pending.Operation, pending.DeadlineUtc)))));
                return;
            }
            if (s.BlockedByConflict || s.BlockedByFaultLock) return;
            if (s.RequiresReconsent) NoteTrial(Loc.TrialAgain.Text);
            if (!s.Eligible || p.Fingerprint == null)
            {
                NoteTrial(p.Onboard ? Loc.TrialMode.Text : Loc.TrialRead.Text);
                return;
            }
            if (!s.Consented)
            {
                var scope = Loc.TrialScope.Format(string.Join(" / ", s.AllowedOperations.Select(TrialName)));
                NoteTrial(scope);
                card.Children.Add(Btn(Loc.TryControl.Text, async () =>
                {
                    if (await Confirm(Loc.TryControl.Text, device.Model + "\n" + scope, Loc.TrialConsent.Text))
                        TrialCommand(new GrantExperimentalConsent(id, p.Fingerprint, s.AllowedOperations));
                }, P.IslandAction, P.OnIslandAction));
                return;
            }
            if (s.RecoveryNotice != null) return;
            if (s.AllowedOperations.Contains(LogitechDpi) && p.Dpi is int dpi && !p.Ranges.IsDefaultOrEmpty)
            {
                var input = Field(dpi, new([dpi], 0, new(p.Ranges.Min(r => r.Min), p.Ranges.Max(r => r.Max), 1)), true);
                NameOf(input, Loc.TrialDpi.Text);
                card.Children.Add(H(8, T(Loc.TrialDpi.Text, FSmall, P.IslandText), input,
                    Btn(Loc.Apply.Text, () =>
                    {
                        var v = input.Value;
                        if (!double.IsInteger(v) || v == dpi || !p.Ranges.Any(r => r.Contains((int)v)))
                        { Notify(Loc.TrialInvalid.Text); return; }
                        TrialCommand(p.Edit(LogitechDpi, (int)v));
                    })));
            }
            if (s.AllowedOperations.Contains(LogitechPollingRate) && p.Hz is int hz)
                card.Children.Add(V(5, T(Loc.PollingRate.Text, FSmall, P.IslandText),
                    Cells(3, 6, p.Rates.Select(rate => (Element)Btn($"{rate} Hz",
                        () => TrialCommand(p.Edit(LogitechPollingRate, rate)), enabled: rate != hz)))));
        });
    }

    void BuildExperimentalRecoveryStrip(StackPanel content)
    {
        if (ReadOnly) return;
        Element? strip = null;
        ExperimentalDeviceState? Next() => state.ExperimentalDevices?.Values.FirstOrDefault(s => s.RecoveryNotice != null);
        binder.Region(() =>
        {
            var s = Next();
            var panel = s != null && panels.TryGetValue(s, out var p) ? p : null;
            return (s?.RecoveryNotice, s?.NoticeCode, s?.BlockedByFaultLock, s?.BlockedByConflict,
                s?.Eligible, s?.Consented, s?.RequiresReconsent, panel?.Target, panel?.Actual,
                s?.RecoveryNotice is { } n && s.AllowedOperations.Contains(n.Operation));
        }, () =>
        {
            if (strip != null) content.Children.Remove(strip);
            if (content.Children.Count == 0) content.Margin = new(0, 0, 0, -10);
            if (Next() is not { RecoveryNotice: { } n } s) return;
            var prompt = Loc.TrialRecover.Format(n.DeviceName, TrialName(n.Operation), n.PreviousSummary, n.AppliedSummary);
            if (s.NoticeCode != null) prompt = Loc.TrialUnconfirmed.Text + " " + prompt;
            if (panels.TryGetValue(s, out var panel) && panel.Target is int target)
                prompt += "  " + Loc.TrialResult.Format(target, panel.Actual?.ToString() ?? Loc.Unknown.Text);
            if (s.BlockedByConflict) prompt += "  " + Loc.TrialStop.Text;
            else if (s.NoticeCode == "OtherIdentity") prompt += "  " + Loc.TrialRestoreIdentity.Text;
            else if (s.RequiresReconsent) prompt += "  " + Loc.TrialAgain.Text;
            var stripView = Box(V(6, Wrap(prompt, FSmall, Ink), H(8,
                Btn(Loc.TrialRestore.Text, () => TrialCommand(new RecoverExperimentalChange(n.DeviceId, n.Operation)),
                    P.Accent, P.OnAccent, enabled: s.Consented && s.Eligible && s.NoticeCode != "OtherIdentity" &&
                        s.AllowedOperations.Contains(n.Operation) && !s.BlockedByConflict && !s.BlockedByFaultLock),
                Btn(Loc.TrialDismiss.Text, () => TrialCommand(new DismissExperimentalRecovery(n.DeviceId, n.Operation))))),
                P.WarningPanel, 16, 8);
            strip = stripView;
            content.Children.Add(stripView);
            content.Margin = new(0, 0, 0, 2);
        });
    }
}
