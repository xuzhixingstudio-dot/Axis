using System.Collections.Immutable;

namespace UniHub.Shared;

// Only these two operations may be considered. Consent never changes a device's Tier.
public enum ExperimentalOperation { LogitechDpi, LogitechPollingRate }

// Match the entire fingerprint. VID/PID alone cannot identify a physical device.
public sealed record ExperimentalDeviceFingerprint(ushort VendorId, ushort ProductId,
    string DeviceIdentityHash, string FirmwareVersion, string AppVersion);

public sealed record ExperimentalConsentRecord(string DeviceId, ExperimentalDeviceFingerprint Fingerprint,
    ImmutableArray<ExperimentalOperation> Operations, DateTimeOffset GrantedAtUtc);

// A 15-second keep/revert window. Summaries are display text, never write payloads.
public sealed record ExperimentalPendingConfirm(string DeviceId, ExperimentalOperation Operation,
    string PreviousSummary, string AppliedSummary, DateTimeOffset DeadlineUtc);

// Informational only on startup. Recovery requires an explicit user command.
public sealed record ExperimentalRecoveryNotice(string DeviceId, string DeviceName,
    ExperimentalOperation Operation, string PreviousSummary, string AppliedSummary);

public sealed record ExperimentalDeviceState(string DeviceId, bool Eligible, bool Consented,
    bool BlockedByConflict, bool BlockedByFaultLock, bool RequiresReconsent, string? ReconsentReason,
    ImmutableArray<ExperimentalOperation> AllowedOperations, ExperimentalPendingConfirm? PendingConfirm,
    ExperimentalRecoveryNotice? RecoveryNotice, string? NoticeCode);

// The owner verifies identity and stamps the grant time. No command is registered on the v1 pipes.
public sealed record GrantExperimentalConsent(string DeviceId, ExperimentalDeviceFingerprint Fingerprint,
    ImmutableArray<ExperimentalOperation> Operations) : HubCommand;
public sealed record RevokeExperimentalConsent(string DeviceId) : HubCommand;
public sealed record ConfirmExperimentalChange(string DeviceId, ExperimentalOperation Operation,
    DateTimeOffset DeadlineUtc) : HubCommand;
public sealed record RevertExperimentalChange(string DeviceId, ExperimentalOperation Operation,
    DateTimeOffset DeadlineUtc) : HubCommand;
public sealed record RecoverExperimentalChange(string DeviceId, ExperimentalOperation Operation) : HubCommand;
public sealed record DismissExperimentalRecovery(string DeviceId, ExperimentalOperation Operation) : HubCommand;
