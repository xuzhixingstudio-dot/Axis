using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using UniHub.Core.Protocols;

namespace UniHub.Core.Tests;

public sealed class SignedPackBundleTests : IDisposable
{
    private readonly DirectoryInfo root = CreateRoot();

    private static DirectoryInfo CreateRoot()
    {
        var temp = Directory.CreateTempSubdirectory("UniHub-signed-");
        // The macOS default TMPDIR starts with the /var symlink. Test the real path.
        return OperatingSystem.IsMacOS() && temp.FullName.StartsWith("/var/", StringComparison.Ordinal)
            ? new DirectoryInfo("/private" + temp.FullName) : temp;
    }

    private readonly ECDsa signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private string Target => Path.Combine(root.FullName, SignedPackBundle.FileName);
    private SignedPackBundle Store => new(root.FullName, signer.ExportSubjectPublicKeyInfo());
    private const string Sample = """
        {"version":1,"id":"sample","license":"MIT","verifiedOnHardware":true,
         "forbiddenOpcodes":["firmware","bootloader","flash","ota","bios","vbios"],
         "rules":[{"protocolFamily":"hidpp2","vid":"046D","pid":"BEEF",
                   "permission":"controlled-write","capabilities":["battery"]}]}
        """;

    public void Dispose()
    {
        signer.Dispose();
        root.Delete(recursive: true);
    }

    private byte[] Sign(int version = 1, string time = "2026-01-01T00:00:00Z", string packs = Sample)
    {
        string payload = $$"""{"bundleVersion":{{version}},"publishedUtc":"{{time}}","packs":[{{packs}}]}""";
        byte[] signature = signer.SignData(Encoding.UTF8.GetBytes(payload), HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return Encoding.UTF8.GetBytes($$"""
            {"algorithm":"es256-sha256","payload":{{payload}},"signature":"{{Convert.ToBase64String(signature)}}"}
            """);
    }

    [Fact]
    public void ValidSignaturePersistsAndMatchesWithoutGrantingWriteAuthority()
    {
        Assert.Null(Store.Load());
        byte[] input = Sign();
        var snapshot = Store.Install(input);
        Assert.Equal(1, snapshot.BundleVersion);
        Assert.Equal(input, File.ReadAllBytes(Target));
        var reloaded = Store.Load()!;
        Assert.Equal(snapshot.PublishedUtc, reloaded.PublishedUtc);
        var matcher = new ProtocolMatcher(reloaded.Report);
        var match = matcher.Match(new(0x046D, 0xBEEF));
        Assert.Equal(MatchKind.Exact, match.Kind);
        Assert.Equal("sample", match.Pack!.Id);
        Assert.False(match.ControlledWriteCandidate);
    }

    [Fact]
    public void AllRepositoryPacksRoundTripTogetherAndRetainRuntimeDenylist()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "UniHub.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var files = Directory.GetFiles(Path.Combine(dir.FullName, "protocols", "packs"), "*.json");
        Assert.NotEmpty(files);
        Store.Install(Sign(packs: string.Join(",", files.Select(File.ReadAllText))));
        var report = Store.Load()!.Report;
        Assert.Equal(files.Length, report.Packs.Length);
        var matcher = new ProtocolMatcher(report);
        Assert.Equal(MatchKind.Unknown, matcher.Match(new(0x0451, 0xACE1, UsagePage: 0x59, Usage: 1)).Kind);
        Assert.Equal(MatchKind.Family, matcher.Match(new(0x1234, 0x5678, UsagePage: 0x59, Usage: 1)).Kind);
        Assert.False(matcher.Match(new(DisplayEdid: "SNY0838")).ControlledWriteCandidate);
    }

    [Fact]
    public void AtomicUpdateKeepsOldReaderAndReplacesEntireSnapshot()
    {
        var first = Sign();
        Store.Install(first);
        using var old = new FileStream(Target, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var second = Sign(2, "2026-01-02T00:00:00Z", Sample.Replace("sample", "new-pack"));
        Store.Install(second);
        var buffer = new byte[first.Length];
        old.ReadExactly(buffer);
        Assert.Equal(first, buffer);
        Assert.Equal(second, File.ReadAllBytes(Target));
        Assert.Equal("new-pack", Assert.Single(Store.Load()!.Report.Packs).Id);
        Assert.Empty(root.GetFiles("*.tmp"));
    }

    [Fact]
    public void SingleByteTamperingAndWrongSignerLeaveInstalledFileUntouched()
    {
        var first = Sign();
        Store.Install(first);
        var next = Sign(2, "2026-01-02T00:00:00Z");
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var wrong = new SignedPackBundle(root.FullName, other.ExportSubjectPublicKeyInfo());
        Assert.Throws<CryptographicException>(() => wrong.Install(next));
        next[next.AsSpan().IndexOf("BEEF"u8)] = (byte)'C';
        Assert.Throws<CryptographicException>(() => Store.Install(next));
        Assert.Equal(first, File.ReadAllBytes(Target));
        File.WriteAllBytes(Target, next);
        Assert.Throws<CryptographicException>(() => Store.Load());
        Assert.Throws<CryptographicException>(() => Store.Install(Sign(3, "2026-01-03T00:00:00Z")));
        Assert.Equal(next, File.ReadAllBytes(Target));
    }

    [Fact]
    public void RejectsUnpinnedUnsignedAmbiguousAndOversizedInput()
    {
        Assert.Throws<CryptographicException>(() => new SignedPackBundle(root.FullName));
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        Assert.Throws<CryptographicException>(() => new SignedPackBundle(root.FullName, other.ExportSubjectPublicKeyInfo()));
        Assert.Throws<InvalidDataException>(() => Store.Install("{}"u8));
        Assert.Throws<InvalidDataException>(() => Store.Install(new byte[4 * 1024 * 1024 + 1]));
        var text = Encoding.UTF8.GetString(Sign());
        Assert.Throws<InvalidDataException>(() => Store.Install(Encoding.UTF8.GetBytes(text.Replace("es256-sha256", "none"))));
        Assert.Throws<JsonException>(() => Store.Install(Encoding.UTF8.GetBytes(
            text.Replace("\"bundleVersion\":1", "\"bundleVersion\":2,\"bundleVersion\":1"))));
        Assert.Empty(root.GetFileSystemInfos());
    }

    [Theory]
    [InlineData(1, "2026-01-03T00:00:00Z")]
    [InlineData(2, "2026-01-03T00:00:00Z")]
    [InlineData(3, "2026-01-01T00:00:00Z")]
    [InlineData(3, "2026-01-02T00:00:00Z")]
    [InlineData(3, "2026-01-03T00:00:00")]
    public void RestartRejectsReplayAndIndependentRegressions(int version, string time)
    {
        byte[] current = Sign(2, "2026-01-02T00:00:00Z");
        Store.Install(current);
        Assert.Throws<InvalidDataException>(() => Store.Install(Sign(version, time)));
        Assert.Equal(current, File.ReadAllBytes(Target));
    }

    [Theory]
    [InlineData("0451", "ace1")]
    [InlineData("3679", "0001")]
    [InlineData("18d1", "D002")]
    public void ForbiddenDeviceRejectsEntireSignedBatch(string vid, string pid)
    {
        var bad = Sample.Replace("sample", "other").Replace("046D", vid).Replace("BEEF", pid);
        var ex = Assert.Throws<InvalidDataException>(() => Store.Install(Sign(packs: Sample + "," + bad)));
        Assert.Contains("Forbidden VID/PID", ex.Message);
        Assert.Empty(root.GetFileSystemInfos());
    }

    [Fact]
    public void RejectsTraversalDuplicateIdsAndWriterContention()
    {
        Assert.Throws<InvalidDataException>(() => new SignedPackBundle(
            Path.Combine(root.FullName, "..", root.Name), signer.ExportSubjectPublicKeyInfo()));
        Assert.Throws<InvalidDataException>(() => Store.Install(Sign(packs: Sample.Replace("sample", "../escape"))));
        Assert.Throws<InvalidDataException>(() => Store.Install(Sign(packs: Sample + "," + Sample)));
        using var locked = new FileStream(Target + ".lock", FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        Assert.ThrowsAny<IOException>(() => Store.Install(Sign()));
        Assert.False(File.Exists(Target));
    }

    [Fact]
    public void RejectsReparsePointsInParentsAndAtDestination()
    {
        var target = root.CreateSubdirectory("target");
        target.CreateSubdirectory("nested");
        if (OperatingSystem.IsWindows())
        {
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
            {
                UseShellExecute = false, CreateNoWindow = true,
                ArgumentList = { "-NoProfile", "-NonInteractive", "-Command",
                    "New-Item -ItemType Junction -Path $env:PACK_LINK -Target $env:PACK_TARGET -ErrorAction Stop | Out-Null" },
                Environment = { ["PACK_LINK"] = Target, ["PACK_TARGET"] = target.FullName }
            };
            using var process = Process.Start(start)!;
            Assert.True(process.WaitForExit(15000));
            Assert.Equal(0, process.ExitCode);
        }
        else Directory.CreateSymbolicLink(Target, target.FullName);
        try
        {
            Assert.Throws<InvalidDataException>(() => new SignedPackBundle(
                Path.Combine(Target, "nested"), signer.ExportSubjectPublicKeyInfo()));
            Assert.Throws<InvalidDataException>(() => Store.Install(Sign()));
            Assert.Throws<InvalidDataException>(() => Store.Load());
            Assert.Empty(target.GetFiles("*", SearchOption.AllDirectories));
        }
        finally { Directory.Delete(Target); }
    }

    [Fact]
    public async Task SyncChecksTransportAndVerifiesDownloadedBytes()
    {
        var bytes = Sign();
        using var client = new HttpClient(new Download(bytes));
        await Assert.ThrowsAsync<ArgumentException>(() => Store.SyncAsync(client, new("http://example.invalid/test")));
        var uri = new Uri("https://example.invalid/" + SignedPackBundle.FileName);
        Assert.Equal(1, (await Store.SyncAsync(client, uri)).BundleVersion);
        bytes[bytes.AsSpan().IndexOf("BEEF"u8)] = (byte)'C';
        await Assert.ThrowsAsync<CryptographicException>(() => Store.SyncAsync(client, uri));
        Assert.Equal(1, Store.Load()!.BundleVersion);
    }

    private sealed class Download(byte[] bytes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { RequestMessage = request, Content = new ByteArrayContent(bytes) });
    }
}
