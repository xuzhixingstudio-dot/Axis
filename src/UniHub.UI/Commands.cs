namespace UniHub.UI;

// Everything that leaves the interface as a command: approval, queue, result.
public sealed partial class MainWindow
{
    readonly WriteQueue queue = new();
    readonly UndoLedger undo = new();

    void Notify(string text, bool fault = false, string key = "note") { if (text != "") toasts.Show(text, fault: fault, key: key); }

    void Post(string lane, string slot, Func<Task> work)
    {
        if (Suspended) return;
        queue.Post(lane, slot, toasts.Scope.Capture(async () =>
        {
            try { await work(); }
            catch (ObjectDisposedException) { }
            catch (Exception e)
            {
                if (!closed) Notify(Loc.ActionFailedRetry.Text + e.Message, fault: true, key: lane + ":" + slot);
                epoch++;
            }
        }));
    }

    void Settled(string lane) => Refresh(settled: lane);
    // The user said no, or the write was refused. Controls that already moved spring back to the hardware value.
    void Revert(HubCommand cmd) { epoch++; Refresh(settled: cmd is Write w ? w.DeviceId : WriteQueue.Everything); }

    void Put(Device d, Patch patch)
    {
        var write = new Write(d.Id, patch);
        if (ReadOnly) { ExplainReadOnly(); Revert(write); return; }
        var now = state.Devices.GetValueOrDefault(d.Id);
        var reason = now == null ? Loc.DeviceRemoved.Text : Blocked(now, patch.Id);
        if (reason != null) { Notify(reason); Revert(write); return; }
        Send(write);
    }

    async void Send(HubCommand cmd)
    {
        if (Suspended) return;
        if (ReadOnly && cmd is not (SetMaintenance or SetReleased or ReloadProtocolPacks or ExportHardwareReport
            or IgnoreUnmatchedDevices or RestoreIgnoredDevices or SetColorway)) { ExplainReadOnly(); Revert(cmd); return; }
        if (cmd is SetMaintenance { Enabled: true } or SetReleased { Released: true }) switchPreview?.Pause();
        if (await Approve(cmd) is not { } approved) { if (!closed) Revert(cmd); return; }
        if (Suspended) return;
        // The 15-second answer must not wait behind anything.
        if (approved is ResolveDisplay or ConfirmDisplaySizeMode or RevertDisplaySizeMode) { await Urgent(approved); return; }
        var (lane, slot) = approved switch
        {
            Write w => (w.DeviceId, WriteQueue.SlotOf(w.Change)),
            RetryRead r => (r.DeviceId, $"retry:{r.Capability}:{r.Code}"),
            RestoreIgnoredDevices restore => (WriteQueue.Everything, WriteQueue.SlotOf(restore)),
            IgnoreUnmatchedDevices ignore => (WriteQueue.Everything, WriteQueue.SlotOf(ignore)),
            SetColorway c => (c.DeviceId, "colorway"),
            _ => (WriteQueue.Everything, approved.ToString())
        };
        Post(lane, slot, () => Execute(approved));
    }

    async Task Urgent(HubCommand cmd)
    {
        try
        {
            var reply = await hub.ExecuteAsync(cmd);
            if (closed) return;
            state = reply.State;
            Report(cmd, reply);
        }
        catch (ObjectDisposedException) { return; }
        Refresh(settled: WriteQueue.Everything);
    }

    /// <summary>
    /// Questions before a command. Everyday looks pass straight through and can be undone afterwards. Cooling, displays, monitor
    /// speakers, key maps and handles always ask. Null means the user declined.
    /// </summary>
    async Task<HubCommand?> Approve(HubCommand cmd)
    {
        if (cmd is Write { Change: { } look } soft && Appearance.Direct(look)) return soft with { Change = Appearance.Approve(look) };
        if (cmd is EditGameRule { SceneId: "performance" or "balanced" or "quiet" } rule &&
            !await Confirm(Loc.AllowGamePowerAndCoolingRules.Text, Loc.WhenIsInTheForegroundThePower.Format(rule.ProcessName), Loc.SaveRule.Text)) return null;
        if (cmd is Write { Change: MatrixEdit { Confirmed: false } edit } matrix)
            return await Confirm(Loc.ChangeOnboardKeyboardProfile.Text, ConsoleLabels.Edit(edit, Cap<KeyboardMatrix>(matrix.DeviceId)) + Loc.SettingsWillBeVerifiedAfterWriting.Text, Loc.Apply.Text)
                ? matrix with { Change = edit with { Confirmed = true } } : null;
        if (cmd is Write { Change: ControlScreen screen } && UiPolicy.RequiresApproval(screen.Action))
            return await Confirm(Loc.ConfirmDisplaySwitch.Text, Loc.ThisMayInterruptYourDisplayOrRemote.Text, Loc.Continue.Text) ? cmd : null;
        if (!Unified) return cmd;
        switch (cmd)
        {
            case TakeOverLighting:
                return await Confirm(Loc.TakeOverBoardAndRAMLighting.Text, Loc.OnlyLEDKeeper2ExeInThisSessionWill.Text, Loc.CloseAndTakeOver.Text) ? new TakeOverLighting(true) : null;
            case Write { Change: SetIndicators lights } receiver:
                return await Confirm(Loc.ReceiverLEDs.Text, Loc.LeftToRightValuesWillBeRead.Format(LedName(lights.Left), LedName(lights.Middle), LedName(lights.Right)), Loc.Apply.Text)
                    ? receiver with { Change = lights with { Confirmed = true } } : null;
            case Write { Change: SetOnboard setting } keyboard:
                if (setting.Field == OnboardField.Actuation && Cap<RapidTrigger>(keyboard.DeviceId)?.Settings.Default is { } travel &&
                    (setting.Value / 100m <= travel.TopDeadZone || setting.Value / 100m > 3.5m - travel.BottomDeadZone))
                {
                    Notify(Loc.ActuationMustBeAboveMmAndAt.Format($"{travel.TopDeadZone:F2}", $"{3.5m - travel.BottomDeadZone:F2}"));
                    return null;
                }
                return await Confirm(Loc.ChangeActiveOnboardProfile.Text, Loc.Onboard(setting) + Loc.ValuesWillBeReadBack.Text, Loc.Apply.Text) ? keyboard with { Change = setting with { Confirmed = true } } : null;
            case Write { DeviceId: "board", Change: SetDuty { Index: 1 } pump } water:
                return await Confirm(Loc.ManualPumpControl.Text, Loc.SettingGivesUniHubControlOfThePump.Format(pump.Percent), Loc.TakeControl.Text)
                    ? water with { Change = pump with { PumpConfirmed = true } } : null;
            case Write { DeviceId: "board", Change: FollowTemperature { Index: 1 } curve } water:
                return await Confirm(Loc.TemperatureBasedPumpControl.Text, Loc.SourceMinimum40ControlMayNotRevert.Format(curve.Source), Loc.TakeControl.Text)
                    ? water with { Change = curve with { PumpConfirmed = true } } : null;
            case ApplyScene { SceneId: "performance" or "balanced" or "quiet" }:
                return await Confirm(Loc.LinkPowerAndCooling.Text, Loc.TheWindowsPowerPlanAndGPUPolicy.Text, Loc.ApplyScene.Text) ? cmd : null;
            case Write { Change: SetPowerPlan power }:
                return await Confirm(Loc.CommandsChangePowerPlan.Text, Loc.PowerPolicyMayAffectDualCCDScheduling.Text, Loc.SwitchTo.Text + PlanName(power.Mode)) ? cmd : null;
            case Write { Change: SetDisplaySizeMode mode }:
                return await Confirm(mode.Centered ? Loc.UseCenteredGameSize.Text : Loc.RestoreFullSize.Text, Loc.TheScreenWillBrieflyGoBlackAnd.Text, Loc.Switch.Text) ? cmd : null;
            case Write { Change: SetLayout or SetHdr or SetVcp { Code: 96 } }:
            case ApplyScene { SceneId: "cinema" }:
            case RevertScene when state.ActiveScene == "cinema":
                return await Confirm(Loc.ConfirmDisplaySwitch.Text, Loc.ThisMayInterruptYourDisplayOrRemote.Text, Loc.Continue.Text) ? cmd : null;
            default: return cmd;
        }
    }

    async Task<Reply> Execute(HubCommand cmd, bool undoing = false)
    {
        var write = cmd as Write;
        Reply Failed(Outcome outcome) => new(outcome, state, write == null ? [] : [write]);
        var before = write == null ? null : state.Devices.GetValueOrDefault(write.DeviceId);
        if (write?.Change is SetPointerButton button && UiPolicy.Binding(before?.Find<PointerPro>(), button.Value.Button, button.Value.Shift) == null)
        {
            Notify(Loc.UnreadButton.Text);
            epoch++;
            return Failed(Outcome.Locked);
        }
        if (write?.Change is PatchEndpoint { MakeDefault: true } route && UiPolicy.ProtectedOutput(before?.Find<AudioRouting>()?.Endpoints.GetValueOrDefault(route.EndpointId)))
        {
            toasts.Show(Loc.ProtectedAudio.Text, Loc.SoundSettings, SoundSettings, key: "protected");
            epoch++;
            return Failed(Outcome.Locked);
        }
        Reply reply;
        try
        {
            reply = await hub.ExecuteAsync(cmd);
            if (closed) return Failed(Outcome.Disconnected);
            if (reply.Outcome == Outcome.ConfirmationRequired && write is { Change: PatchEndpoint p })
            {
                if (p.MakeDefault)
                {
                    state = reply.State;
                    toasts.Show(Loc.ProtectedAudio.Text, Loc.SoundSettings, SoundSettings, key: "protected");
                    epoch++;
                    return Failed(Outcome.Locked);
                }
                if (!await Confirm(Loc.MonitorVolumeAbove80.Text, Loc.CheckTheMonitorGainFirstTheSpeakers.Text, Loc.ConfirmAndContinue.Text))
                { state = reply.State; epoch++; return Failed(Outcome.Unapproved); }
                reply = await hub.ExecuteAsync(write with { Change = p with { ConfirmLoud = true } });
                if (closed) return Failed(Outcome.Disconnected);
            }
        }
        catch (ObjectDisposedException) { return Failed(Outcome.Disconnected); }
        catch (Exception e)
        {
            Notify(Loc.ActionFailedRetry.Text + e.Message, fault: true);
            epoch++;
            return Failed(Outcome.Disconnected);
        }
        state = reply.State;
        if (reply.Success && cmd is IgnoreUnmatchedDevices or RestoreIgnoredDevices)
        {
            epoch++;
            Refresh(settled: WriteQueue.Everything);
        }
        if (reply.Success && write is { Change: ApplyTrigger }) drafts.Remove(write.DeviceId);
        if (cmd is ApplyScene or RevertScene)
        {
            var skipped = Skipped(reply);
            sceneReport = reply.Success ? (cmd is ApplyScene ? Loc.Activated.Text : Loc.Exited.Text) + Loc.AllApplied.Text : $"{OutcomeName(reply.Outcome)}  {skipped}";
            epoch++;
        }
        if (!undoing) Report(cmd, reply, before);
        else if (reply.Outcome == Outcome.ReadbackMismatch) Report(cmd, reply);
        else if (!reply.Success) epoch++;
        if (write != null) ResyncIfEmpty(write.DeviceId);
        return reply;
    }

    string Skipped(Reply reply) => string.Join("、", reply.Skipped.Select(s => (state.Devices.TryGetValue(s.DeviceId, out var target) ? ShortName(target) : Loc.OfflineDevice.Text) + " / " + CapName(s.Change.Id)));

    void Report(HubCommand cmd, Reply reply, Device? before = null)
    {
        var write = cmd as Write;
        var key = cmd is RetryRead retry ? $"retry:{retry.DeviceId}:{retry.Capability}:{retry.Code}" : write == null ? "command" : $"{write.DeviceId}:{WriteQueue.SlotOf(write.Change)}";
        if (reply.Success)
        {
            toasts.Dismiss(key);
            if (cmd is RetryRead read) { toasts.Dismiss(FaultSource.Of(read)); Notify(reply.Message ?? Loc.Refreshed.Text); return; }
            if (cmd is IgnoreUnmatchedDevices && reply.AddedIgnoredIds is { IsDefaultOrEmpty: false } addedIds)
            {
                string Notice() => Loc.IgnoredCount.Format(addedIds.Length);
                toasts.Show(Notice(), Loc.Undo, () => Send(new RestoreIgnoredDevices(addedIds)),
                    key: "ignored", seconds: 6, messageForLanguage: Notice);
                return;
            }
            if (cmd is ExportHardwareReport) { toasts.Show(reply.Message ?? Loc.Exported.Text, key: "export", seconds: 10); return; }
            if (write != null && before != null && Appearance.Direct(write.Change) && undo.Record(before, write.Change, DateTimeOffset.UtcNow) is { } entry)
                toasts.Show(Loc.Applied.Text + Describe(write.Change), Loc.Undo, () => TakeBack(entry), key: "look");
            else if (write != null && Appearance.Direct(write.Change)) toasts.Show(Loc.Applied.Text + Describe(write.Change), key: "look");
            else if (reply.Message is { Length: > 0 } message) Notify(message);
            return;
        }
        epoch++;
        if (reply.Outcome == Outcome.ReadbackMismatch && write != null)
        {
            var captured = reply.State.Devices.GetValueOrDefault(write.DeviceId);
            string Mismatch()
            {
                var (target, actual) = ConsoleLabels.Readback(captured, write.Change);
                var name = CapName(write.Change.Id) + Loc.ReadbackMismatch.Text;
                var text = Loc.TargetActual.Format(name, target ?? Describe(write.Change), actual ?? Loc.Unknown.Text);
                if (actual == null && reply.Message is { Length: > 0 } detail) text += "  ·  " + Loc.Reported(detail);
                return Unified ? text : text + Loc.ResetsOnSandboxRestart.Text;
            }
            var source = FaultSource.Of(write);
            toasts.Show(Mismatch(), Unified ? Loc.ReadAgain : null, () => Send(new RetryRead(write.DeviceId, write.Change.Id, source.Code)),
                fault: true, key: key, messageForLanguage: Mismatch, source: source);
            return;
        }
        var skipped = Skipped(reply);
        var reason = reply.Message ?? $"{OutcomeName(reply.Outcome)}  ·  " + (skipped == "" ? Loc.ChangeNotApplied.Text : Loc.Skipped.Format(skipped));
        if (reply.Outcome is Outcome.RateLimited or Outcome.Disconnected or Outcome.Partial && cmd is not RetryRead)
            toasts.Show(reason, Loc.Retry, () => Send(cmd), fault: true, key: key, source: write == null ? null : FaultSource.Of(write));
        else toasts.Show(reason, fault: reply.Outcome is Outcome.Locked or Outcome.Partial or Outcome.ReadbackMismatch,
            key: key, source: write == null ? null : FaultSource.Of(write));
    }

    void TakeBack(UndoLedger.Entry entry)
    {
        Post(WriteQueue.Everything, "take-back", async () =>
        {
            if (!ReferenceEquals(undo.Current, entry)) { Notify(Loc.UndoChanged.Text); return; }
            var result = await undo.Restore(entry, step => Execute(step, undoing: true));
            if (closed) return;
            lampPreview.Clear();
            lightReport = result.Complete ? "" : result.Message;
            epoch++;
            var pending = undo.Current;
            toasts.Show(result.Message, result.Pending > 0 ? Loc.Retry : null, pending == null ? null : () => TakeBack(pending),
                fault: !result.Complete, key: "look", messageForLanguage: () => result.Message);
        });
    }
}
