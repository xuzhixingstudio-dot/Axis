using UniHub.Core.Firmware;
using UniHub.Shared;

namespace UniHub.MockSandbox;

// No HTTP, filesystem, trust or launch calls in the sandbox.
public sealed class SimulatedFirmwareDownloader : IFirmwareDownloader
{
    public async Task<FirmwareDownloadResult> DownloadAsync(FirmwareDirectDownload tool,
        IProgress<FirmwareDownloadProgress> progress, CancellationToken cancellationToken)
    {
        const int mb = 1024 * 1024;
        try
        {
            progress.Report(new(FirmwareDownloadPhase.Connecting));
            await Task.Delay(300, cancellationToken);
            for (var i = 0; i <= 40; i++)
            {
                progress.Report(new(FirmwareDownloadPhase.Downloading, i * mb, 40 * mb, 10 * mb));
                await Task.Delay(100, cancellationToken);
            }
            progress.Report(new(FirmwareDownloadPhase.Verifying));
            await Task.Delay(600, cancellationToken);
            progress.Report(new(FirmwareDownloadPhase.Ready));
            return new(true, VerifiedSigner: tool.ExpectedSigners?.FirstOrDefault());
        }
        catch (OperationCanceledException)
        {
            progress.Report(new(FirmwareDownloadPhase.Cancelled));
            return new(false, ErrorCode: "Cancelled");
        }
    }

    public Task<bool> OpenAsync(FirmwareDirectDownload tool, FirmwareDownloadResult result, bool launch) =>
        Task.FromResult(false);
}
