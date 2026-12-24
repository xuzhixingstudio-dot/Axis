using System.Collections.Immutable;

namespace UniHub.Shared;

public enum BoardBenefit { None, Likely, Confirmed }

// Report the two independent gains even when only one device can benefit.
// Reading keys and reason codes are stable identifiers, localized by the UI.
public sealed record BoardBenefitReport(
    BoardBenefit Cpu, ImmutableArray<string> CpuReadings, string CpuReasonCode,
    BoardBenefit Board, ImmutableArray<string> BoardReadings, string BoardReasonCode);

public interface IBoardBenefitSource
{
    Task<BoardBenefitReport> AssessAsync(CancellationToken cancellationToken);
}

public enum BoardSetupPhase
{
    NoBenefit, Offer, Downloading, ReadyToInstall, Installing, Starting,
    Running, NoReadings, RestartRequired, Untrusted, Cancelled, Failed
}

public sealed record BoardSetupStatus(BoardSetupPhase Phase, BoardBenefit Benefit,
    BoardBenefitReport BenefitReport, bool ServiceCanEnable, bool ServiceInstalled, bool IsPortable,
    string? ErrorCode = null, FirmwareDownloadProgress? Progress = null, string? Detail = null);

public interface IBoardSetup
{
    BoardSetupStatus Status { get; }
    Task<BoardSetupStatus> PrepareAsync(IProgress<BoardSetupStatus>? progress, CancellationToken cancellationToken);
    Task<BoardSetupStatus> InstallAsync(CancellationToken cancellationToken);
    Task<BoardSetupStatus> EnableServiceAsync(CancellationToken cancellationToken);
    Task<BoardSetupStatus> RefreshAsync(CancellationToken cancellationToken);
    void OpenOfficialSite();
    void OpenInstalledApps();
}
