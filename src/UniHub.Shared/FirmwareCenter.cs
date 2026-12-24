using System.Collections.Immutable;

namespace UniHub.Shared;

public enum FirmwareChannelKind { WebUpdater, OfficialTool, BiosFlash, SupportPage }
public enum FirmwareVerification { Pending, Updated, Unchanged }

public sealed record FirmwareChannel(string Id, FirmwareChannelKind Kind, Uri Url,
    string TitleZh, string TitleEn, string StepsZh, string StepsEn, FirmwareDirectDownload? DirectDownload = null);

public sealed record FirmwareDirectDownload(string Url, IReadOnlyList<string> AllowedHosts, string FileName,
    string Kind, IReadOnlyList<string>? ExpectedSigners = null, long MaxBytes = 1L << 30, string? ExpectedSha256 = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool CanLaunch => Kind is "exe" or "msi";
}

public enum FirmwareDownloadPhase { Idle, Releasing, Connecting, Downloading, Verifying, Ready, Cancelled, Failed }
public sealed record FirmwareDownloadProgress(FirmwareDownloadPhase Phase, long ReceivedBytes = 0,
    long? TotalBytes = null, double BytesPerSecond = 0, string? Message = null);

public sealed record FirmwareDownloadResult(bool Success, string? LocalPath = null, bool ReusedExisting = false,
    string? VerifiedSigner = null, string? ErrorCode = null, string? ErrorMessage = null, bool ShouldFallbackToWeb = false)
{
    // Bind an explicit user action to the exact bytes that produced the ready state.
    public string? VerifiedSha256 { get; init; }
}

public sealed record FirmwareEntry(string DeviceId, string DeviceName, string? Version, FirmwareChannel? Channel,
    bool HandleReleased, bool ThermalRequired, bool ThermalReturned);

public sealed record FirmwareSessionState(FirmwareEntry? Baseline = null, string? UpdatingDeviceId = null,
    bool SafeToUpdate = false, string? CurrentVersion = null,
    FirmwareVerification Verification = FirmwareVerification.Pending, FirmwareDownloadResult? Download = null);

// Implemented in Core, supplied to the interactive window by the host. No firmware command crosses IPC.
public interface IFirmwareCenter
{
    FirmwareSessionState Session { get; }
    ImmutableArray<FirmwareEntry> Entries(HubSnapshot snapshot);
    Task<Uri> PrepareUpdate(string deviceId, HubSnapshot snapshot);
    Task<FirmwareDownloadResult> PrepareAndDownloadAsync(string deviceId, HubSnapshot snapshot,
        IProgress<FirmwareDownloadProgress> progress, CancellationToken cancellationToken);
    Task<bool> OpenDownloadAsync(string deviceId, bool launch);
    Task<FirmwareSessionState> CompleteAndVerify(string deviceId, HubSnapshot newSnapshot);
}
