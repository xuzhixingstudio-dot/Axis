using System.Collections.Immutable;
using System.Text.Json;
using System.Text.RegularExpressions;
using UniHub.Core.Protocols;
using UniHub.Shared;

namespace UniHub.Core.Firmware;

public sealed class FirmwareUpdateCoordinator(FirmwareCatalog catalog, IHubIpcClient hub,
    Func<Device, HardwareFingerprint?>? identify = null, IFirmwareDownloader? downloader = null) : IFirmwareCenter
{
    private readonly SemaphoreSlim gate = new(1);
    public FirmwareSessionState Session { get; private set; } = new();

    // A damaged or missing optional catalog must never disable manual handle release.
    public static FirmwareUpdateCoordinator? TryCreate(IHubIpcClient client, Func<Device, HardwareFingerprint?> identify,
        IFirmwareDownloader? downloader = null, bool simulate = false)
    {
        try
        {
            var catalog = FirmwareCatalog.Load();
            return new(simulate ? catalog.WithSimulatedDownloads() : catalog, client, identify, downloader);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        { return null; }
    }

    public ImmutableArray<FirmwareEntry> Entries(HubSnapshot snapshot) =>
        [.. snapshot.Devices.Values.Where(d => d.Connected && d.Category != DeviceCategory.Session)
            .OrderBy(d => d.Category).ThenBy(d => d.Id, StringComparer.Ordinal).Select(Describe)];

    private FirmwareEntry Describe(Device device)
    {
        // The live projection drops writable thermal slots as soon as the handle is released.
        var returned = Session is { SafeToUpdate: true, Baseline.ThermalRequired: true } &&
            Session.UpdatingDeviceId == device.Id && Session.Baseline.DeviceName == device.Model &&
            device.Handle == HandleState.Released;
        var thermal = returned || device.Find<FanCurve>() != null || device.Find<GpuPowerLimit>() != null;
        var released = device.Handle != HandleState.Acquired;
        return new(device.Id, device.Model, Version(device), catalog.Match(device, identify?.Invoke(device)),
            released, thermal, returned);
    }

    private static string? Version(Device device)
    {
        if (device.Capabilities.GetValueOrDefault(CapabilityId.FirmwareHealth) is
            { Health: Health.Healthy, Value: FirmwareHealth firmware } && !string.IsNullOrWhiteSpace(firmware.Version))
            return firmware.Version.Trim();
        if (device.Find<Telemetry>() is not { } telemetry ||
            device.Category is not (DeviceCategory.Gpu or DeviceCategory.System)) return null;
        // The BIOS metric also carries a release date. A date on its own is not a version.
        var key = device.Category == DeviceCategory.Gpu ? "VBIOS" : "BIOS";
        var status = telemetry.Metrics.FirstOrDefault(m => key.Equals(m.Key, StringComparison.OrdinalIgnoreCase))?.Status;
        foreach (var field in telemetry.Source.Split('·').Prepend(status))
        {
            if (field == null) continue;
            var match = Regex.Match(field.Trim(), $@"\A{key}\s+([^\s]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (match.Success) return match.Groups[1].Value;
        }
        return null;
    }

    private FirmwareEntry Available(string id, HubSnapshot snapshot)
    {
        if (snapshot.Devices.GetValueOrDefault(id) is not { Connected: true, Handle: HandleState.Acquired } device ||
            device.Id != id || device.Category == DeviceCategory.Session || snapshot.GlobalMaintenance ||
            snapshot.MaintenanceVendors.Contains(device.VendorKey) || snapshot.DisplayConfirmationDeadline != null)
            throw new InvalidOperationException("Device unavailable or already under maintenance.");
        var entry = Describe(device);
        if (entry.Channel == null) throw new InvalidOperationException("No verified channel.");
        return entry;
    }

    public async Task<Uri> PrepareUpdate(string deviceId, HubSnapshot snapshot)
    {
        if (!await gate.WaitAsync(0)) throw new InvalidOperationException("Firmware operation in progress.");
        try
        {
            return await ReleaseAsync(deviceId, snapshot);
        }
        finally { gate.Release(); }
    }

    public async Task<FirmwareDownloadResult> PrepareAndDownloadAsync(string deviceId, HubSnapshot snapshot,
        IProgress<FirmwareDownloadProgress> progress, CancellationToken cancellationToken)
    {
        if (!await gate.WaitAsync(0)) throw new InvalidOperationException("Firmware operation in progress.");
        try
        {
            if (downloader == null || Available(deviceId, snapshot).Channel?.DirectDownload is not { } tool)
                throw new InvalidOperationException("No verified download channel.");
            cancellationToken.ThrowIfCancellationRequested();
            progress.Report(new(FirmwareDownloadPhase.Releasing));
            // Once started, release must run to a confirmed state even if the user cancels.
            await ReleaseAsync(deviceId, snapshot);
            var result = await downloader.DownloadAsync(tool, progress, cancellationToken);
            Session = Session with { Download = result };
            return result;
        }
        finally { gate.Release(); }
    }

    public async Task<bool> OpenDownloadAsync(string deviceId, bool launch)
    {
        if (!await gate.WaitAsync(0)) return false;
        try
        {
            if (downloader == null || Session.UpdatingDeviceId != deviceId || !Session.SafeToUpdate ||
                Session.Baseline is not { Channel.DirectDownload: { } tool } baseline ||
                Session.Download is not { Success: true } result ||
                launch && (!tool.CanLaunch || result.VerifiedSigner == null)) return false;
            var snapshot = await hub.PullAsync();
            if (snapshot.Devices.GetValueOrDefault(deviceId) is not { Connected: true, Handle: HandleState.Released } device ||
                device.Model != baseline.DeviceName || Describe(device).Channel != baseline.Channel) return false;
            return await downloader.OpenAsync(tool, result, launch);
        }
        finally { gate.Release(); }
    }

    private async Task<Uri> ReleaseAsync(string deviceId, HubSnapshot snapshot)
    {
        if (Session.UpdatingDeviceId != null) throw new InvalidOperationException("Finish the active session first.");
        var selected = Available(deviceId, snapshot);
        var fresh = await hub.PullAsync();
        var baseline = Available(deviceId, fresh);
        if (selected.DeviceName != baseline.DeviceName || selected.Channel != baseline.Channel)
            throw new InvalidOperationException("Device changed. Select it again.");

        // Restore before releasing: writes are locked after release. SetReleased itself also restores
        // any leases owned by the unified client under the same IPC gate, including GPU power.
        var device = fresh.Devices[deviceId];
        if (baseline.ThermalRequired && device.Capabilities.Values.Any(s =>
            (s.Value is FanCurve or GpuPowerLimit) && s.Access == Access.ReadWrite))
        {
            var restored = await hub.ExecuteAsync(new Write(deviceId, new RestoreAuto()));
            if (!restored.Success) throw new InvalidOperationException("Automatic cooling not confirmed.");
        }
        else if (device.Find<FanCurve>() is { } fans && (fans.TemperatureTarget != null ||
            fans.Channels.Any(c => c.FollowsTemperature || c.TargetPercent != null)) ||
            device.Find<GpuPowerLimit>() is { DefaultWatts: int normal } power && power.Watts != normal)
            throw new InvalidOperationException("Cannot restore an active read-only override.");

        // SetMaintenance is vendor-wide. Use the device-scoped equivalent so siblings stay online.
        var reply = await hub.ExecuteAsync(new SetReleased(deviceId, true));
        if (!reply.Success) throw new InvalidOperationException("Release refused.");
        Session = new(baseline, deviceId);
        if (reply.State.Devices.GetValueOrDefault(deviceId) is not { Handle: HandleState.Released, Connected: true } paused ||
            paused.Model != baseline.DeviceName || Describe(paused).Channel != baseline.Channel)
            throw new InvalidOperationException("Release not confirmed.");
        Session = Session with { SafeToUpdate = true };
        return baseline.Channel!.Url;
    }

    public async Task<FirmwareSessionState> CompleteAndVerify(string deviceId, HubSnapshot newSnapshot)
    {
        if (!await gate.WaitAsync(0)) throw new InvalidOperationException("Firmware operation in progress.");
        try
        {
            if (Session.UpdatingDeviceId != deviceId || Session.Baseline is not { } before)
                throw new InvalidOperationException("No matching update session.");
            Session = Session with { SafeToUpdate = false };
            if (newSnapshot.Devices.GetValueOrDefault(deviceId) is { } current &&
                (current.Model != before.DeviceName || current.Handle == HandleState.Maintenance ||
                 Describe(current).Channel != before.Channel))
                throw new InvalidOperationException("Device changed or another maintenance scope is active.");

            var reply = await hub.ExecuteAsync(new SetReleased(deviceId, false));
            if (!reply.Success) throw new InvalidOperationException("Reacquiring the device failed.");
            // A paused snapshot may still contain the cached baseline. Compare only the subsequent pull.
            var pulled = await hub.PullAsync();
            var after = pulled.Devices.GetValueOrDefault(deviceId);
            if (after != null && after.Handle != HandleState.Acquired)
                throw new InvalidOperationException("Reacquiring the device was not confirmed.");
            var version = after is { Connected: true } && after.Model == before.DeviceName &&
                Describe(after).Channel == before.Channel ? Version(after) : null;
            var result = before.Version == null || version == null ? FirmwareVerification.Pending :
                before.Version == version ? FirmwareVerification.Unchanged : FirmwareVerification.Updated;
            return Session = new(before, CurrentVersion: version, Verification: result);
        }
        finally { gate.Release(); }
    }
}
