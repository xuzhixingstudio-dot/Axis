using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using UniHub.Core.Firmware;
using static UniHub.Shared.FirmwareDownloadPhase;

namespace UniHub.Core.Tests;

public sealed class FirmwareDownloaderTests : IDisposable
{
    private static readonly FirmwareDirectDownload Tool = new("https://www.sony.com/a.exe",
        ["www.sony.com", "mysupport.razer.com"], "Tool.exe", "exe", ["Example, Inc."]);
    private static readonly byte[] Payload = "MZofficial"u8.ToArray();
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("unihub-direct-");
    private readonly List<Uri> requests = [];
    private readonly List<(string Path, bool Launch)> opened = [];
    private readonly Signature signature = new();
    private readonly ProgressLog log = new();
    private readonly HttpClient client;
    private readonly FirmwareDownloader downloader;
    private string Target => Path.Combine(folder.FullName, Tool.FileName);
    private Func<int, HttpResponseMessage> reply = _ => Response(Payload);

    public FirmwareDownloaderTests()
    {
        client = new(new OfflineHandler(uri =>
        {
            requests.Add(uri);
            return reply(requests.Count);
        }));
        downloader = new(client, signature, folder.FullName, (path, launch) => { opened.Add((path, launch)); return true; });
    }

    public void Dispose()
    {
        client.Dispose();
        folder.Delete(true);
    }

    internal sealed class ProgressLog : IProgress<FirmwareDownloadProgress>
    {
        public List<FirmwareDownloadProgress> Events { get; } = [];
        public Action<FirmwareDownloadProgress>? OnReport { get; set; }
        public void Report(FirmwareDownloadProgress value) { Events.Add(value); OnReport?.Invoke(value); }
    }

    private sealed class OfflineHandler(Func<Uri, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(send(request.RequestUri!));
    }

    private sealed class Signature : IFirmwareSignatureVerifier
    {
        public string? Subject = "CN=Publisher, O=\"Example, Inc.\"";
        public int Calls;
        public Action? DuringCheck;
        public X500DistinguishedName? Verify(string path)
        {
            Assert.True(File.Exists(path));
            Calls++;
            DuringCheck?.Invoke();
            return Subject == null ? null : new X500DistinguishedName(Subject);
        }
    }

    internal static FirmwareCatalog Catalog(FirmwareDirectDownload tool, string kind = "standalone-tool") =>
        FirmwareCatalog.Parse(JsonSerializer.SerializeToUtf8Bytes(new
        {
            license = "MIT",
            entries = new[] { new
            {
                id = "example", match = new { vendor = "vendor" }, channelKind = kind, url = "https://www.sony.com/",
                titleZh = "示例", titleEn = "Example", stepsZh = "核对", stepsEn = "Check", directDownload = tool
            } }
        }, JsonSerializerOptions.Web));

    internal static FirmwareDirectDownload Example => Tool;

    private Task<FirmwareDownloadResult> Download(FirmwareDirectDownload? tool = null, CancellationToken token = default) =>
        downloader.DownloadAsync(tool ?? Tool, log, token);
    private static HttpResponseMessage Response(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
    private static HttpResponseMessage Redirect(string uri, int status = 302) =>
        new((HttpStatusCode)status) { Headers = { Location = new Uri(uri, UriKind.RelativeOrAbsolute) } };

    [Fact]
    public void ValidMetadataKeepsPublishedTypesAndDefaultSize()
    {
        var direct = Assert.Single(Catalog(Tool).Channels).DirectDownload!;
        Assert.Equal(Tool.Url, direct.Url);
        Assert.Equal(Tool.AllowedHosts, direct.AllowedHosts);
        Assert.Equal(1L << 30, direct.MaxBytes);
        Assert.False(Assert.Single(Catalog(Tool with { Kind = "zip", FileName = "Tool.zip", ExpectedSigners = null })
            .Channels).DirectDownload!.CanLaunch);
    }

    [Theory]
    [InlineData("http://www.sony.com/tool.exe")]
    [InlineData("https://www.sony.com.attacker.invalid/file.exe")]
    [InlineData("https://www.msi.com/tool.exe")]
    [InlineData("https://foo@www.sony.com/tool.exe")]
    [InlineData("https://www.sony.com:8443/file.exe")]
    [InlineData("file:///tmp/tool.exe")]
    public void InvalidSourceRejected(string url) =>
        Assert.Throws<InvalidDataException>(() => Catalog(Tool with { Url = url }));

    [Theory]
    [InlineData("../tool.exe")]
    [InlineData(@"..\tool.exe")]
    [InlineData("tool.exe:foo.exe")]
    [InlineData("folder/tool.exe")]
    [InlineData("tool..exe")]
    [InlineData("tool.exe ")]
    [InlineData("tool.cmd")]
    [InlineData("tool.msi")]
    [InlineData("lpt1.exe")]
    [InlineData("NUL .exe")]
    [InlineData("xx\u202e.exe")]
    public void RejectsUnsafeWindowsNamesOnAllPlatforms(string name) =>
        Assert.Throws<InvalidDataException>(() => Catalog(Tool with { FileName = name }));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1073741825)]
    public void InvalidLimitRejected(long limit) =>
        Assert.Throws<InvalidDataException>(() => Catalog(Tool with { MaxBytes = limit }));

    [Fact]
    public void RejectsInvalidHostsSignersDigestAndNonToolChannels()
    {
        foreach (var invalid in new[]
        {
            Tool with { AllowedHosts = [] }, Tool with { AllowedHosts = ["www.sony.com", "bad.example"] },
            Tool with { ExpectedSigners = [] }, Tool with { ExpectedSigners = [" "] },
            Tool with { Kind = "msi", FileName = "setup.msi", ExpectedSigners = null },
            Tool with { ExpectedSha256 = "DEAD" }, Tool with { ExpectedSha256 = new string('z', 64) }
        }) Assert.Throws<InvalidDataException>(() => Catalog(invalid));
        Assert.Throws<InvalidDataException>(() => Catalog(Tool, "bios-flash"));
    }

    [Fact]
    public async Task ProgressAndVerificationPrecedeAtomicPublicationAndNeverLaunch()
    {
        log.OnReport = p =>
        {
            if (p.Phase != Verifying) return;
            Assert.False(File.Exists(Target));
            Assert.True(File.Exists(Target + ".part"));
        };
        var result = await Download();
        Assert.True(result.Success);
        Assert.Equal(Target, result.LocalPath);
        Assert.Equal("Example, Inc.", result.VerifiedSigner);
        Assert.Equal(Payload, File.ReadAllBytes(Target));
        Assert.False(File.Exists(Target + ".part"));
        Assert.Contains(log.Events, p => p.Phase == Downloading && p.ReceivedBytes == Payload.Length &&
            p.TotalBytes == Payload.Length && p.BytesPerSecond > 0);
        Assert.Equal(Ready, log.Events[^1].Phase);
        Assert.Empty(opened);
        Assert.True(await downloader.OpenAsync(Tool, result, true));
        Assert.Equal((Target, true), Assert.Single(opened));
        Assert.Equal(2, signature.Calls);
    }

    [Fact]
    public async Task AllFiveRedirectStatusesAndRelativeLocationsAreSupported()
    {
        reply = n => n switch
        {
            1 => Redirect("/second", 301), 2 => Redirect("https://mysupport.razer.com/third", 302),
            3 => Redirect("next", 303), 4 => Redirect("/next", 307), 5 => Redirect("/last", 308), _ => Response(Payload)
        };
        Assert.True((await Download()).Success);
        Assert.Equal(6, requests.Count);
        Assert.Equal("https://mysupport.razer.com/last", requests[^1].AbsoluteUri);
    }

    [Theory]
    [InlineData("https://www.nvidia.com/tool")]
    [InlineData("http://www.sony.com/tool")]
    [InlineData("https://www.sony.com.evil.invalid/file")]
    [InlineData("//bad.invalid/file")]
    [InlineData("https://user@www.sony.com/tool")]
    public async Task BadRedirectBlockedBeforeSecondRequest(string location)
    {
        reply = _ => Redirect(location);
        await Reject("RedirectBlocked");
        Assert.Single(requests);
    }

    [Fact]
    public async Task DeniesUnapprovedHostsEvenOutsideCatalogParser()
    {
        var tool = Tool with { AllowedHosts = ["www.sony.com", "bad.invalid"] };
        await Reject("InvalidMetadata", tool);
        Assert.Empty(requests);
    }

    [Fact]
    public async Task SixthRedirectFails()
    {
        reply = _ => Redirect("/again");
        await Reject("RedirectBlocked");
        Assert.Equal(6, requests.Count);
    }

    private async Task Reject(string code, FirmwareDirectDownload? tool = null)
    {
        var result = await Download(tool);
        Assert.False(result.Success);
        Assert.True(result.ShouldFallbackToWeb);
        Assert.Equal(code, result.ErrorCode);
        Assert.Equal(Failed, log.Events[^1].Phase);
        Assert.Empty(folder.EnumerateFiles());
    }

    [Fact]
    public async Task RejectsErrorPagesAnd404()
    {
        reply = _ => new(HttpStatusCode.OK) { Content = new StringContent("<html>", null, "text/html") };
        await Reject("Html");
        reply = _ => new(HttpStatusCode.NotFound);
        await Reject("NotFound");
        Assert.Equal(0, signature.Calls);
    }

    [Theory]
    [InlineData("exe")]
    [InlineData("msi")]
    [InlineData("zip")]
    public async Task BadMagicNeverReachesVerifier(string kind)
    {
        reply = _ => Response("BAD"u8.ToArray());
        await Reject("WrongFormat", Tool with { FileName = "test." + kind, Kind = kind });
        Assert.Equal(0, signature.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EnforcesLimitWithOrWithoutLength(bool declared)
    {
        reply = _ =>
        {
            var response = Response(Payload);
            if (!declared) response.Content.Headers.ContentLength = null;
            return response;
        };
        await Reject("TooLarge", Tool with { MaxBytes = 4 });
        if (!declared) Assert.Contains(log.Events, p => p.Phase == Downloading && p.TotalBytes == null);
    }

    [Fact]
    public async Task DeclaredLengthMustMatchActual()
    {
        reply = _ =>
        {
            var response = Response(Payload);
            response.Content.Headers.ContentLength = 42;
            return response;
        };
        await Reject("Incomplete");
    }

    [Theory]
    [InlineData(Downloading)]
    [InlineData(Verifying)]
    public async Task CancelCleansPartAndPreservesPriorFile(FirmwareDownloadPhase phase)
    {
        File.WriteAllText(Target, "old");
        using var cts = new CancellationTokenSource();
        log.OnReport = p =>
        {
            if (p.Phase == phase && File.Exists(Target + ".part")) cts.Cancel();
        };
        var result = await Download(token: cts.Token);
        Assert.Equal("Cancelled", result.ErrorCode);
        Assert.False(result.ShouldFallbackToWeb);
        Assert.Equal(Cancelled, log.Events[^1].Phase);
        Assert.False(File.Exists(Target + ".part"));
        Assert.Equal("old", File.ReadAllText(Target));
    }

    [Fact]
    public async Task CancellationDoesNotWaitForBlockingSignerOrPublishLateResult()
    {
        using var cts = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        signature.DuringCheck = () =>
        {
            entered.SetResult();
            release.Task.GetAwaiter().GetResult();
            finished.SetResult();
        };
        var pending = Download(token: cts.Token);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            cts.Cancel();
            Assert.Equal("Cancelled", (await pending.WaitAsync(TimeSpan.FromSeconds(2))).ErrorCode);
            Assert.Empty(folder.EnumerateFiles());
        }
        finally { release.SetResult(); }
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(Cancelled, log.Events[^1].Phase);
        Assert.Empty(folder.EnumerateFiles());
    }

    [Fact]
    public async Task SamePublisherCannotSubstituteAnotherToolAfterDownload()
    {
        var result = await Download();
        File.WriteAllText(Target, "MZanother");
        Assert.False(await downloader.OpenAsync(Tool, result, true));
        Assert.Empty(opened);
    }

    [Fact]
    public async Task RealVerifierNeverAcceptsAnUnsignedFile()
    {
        var real = new FirmwareDownloader(client, new WindowsAuthenticodeVerifier(), folder.FullName,
            (_, _) => throw new InvalidOperationException());
        var result = await real.DownloadAsync(Tool, log, default);
        Assert.Equal("SignatureVerificationFailed", result.ErrorCode);
        Assert.Empty(folder.EnumerateFiles());
    }

    [Fact]
    public async Task ExistingGoodFileIsReverifiedWithoutNetwork()
    {
        File.WriteAllBytes(Target, Payload);
        Assert.True((await Download()).ReusedExisting);
        Assert.Empty(requests);
        Assert.Equal(1, signature.Calls);
    }

    [Fact]
    public async Task CorruptionTriggersReplacementButForeignPartIsNotOverwritten()
    {
        File.WriteAllText(Target, "broken");
        Assert.True((await Download()).Success);
        Assert.Single(requests);
        Assert.Equal(Payload, File.ReadAllBytes(Target));
        File.WriteAllText(Target, "old");
        File.WriteAllText(Target + ".part", "busy");
        Assert.Equal("FileUnavailable", (await Download()).ErrorCode);
        Assert.Equal("busy", File.ReadAllText(Target + ".part"));
        Assert.Equal("old", File.ReadAllText(Target));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("CN=Example")]
    [InlineData("CN=\"Example, Inc. LLC\"")]
    [InlineData("CN=Untrusted, OU=\"Example, Inc.\"")]
    [InlineData("CN=\"bad, O=Example, Inc.\"")]
    public async Task UntrustedOrPartialPublisherFailsClosed(string? subject)
    {
        signature.Subject = subject;
        await Reject("SignatureVerificationFailed");
    }

    [Theory]
    [InlineData("CN=\"EXAMPLE, INC.\"")]
    [InlineData("CN=Studio, O=\"Example, Inc.\"")]
    public async Task ExactOrganizationOrCommonNameIsEnough(string subject)
    {
        signature.Subject = subject;
        Assert.True((await Download()).Success);
    }

    [Fact]
    public async Task ShaIsCheckedOnDownloadReuseAndLaunch()
    {
        await Reject("HashMismatch", Tool with { ExpectedSha256 = new string('0', 64) });
        var pinned = Tool with { ExpectedSha256 = Convert.ToHexStringLower(SHA256.HashData(Payload)) };
        File.WriteAllText(Target, "MZwrong");
        var result = await Download(pinned);
        Assert.True(result.Success && !result.ReusedExisting);
        File.WriteAllText(Target, "MZother");
        Assert.False(await downloader.OpenAsync(pinned, result, true));
        Assert.Empty(opened);
    }

    [Fact]
    public async Task ChangedSignerAndForeignPathsCannotBeOpened()
    {
        var result = await Download();
        Assert.False(await downloader.OpenAsync(Tool, result with { LocalPath = Target + ".exe" }, true));
        signature.Subject = "CN=Other";
        Assert.False(await downloader.OpenAsync(Tool, result, true));
        Assert.Empty(opened);
    }

    [Fact]
    public async Task LinkedFileDoesNotEscapeDirectory()
    {
        if (OperatingSystem.IsWindows()) return;
        var other = Path.Combine(folder.FullName, "elsewhere");
        File.WriteAllBytes(other, Payload);
        File.CreateSymbolicLink(Target, other);
        Assert.Equal("UnsafePath", (await Download()).ErrorCode);
        Assert.Equal(Payload, File.ReadAllBytes(other));
        Assert.Empty(requests);
    }

    [Fact]
    public async Task ArchiveCanOnlyBeLocatedAndIsNotReusedOnMagicAlone()
    {
        var zip = Tool with { Kind = "zip", FileName = "tools.zip", ExpectedSigners = null };
        reply = _ => Response([80, 75, 3, 4, 5]);
        var result = await Download(zip);
        Assert.True(result.Success);
        Assert.Null(result.VerifiedSigner);
        Assert.False(await downloader.OpenAsync(zip, result, true));
        Assert.True(await downloader.OpenAsync(zip, result, false));
        Assert.False(Assert.Single(opened).Launch);
        Assert.False((await Download(zip)).ReusedExisting);
        Assert.Equal(2, requests.Count);
        Assert.Equal(0, signature.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BothInstallerHeadersStillRequirePublisher(bool ole)
    {
        if (ole) reply = _ => Response([0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]);
        var installer = Tool with { Kind = "msi", FileName = "Setup.msi" };
        Assert.True((await Download(installer)).Success);
        Assert.Equal(1, signature.Calls);
    }
}
