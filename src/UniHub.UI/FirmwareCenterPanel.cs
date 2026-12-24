namespace UniHub.UI;

public sealed partial class MainWindow
{
    readonly IFirmwareCenter? firmwareCenter;

    CancellationTokenSource? downloadCancellation;
    string? downloadingDevice;
    FirmwareDownloadProgress downloadProgress = new(FirmwareDownloadPhase.Idle);

    void OpenFirmwareCenter()
    {
        if (firmwareCenter == null || daemon) { Maintenance(); return; }
        Navigate("firmware");
        scroll.ChangeView(null, 0, null, true);
    }

    Element FirmwareCenterPanel(IFirmwareCenter center)
    {
        var open = page == "firmware";
        var toggle = open ? Btn(Loc.Collapse.Text, () => Navigate("safety")) : Btn(Loc.Open.Text, OpenFirmwareCenter);
        var panel = V(10, Pair(Heading(Loc.UpdateCenter.Text), H(8, Btn(Loc.UpdateManual.Text, Maintenance), toggle)));
        if (!open) return Box(panel);
        panel.Children.Add(Wrap(Loc.UpdateSafety.Text, FBody, Slate));
        panel.Children.Add(Wrap(Loc.FirmwareScope.Text, FSmall, Slate));
        if (!Unified) panel.Children.Add(Wrap(Loc.UpdateSimulation.Text, FSmall, Amber));

        var session = center.Session;
        var entries = center.Entries(state);
        if (session.Baseline is { } before)
        {
            var status = V(8, T(Loc.UpdateDevice(before.DeviceName), FBody, Ink, true));
            if (session.UpdatingDeviceId is { } id)
            {
                var released = session.SafeToUpdate && state.Devices.GetValueOrDefault(id)?.Handle == HandleState.Released;
                var detail = Loc.UpdateRelease.Text + (before.ThermalRequired ? " · " + Loc.UpdateAuto.Text : "");
                status.Children.Add(StatusLine(released ? detail : Loc.UpdateCheck.Text, released ? Mint : Amber));
                if (downloadingDevice == null && (session.Download == null || !released ||
                    !entries.Any(e => e.DeviceId == id && e.Channel == before.Channel)))
                    status.Children.Add(Btn(Loc.UpdateResume.Text, () => RunFirmware(center, before, true), P.Accent, P.OnAccent));
            }
            else
            {
                var result = session.Verification switch
                {
                    FirmwareVerification.Updated => Loc.UpdateChanged,
                    FirmwareVerification.Unchanged => Loc.UpdateSame,
                    _ => Loc.UpdatePending
                };
                status.Children.Add(Pair(Num($"{before.Version ?? Loc.Pending.Text} → {session.CurrentVersion ?? Loc.Pending.Text}", FBody),
                    StatusLine(result.Text, session.Verification == FirmwareVerification.Pending ? Amber : Mint)));
            }
            panel.Children.Add(Inner(status));
        }

        foreach (var entry in entries)
        {
            var model = Wrap(Loc.UpdateDevice(entry.DeviceName), FBody, Ink);
            model.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            var source = state.Devices.GetValueOrDefault(entry.DeviceId);
            var missing = source != null && UiPolicy.SleepingPointer(source) ? Loc.WakeMouseToRead : Loc.CheckVersion;
            var device = V(5, model, entry.Version is { } version ? Num(version, FBody) : Wrap(missing.Text, FSmall, Slate));
            if (source?.Find<PointerPro>()?.ReceiverFirmware is { Length: > 0 } receiver)
                device.Children.Add(T($"{Loc.ReceiverFirmware.Text} · {receiver}", FSmall, Slate));
            Element row;
            if (entry.Channel is { } channel)
            {
                var label = channel.Kind switch
                {
                    FirmwareChannelKind.WebUpdater => Loc.UpdateWeb,
                    FirmwareChannelKind.OfficialTool => Loc.UpdateTool,
                    FirmwareChannelKind.BiosFlash => Loc.UpdateBios,
                    _ => Loc.UpdateSupport
                };
                var details = V(5, Pair(Wrap(Loc.UpdateTitle(channel), FBody, Ink), Tag(label.Text)),
                    Wrap(Loc.UpdateSteps(channel), FSmall, Slate));
                if (channel.DirectDownload is { } tool)
                {
                    row = V(10, Columns(22, (1, device), (3, details)), ToolActions(center, entry, tool));
                    panel.Children.Add(Inner(row, 14));
                    continue;
                }
                var release = Btn(Unified ? Loc.UpdateStart.Text : Loc.UpdatePractice.Text, () => RunFirmware(center, entry, false),
                    P.Accent, P.OnAccent, enabled: downloadingDevice == null && session.UpdatingDeviceId == null && !entry.HandleReleased &&
                        state.DisplayConfirmationDeadline == null);
                row = Columns(22, (1, device), (3, details), (0, release));
            }
            else row = Pair(device, Wrap(Loc.UpdateMissing.Text, FSmall, Slate));
            panel.Children.Add(Inner(row, 14));
        }
        return Box(panel);
    }

    Element ToolActions(IFirmwareCenter center, FirmwareEntry entry, FirmwareDirectDownload tool)
    {
        if (downloadingDevice == entry.DeviceId)
        {
            var bar = new ProgressBar { Height = 4, Foreground = B(Pine), Background = B(Line), Maximum = 1 };
            var status = Num("", FSmall);
            binder.Bind(() => downloadProgress, value =>
            {
                status.Text = Loc.DownloadStatus(value);
                bar.IsIndeterminate = value.TotalBytes is not > 0;
                bar.Value = value.TotalBytes is > 0 ? Math.Clamp((double)value.ReceivedBytes / value.TotalBytes.Value, 0, 1) : 0;
            });
            return Columns(16, (1, V(6, status, bar)), (0, Btn(Loc.ToolCancel.Text, () => downloadCancellation?.Cancel())));
        }

        var session = center.Session;
        if (session.SafeToUpdate && session.UpdatingDeviceId == entry.DeviceId && session.Baseline?.Channel == entry.Channel &&
            session.Download is { } result && state.Devices[entry.DeviceId].Handle == HandleState.Released)
        {
            var actions = H(8);
            var content = V(8);
            if (result.Success)
            {
                var badge = result.VerifiedSigner is { } signer
                    ? StatusLine(Loc.SignerBadge(signer, Unified), Mint)
                    : StatusLine(Loc.ToolArchive.Text, Amber);
                content.Children.Add(H(12, badge, Num(tool.FileName, FSmall)));
                if (result.ReusedExisting) content.Children.Add(T(Loc.ToolReused.Text, FSmall, Slate));
                if (tool.CanLaunch && result.VerifiedSigner != null)
                    actions.Children.Add(Btn(Loc.ToolLaunch.Text, () => OpenTool(center, entry, true), P.Accent, P.OnAccent, enabled: Unified));
                actions.Children.Add(Btn(Loc.ToolFolder.Text, () => OpenTool(center, entry, false), enabled: Unified));
            }
            else content.Children.Add(Wrap(Loc.DownloadError(result.ErrorCode), FSmall, Amber));
            if (result.ShouldFallbackToWeb || result.Success)
                actions.Children.Add(Btn((result.Success ? Loc.ToolPage : Loc.ToolFallback).Text,
                    () => OpenToolPage(center, entry), enabled: Unified));
            actions.Children.Add(Btn((result.Success ? Loc.ToolRead : Loc.UpdateResume).Text, () => RunFirmware(center, entry, true)));
            content.Children.Add(actions);
            return content;
        }
        var available = session.UpdatingDeviceId == null && downloadingDevice == null && !entry.HandleReleased &&
            state.DisplayConfirmationDeadline == null;
        return H(8, Btn(Loc.ToolStart.Text, () => RunFirmware(center, entry, false, true), P.Accent, P.OnAccent, enabled: available),
            Btn(Loc.ToolPage.Text, () => RunFirmware(center, entry, false), enabled: available && Unified));
    }

    async void OpenToolPage(IFirmwareCenter center, FirmwareEntry entry)
    {
        if (closed || !Unified || queue.Busy || !center.Session.SafeToUpdate || center.Session.UpdatingDeviceId != entry.DeviceId ||
            center.Session.Baseline?.Channel is not { } channel || entry.Channel != channel ||
            state.Devices.GetValueOrDefault(entry.DeviceId)?.Handle != HandleState.Released) return;
        try { if (await Windows.System.Launcher.LaunchUriAsync(channel.Url)) return; }
        catch (Exception) { }
        if (!closed) Notify(Loc.UpdateLaunchFailed.Text, fault: true);
    }

    void OpenTool(IFirmwareCenter center, FirmwareEntry entry, bool launch)
    {
        if (closed || !Unified || queue.Busy) return;
        Post(WriteQueue.Everything, "firmware", async () =>
        {
            try { if (await center.OpenDownloadAsync(entry.DeviceId, launch)) return; }
            catch (Exception) { }
            if (!closed) Notify(Loc.ToolOpenFailed.Text, fault: true);
        });
    }

    async Task DownloadTool(IFirmwareCenter center, string id, HubSnapshot selection)
    {
        using var cancellation = new CancellationTokenSource();
        downloadCancellation = cancellation;
        downloadingDevice = id;
        downloadProgress = new(FirmwareDownloadPhase.Releasing);
        Render();
        var progress = new Progress<FirmwareDownloadProgress>(value =>
        {
            if (closed || downloadCancellation != cancellation) return;
            downloadProgress = value;
            Refresh();
        });
        try
        {
            var result = await center.PrepareAndDownloadAsync(id, selection, progress, cancellation.Token);
            if (!closed && !result.Success) Notify(Loc.DownloadError(result.ErrorCode), fault: result.ErrorCode != "Cancelled", key: "firmware:" + id);
        }
        finally
        {
            downloadCancellation = null;
            downloadingDevice = null;
        }
    }

    async void RunFirmware(IFirmwareCenter center, FirmwareEntry entry, bool resume, bool download = false)
    {
        if (queue.Busy || closed || entry.Channel == null) return;
        switchPreview?.Pause();
        var label = resume ? Loc.UpdateResume.Text : download ? Loc.ToolStart.Text : Unified ? Loc.UpdateStart.Text : Loc.UpdatePractice.Text;
        var selection = state;
        var source = download && entry.Channel.DirectDownload is { } tool
            ? new Uri(tool.Url).Host + " · " + tool.FileName : entry.Channel.Url.Host;
        var detail = Loc.UpdateDevice(entry.DeviceName) + "\n" + (Unified ? source : Loc.UpdateSimulation.Text);
        if (!await Confirm(Loc.UpdateCenter.Text, detail, label) || closed || queue.Busy) return;
        Post(WriteQueue.Everything, "firmware", async () =>
        {
            var key = "firmware:" + entry.DeviceId;
            toasts.Dismiss(key);
            var failure = resume ? Loc.ReadingVersionFailed : Loc.ReleaseFailed;
            try
            {
                if (resume) await center.CompleteAndVerify(entry.DeviceId, state);
                else if (download) await DownloadTool(center, entry.DeviceId, selection);
                else
                {
                    var url = await center.PrepareUpdate(entry.DeviceId, selection);
                    failure = Loc.UpdateLaunchFailed;
                    if (!closed && Unified && !await Windows.System.Launcher.LaunchUriAsync(url))
                        Notify(failure.Text, fault: true, key: key);
                }
            }
            catch (OperationCanceledException) when (download) { if (!closed) Notify(Loc.DownloadError("Cancelled"), key: key); }
            catch (Exception)
            {
                if (download && center.Session is { SafeToUpdate: true, UpdatingDeviceId: var released } && released == entry.DeviceId)
                    failure = downloadProgress.Phase == FirmwareDownloadPhase.Verifying ? Loc.VerificationFailed : Loc.DownloadingFailed;
                if (!closed) Notify(failure.Text, fault: true, key: key);
            }
            finally
            {
                epoch++;
                try { if (!closed) state = await hub.PullAsync(); }
                catch (Exception) { if (!closed) Notify(Loc.ReadingVersionFailed.Text, fault: true, key: "firmware-read:" + entry.DeviceId); }
            }
        });
    }
}
