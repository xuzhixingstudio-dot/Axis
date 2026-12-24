using UniHub.Shared;

namespace UniHub.Core.Setup;

// Host supplies the installed-system boundary. The helper accepts fixed operations,
// never a caller-provided command line. Revalidate the installer before elevation.
public interface IBoardSetupPlatform
{
    bool IsPortable { get; }
    DaemonServiceState ServiceState { get; }
    Task<BoardSetupPhase> InstallAsync(FirmwareDownloadResult verified, CancellationToken cancellationToken);
    Task<BoardSetupPhase> EnableServiceAsync(CancellationToken cancellationToken);
}
