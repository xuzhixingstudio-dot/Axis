namespace UniHub.Shared;

public enum UpdateCheckState { Disabled, Idle, Checking, UpToDate, UpdateAvailable, Failed }

public sealed record UpdateCheckStatus(UpdateCheckState State, string CurrentVersion,
    string? LatestVersion, string? ReleaseUrl, DateTimeOffset? CheckedAtUtc, string? ErrorCode);

public interface IUpdateChecker
{
    UpdateCheckStatus Status { get; }
    bool AutoCheckEnabled { get; }
    void SetAutoCheck(bool enabled);
    Task<UpdateCheckStatus> CheckNowAsync(CancellationToken cancellationToken);
    void OpenReleasesPage();
    event EventHandler? Changed;
}
