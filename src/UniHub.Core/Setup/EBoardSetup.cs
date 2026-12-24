using System.Diagnostics;
using System.Security.Cryptography.X509Certificates;
using UniHub.Core.Firmware;
using UniHub.Shared;
using static UniHub.Shared.BoardSetupPhase;

namespace UniHub.Core.Setup;

internal static class SetupDownload
{
    private static readonly string[] Hosts = ["github.com", "release-assets.githubusercontent.com"];
    internal static readonly FirmwareCatalog.DownloadPolicy Policy = new(Hosts);
    internal static FirmwareDirectDownload Tool
    {
        get
        {
            var r = SetupRelease.Current;
            if (!r.Approved) throw new InvalidDataException();
            return new(r.Url, Array.AsReadOnly(Hosts), SetupRelease.FileName, "exe",
                [SetupRelease.Publisher], r.Size, r.Digest);
        }
    }

    internal static string DirectoryPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UniHub", "Setup", SetupRelease.Current.Version.ToString());
    internal static IFirmwareDownloader Create() => FirmwareDownloader.ForSetup(new Signature(), DirectoryPath, Policy);

    private sealed class Signature : IFirmwareSignatureVerifier
    {
        public X500DistinguishedName? Verify(string path)
        {
            using var file = File.OpenRead(path);
            return SetupRelease.Current.Verify(file);
        }
    }

    internal static bool Matches(FirmwareDownloadResult result) =>
        result.Success && result.VerifiedSigner == SetupRelease.Publisher &&
        SetupRelease.Current.Digest.Equals(result.VerifiedSha256, StringComparison.OrdinalIgnoreCase) &&
        ProtectedDeployment.AtLocation(result.LocalPath, DirectoryPath, SetupRelease.FileName);

    internal static byte[]? ReadVerified(FirmwareDownloadResult result)
    {
        Policy.ValidateDownload(Tool);
        if (!Matches(result)) return null;
        var file = new FileInfo(result.LocalPath!);
        ProtectedDeployment.CheckParents(file.Directory);
        ProtectedDeployment.RequirePlain(file);
        using var input = file.OpenRead();
        if (SetupRelease.Current.Verify(input) == null) return null;
        input.Position = 0;
        var bytes = new byte[SetupRelease.Current.Size];
        input.ReadExactly(bytes);
        return bytes;
    }
}

internal readonly record struct BoardObservation(DaemonServiceState Driver, bool Connected = false, bool Readings = false);

public sealed class BoardSetup : IBoardSetup
{
    private static readonly BoardBenefitReport Empty = new(BoardBenefit.None, [], "unknown", BoardBenefit.None, [], "unknown");
    private readonly IBoardBenefitSource? source;
    private readonly IBoardSetupPlatform platform;
    private readonly Func<BoardBenefitReport, bool, CancellationToken, Task<BoardObservation>> observe;
    private readonly Func<IFirmwareDownloader> downloader;
    private FirmwareDownloadResult? prepared;
    private volatile BoardSetupStatus status = new(NoBenefit, BoardBenefit.None, Empty, false, false, true);
    private int busy;

    public BoardSetupStatus Status => status;
    public DaemonServiceState ServiceState => platform.ServiceState;

    public static BoardSetup Create(IBoardBenefitSource? source, Func<CancellationToken, ValueTask<HubSnapshot>> pull)
    {
        var system = new WindowsBoardSetup(pull);
        return new(source, system, system.ObserveAsync, SetupDownload.Create);
    }

    internal BoardSetup(IBoardBenefitSource? source, IBoardSetupPlatform platform,
        Func<BoardBenefitReport, bool, CancellationToken, Task<BoardObservation>> observe, Func<IFirmwareDownloader> downloader)
    {
        this.source = source;
        this.platform = platform;
        this.observe = observe;
        this.downloader = downloader;
    }

    private BoardSetupStatus Set(BoardSetupPhase phase, string? error = null, FirmwareDownloadProgress? progress = null) =>
        status = status with { Phase = phase, ErrorCode = error, Progress = progress };

    // Serialize without queuing a second click behind an elevation prompt.
    private async Task<BoardSetupStatus> Execute(Func<Task<BoardSetupStatus>> action, CancellationToken token)
    {
        if (Interlocked.Exchange(ref busy, 1) != 0) return Status;
        try { return await Task.Run(action, token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return Set(Cancelled); }
        catch (InvalidDataException) { return Set(Untrusted, "Untrusted"); }
        catch (Exception) { return Set(Failed, "Unavailable"); }
        finally { Volatile.Write(ref busy, 0); }
    }

    public Task<BoardSetupStatus> RefreshAsync(CancellationToken token) => Execute(async () =>
    {
        BoardBenefitReport report;
        try { report = source == null ? Empty : await source.AssessAsync(token); }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            status = status with { BenefitReport = Empty, Benefit = BoardBenefit.None };
            await Inspect(false, false, token);
            return Set(Failed, "Assessment");
        }
        token.ThrowIfCancellationRequested();
        status = status with { BenefitReport = report, Benefit = (BoardBenefit)Math.Max((int)report.Cpu, (int)report.Board) };
        return await Inspect(false, false, token);
    }, token);

    private async Task<BoardSetupStatus> Inspect(bool installed, bool enabled, CancellationToken token)
    {
        var observation = await observe(status.BenefitReport, installed || enabled, token);
        var service = platform.ServiceState;
        var portable = platform.IsPortable;
        var driver = observation.Driver;
        status = status with
        {
            IsPortable = portable,
            ServiceInstalled = service is DaemonServiceState.Stopped or DaemonServiceState.Running,
            ServiceCanEnable = !portable && status.Benefit != BoardBenefit.None && driver == DaemonServiceState.Running &&
                service is DaemonServiceState.NotInstalled or DaemonServiceState.Stopped,
            Detail = driver.ToString()
        };
        if (status.Benefit == BoardBenefit.None) return Set(NoBenefit);
        if (enabled && service != DaemonServiceState.Running) return Set(Failed, "Service");
        if (driver == DaemonServiceState.Unknown) return Set(Untrusted, "Driver");
        if (driver == DaemonServiceState.Stopped) return Set(RestartRequired);
        if (driver == DaemonServiceState.NotInstalled)
        {
            if (installed) return Set(Failed, "Driver");
            return Set(prepared != null && !portable ? ReadyToInstall : Offer);
        }
        prepared = null;
        if (service is DaemonServiceState.NotInstalled or DaemonServiceState.Stopped) return Set(Offer);
        if (service != DaemonServiceState.Running || !observation.Connected) return Set(Failed, "Pipe");
        return Set(observation.Readings ? Running : NoReadings);
    }

    private sealed class Reporter(Action<FirmwareDownloadProgress> report) : IProgress<FirmwareDownloadProgress>
    {
        public void Report(FirmwareDownloadProgress value) => report(value);
    }

    public Task<BoardSetupStatus> PrepareAsync(IProgress<BoardSetupStatus>? progress, CancellationToken token) => Execute(async () =>
    {
        if (status.Benefit == BoardBenefit.None || status.IsPortable || platform.IsPortable ||
            status.Detail != nameof(DaemonServiceState.NotInstalled)) return Status;
        prepared = null;
        void Report(FirmwareDownloadProgress? value)
        {
            var next = Set(Downloading, progress: value);
            progress?.Report(next);
        }
        Report(null);
        var result = await downloader().DownloadAsync(SetupDownload.Tool, new Reporter(value => Report(value)), token);
        token.ThrowIfCancellationRequested();
        if (!result.Success)
            return result.ErrorCode switch
            {
                "Cancelled" => Set(Cancelled),
                "Network" or "FileUnavailable" or "NotFound" => Set(Failed, result.ErrorCode),
                _ => Set(Untrusted, result.ErrorCode)
            };
        if (!SetupDownload.Matches(result)) return Set(Untrusted, "Metadata");
        prepared = result;
        return Set(ReadyToInstall);
    }, token);

    public Task<BoardSetupStatus> InstallAsync(CancellationToken token) => Execute(async () =>
    {
        if (status.IsPortable || platform.IsPortable || status.Phase != ReadyToInstall || prepared == null) return Status;
        var result = prepared;
        prepared = null;
        Set(Installing);
        var phase = await platform.InstallAsync(result, token);
        if (phase is Cancelled or Failed or Untrusted) return Set(phase, "Install");
        Set(Starting);
        var checkedStatus = await Inspect(true, false, token);
        return phase == RestartRequired && checkedStatus.Phase != Running ? Set(RestartRequired) : checkedStatus;
    }, token);

    public Task<BoardSetupStatus> EnableServiceAsync(CancellationToken token) => Execute(async () =>
    {
        if (!status.ServiceCanEnable || status.IsPortable || platform.IsPortable) return Status;
        Set(Starting);
        var phase = await platform.EnableServiceAsync(token);
        if (phase is Cancelled or Failed or Untrusted) return Set(phase, "Service");
        return await Inspect(false, true, token);
    }, token);

    public void OpenOfficialSite() => Open("https://pawnio.eu/");
    public void OpenInstalledApps() => Open("ms-settings:appsfeatures");
    private static void Open(string uri)
    {
        using var opened = Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
    }
}
