using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using UniHub.Shared;
using static UniHub.Shared.FirmwareDownloadPhase;

namespace UniHub.Core.Firmware;

public interface IFirmwareDownloader
{
    Task<FirmwareDownloadResult> DownloadAsync(FirmwareDirectDownload tool, IProgress<FirmwareDownloadProgress> progress,
        CancellationToken cancellationToken);
    Task<bool> OpenAsync(FirmwareDirectDownload tool, FirmwareDownloadResult result, bool launch);
}

public sealed class FirmwareDownloader : IFirmwareDownloader
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
    private readonly HttpClient http;
    private readonly FirmwareCatalog.DownloadPolicy policy;
    private readonly IFirmwareSignatureVerifier verifier;
    private readonly string directory;
    private readonly Func<string, bool, bool> open;
    private sealed class Rejected(string code) : Exception(code);

    public FirmwareDownloader(IFirmwareSignatureVerifier verifier, Func<string, bool, bool> open)
        : this(Client, verifier, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads", "UniHub-Firmware"), open) { }

    // Setup can stage verified bytes, but only the protected helper can install them.
    internal static FirmwareDownloader ForSetup(IFirmwareSignatureVerifier verifier, string directory,
        FirmwareCatalog.DownloadPolicy policy) => new(Client, verifier, directory, (_, _) => false, policy);

    internal FirmwareDownloader(HttpClient http, IFirmwareSignatureVerifier verifier, string directory,
        Func<string, bool, bool> open, FirmwareCatalog.DownloadPolicy? policy = null)
    {
        this.policy = policy ?? FirmwareCatalog.OfficialPolicy;
        this.http = http;
        this.verifier = verifier;
        this.directory = directory;
        this.open = open;
    }

    private string Target(FirmwareDirectDownload tool)
    {
        if (!Path.IsPathFullyQualified(directory) || directory.StartsWith(@"\\", StringComparison.Ordinal))
            throw new Rejected("UnsafePath");
        var path = Path.Combine(directory, tool.FileName);
        for (var parent = new DirectoryInfo(directory); parent != null; parent = parent.Parent)
            if (parent.LinkTarget != null || parent.Exists && parent.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new Rejected("UnsafePath");
        if (new FileInfo(path).LinkTarget != null || File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new Rejected("UnsafePath");
        return path;
    }

    public async Task<FirmwareDownloadResult> DownloadAsync(FirmwareDirectDownload tool,
        IProgress<FirmwareDownloadProgress> progress, CancellationToken cancellationToken)
    {
        FirmwareDownloadResult result;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var uri = policy.ValidateDownload(tool);
            var path = Target(tool);
            Directory.CreateDirectory(directory);
            result = await FetchAsync(uri, path, tool, progress, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            progress.Report(new(Cancelled));
            return new(false, ErrorCode: "Cancelled");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or
            HttpRequestException or OperationCanceledException or Rejected or UriFormatException)
        {
            var code = ex switch
            {
                Rejected => ex.Message,
                InvalidDataException or UriFormatException => "InvalidMetadata",
                HttpRequestException or OperationCanceledException => "Network",
                _ => "FileUnavailable"
            };
            result = new(false, ErrorCode: code, ErrorMessage: ex.Message, ShouldFallbackToWeb: true);
        }
        progress.Report(new(result.Success ? Ready : Failed, Message: result.ErrorCode));
        return result;
    }

    private async Task<FirmwareDownloadResult> FetchAsync(Uri uri, string path, FirmwareDirectDownload tool,
        IProgress<FirmwareDownloadProgress> progress, CancellationToken token)
    {
        // An unpinned archive carries no publisher proof. Never reuse it on magic alone.
        if (File.Exists(path) && (tool.CanLaunch || tool.ExpectedSha256 != null))
        {
            progress.Report(new(Verifying));
            try
            {
                await using var existing = File.OpenRead(path);
                var verified = await VerifyAsync(existing, tool, token).ConfigureAwait(false);
                return verified with { LocalPath = path, ReusedExisting = true };
            }
            catch (Rejected) { } // Keep the previous file intact unless a replacement passes.
        }

        progress.Report(new(Connecting));
        using var response = await ConnectAsync(uri, tool, token).ConfigureAwait(false);
        var content = response.Content;
        var length = content.Headers.ContentLength;
        if (length > tool.MaxBytes) throw new Rejected("TooLarge");
        if (content.Headers.ContentType?.MediaType?.ToLowerInvariant() is "text/html" or "application/xhtml+xml")
            throw new Rejected("Html");
        var part = path + ".part";
        var owned = false;
        try
        {
            await using (var output = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
            {
                owned = true;
                await CopyAsync(content, output, length, tool.MaxBytes, progress, token).ConfigureAwait(false);
            }
            progress.Report(new(Verifying));
            FirmwareDownloadResult verified;
            await using (var input = File.OpenRead(part))
            {
                if (File.GetAttributes(part).HasFlag(FileAttributes.ReparsePoint)) throw new Rejected("UnsafePath");
                verified = await VerifyAsync(input, tool, token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            Target(tool);
            try { File.Move(part, path, overwrite: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new Rejected("FileUnavailable"); }
            owned = false;
            return verified with { LocalPath = path };
        }
        finally { if (owned) File.Delete(part); }
    }

    private async Task<HttpResponseMessage> ConnectAsync(Uri uri, FirmwareDirectDownload tool, CancellationToken token)
    {
        for (var hops = 0; ; hops++)
        {
            if (!policy.AllowedDownloadUri(uri, tool)) throw new Rejected("RedirectBlocked");
            var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK) return response;
            using (response)
            {
                if (response.StatusCode == HttpStatusCode.NotFound) throw new Rejected("NotFound");
                if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308)) throw new Rejected("Network");
                if (hops >= 5 || response.Headers.Location is not { } next || !Uri.TryCreate(uri, next, out var target))
                    throw new Rejected("RedirectBlocked");
                uri = target;
            }
        }
    }

    private static async Task CopyAsync(HttpContent content, Stream output, long? length, long limit,
        IProgress<FirmwareDownloadProgress> progress, CancellationToken token)
    {
        await using var input = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        var buffer = new byte[65536];
        long received = 0, previous = 0;
        var timer = Stopwatch.StartNew();
        double speed = 0;
        void Report()
        {
            if (received > previous) speed = (received - previous) / Math.Max(.001, timer.Elapsed.TotalSeconds);
            progress.Report(new(Downloading, received, length, speed));
            previous = received;
            timer.Restart();
        }
        Report();
        while (true)
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            var count = await input.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
            if (count == 0) break;
            received += count;
            if (received > limit) throw new Rejected("TooLarge");
            await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
            if (timer.ElapsedMilliseconds >= 150) Report();
        }
        if (length != null && length != received) throw new Rejected("Incomplete");
        Report();
        token.ThrowIfCancellationRequested();
    }

    private async Task<FirmwareDownloadResult> VerifyAsync(FileStream file, FirmwareDirectDownload tool, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (file.Length > tool.MaxBytes) throw new Rejected("TooLarge");
        var bytes = new byte[8];
        var count = await file.ReadAtLeastAsync(bytes, bytes.Length, false, token).ConfigureAwait(false);
        var header = bytes.AsSpan(0, count);
        var valid = tool.Kind switch
        {
            "exe" => header.StartsWith("MZ"u8),
            "msi" => header.StartsWith("MZ"u8) || header.SequenceEqual((ReadOnlySpan<byte>)[0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]),
            "zip" => header.StartsWith("PK\u0003\u0004"u8),
            _ => false
        };
        if (!valid) throw new Rejected("WrongFormat");
        file.Position = 0;
        var digest = Convert.ToHexString(await SHA256.HashDataAsync(file, token).ConfigureAwait(false));
        if (tool.ExpectedSha256 is { } expected && !digest.Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new Rejected("HashMismatch");
        var result = new FirmwareDownloadResult(true) { VerifiedSha256 = digest };
        if (!tool.CanLaunch) return result;
        // WinVerifyTrust is synchronous. Cancellation abandons its result and cannot publish the file.
        try
        {
            var path = file.Name;
            var check = Task.Run(() => verifier.Verify(path), token);
            var leaf = await check.WaitAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var publisher = WindowsAuthenticodeVerifier.MatchPublisher(leaf, tool.ExpectedSigners!)
                ?? throw new Rejected("SignatureVerificationFailed");
            return result with { VerifiedSigner = publisher };
        }
        catch (Exception e) when (e is CryptographicException or ExternalException or NotSupportedException)
        { throw new Rejected("SignatureVerificationFailed"); }
    }

    // The session, not the UI, supplies the result. Hold a read lock through the explicit host action.
    public async Task<bool> OpenAsync(FirmwareDirectDownload tool, FirmwareDownloadResult result, bool launch)
    {
        policy.ValidateDownload(tool);
        var path = Target(tool);
        if (!result.Success || result.LocalPath != path || launch && !tool.CanLaunch) return false;
        await using var file = File.OpenRead(path);
        try
        {
            var verified = await VerifyAsync(file, tool, CancellationToken.None);
            return verified.VerifiedSha256 == result.VerifiedSha256 && verified.VerifiedSigner == result.VerifiedSigner &&
                Target(tool) == path && open(path, launch);
        }
        catch (Rejected) { return false; }
    }
}
