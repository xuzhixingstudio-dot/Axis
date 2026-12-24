using System.Collections.Immutable;

namespace UniHub.Shared;

public enum AppRunMode { LiveControl, LiveReadOnly, Mock }

public sealed record HardwareOwnershipState(bool Owned, bool PausedByOtherSession, bool Unavailable,
    bool MockIsolated, string? OwnerHint = null);

public sealed record SafeLeaveStep(string Name, bool Succeeded, string Detail);
public sealed record SafeLeaveResult(bool Allowed, string? BlockedReason, ImmutableArray<SafeLeaveStep> Steps,
    bool CanForceIgnore = false);

// A successful leave is terminal. Keep the same client on failure and retry before
// closing the window, switching mode or exiting from the tray.
public interface ISafeShutdownHubClient : IHubIpcClient
{
    Task<SafeLeaveResult> PrepareLeaveAsync(CancellationToken ct = default);
}
