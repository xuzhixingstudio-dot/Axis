using System.Diagnostics;
using System.Text;
using UniHub.Core.Protocols;

namespace UniHub.Core.Tests;

public sealed class ProtocolPackImportTests : IDisposable
{
    private const string Json = """
        {"version":1,"id":"sample","license":"MIT","verifiedOnHardware":true,
         "forbiddenOpcodes":["firmware","bootloader","flash","ota","bios","vbios"],
         "rules":[{"protocolFamily":"hid-feature-90","model":"Public Mouse","vid":"AAAA","pid":"1234",
                   "permission":"read","capabilities":["dpi"]}]}
        """;
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
    private string Input => Path.Join(folder.FullName, "input.json");
    private string Root => Path.Join(folder.FullName, "packs");
    private ProtocolPackImport Importer(string? path = null, string? root = null) =>
        new(_ => Task.FromResult<string?>(path ?? Input), root ?? Root);
    public void Dispose() => folder.Delete(true);

    [Fact]
    public async Task PreviewIsLocalThenPublishesOnlyOriginalReviewedBytes()
    {
        var original = Encoding.UTF8.GetBytes(Json + "\r\n ");
        File.WriteAllBytes(Input, original);
        var importer = Importer();
        var preview = await importer.PickAndPreviewAsync(default);
        Assert.True(preview.Valid);
        Assert.Equal("sample", preview.PackName);
        Assert.Equal("1", preview.Version);
        Assert.Contains("Public Mouse", Assert.Single(preview.RecognizedDevices));
        Assert.False(Directory.Exists(Root));
        File.WriteAllText(Input, Json.Replace("read", "controlled-write"));
        Assert.Equal(Outcome.Applied, await importer.ImportAsync(preview, default));
        Assert.Equal(original, File.ReadAllBytes(Assert.Single(Directory.GetFiles(Root))));
        var report = new DevicePackLoader(Root + "-missing", Root).Load();
        var match = new ProtocolMatcher(report).Match(new(0xAAAA, 0x1234));
        Assert.Equal(MatchKind.Exact, match.Kind);
        Assert.Equal(PackSource.User, match.Pack!.Source);
        Assert.False(match.ControlledWriteCandidate);
        Assert.Equal(Outcome.Invalid, await importer.ImportAsync(preview, default));
    }

    [Theory]
    [InlineData("sample", "../escape")]
    [InlineData("sample", "C:\\Windows")]
    [InlineData("sample", "A/B")]
    [InlineData("read", "controlled-write")]
    [InlineData("read", "execute")]
    [InlineData("dpi", "onboardMacros")]
    [InlineData("dpi", "unknown")]
    [InlineData("hid-feature-90", "unknown")]
    [InlineData("\"version\":1", "\"version\":2")]
    [InlineData("\"version\":1", "\"version\":1,\"version\":1")]
    [InlineData("\"version\":1", "\"version\":1,\"script\":true")]
    [InlineData("AAAA", "AAAAA")]
    [InlineData("firmware", "anything")]
    public async Task ClosedSchemaAndIdentityOnly(string find, string replace)
    {
        File.WriteAllText(Input, Json.Replace(find, replace));
        var importer = Importer();
        var preview = await importer.PickAndPreviewAsync(default);
        Assert.False(preview.Valid);
        Assert.Equal(Outcome.Invalid, await importer.ImportAsync(preview, default));
        Assert.False(Directory.Exists(Root));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(131072)]
    [InlineData(131073)]
    public async Task ExactByteLimit(int size)
    {
        var bytes = Encoding.UTF8.GetBytes(Json.PadRight(size))[..size];
        File.WriteAllBytes(Input, bytes);
        Assert.Equal(size == 131072, (await Importer().PickAndPreviewAsync(default)).Valid);
    }

    [Fact]
    public async Task RejectInvalidUtf8AndDisguisedExtension()
    {
        File.WriteAllBytes(Input, [.. Encoding.UTF8.GetBytes(Json), 0xFF]);
        Assert.False((await Importer().PickAndPreviewAsync(default)).Valid);
        File.WriteAllText(Input + ".exe", Json);
        Assert.False((await Importer(Input + ".exe").PickAndPreviewAsync(default)).Valid);
    }

    [Fact]
    public async Task OnlyMostRecentPreviewObjectFromThisImporterCanConfirm()
    {
        File.WriteAllText(Input, Json);
        var importer = Importer();
        var old = await importer.PickAndPreviewAsync(default);
        var current = await importer.PickAndPreviewAsync(default);
        Assert.Equal(Outcome.Invalid, await importer.ImportAsync(old, default));
        Assert.Equal(Outcome.Invalid, await importer.ImportAsync(current with { }, default));
        Assert.Equal(Outcome.Invalid, await Importer().ImportAsync(current, default));
        Assert.False(Directory.Exists(Root));
        Assert.Equal(Outcome.Applied, await importer.ImportAsync(current, default));
    }

    [Fact]
    public async Task CancelledPickerInvalidatesPreviousConfirmation()
    {
        File.WriteAllText(Input, Json);
        string? path = Input;
        var importer = new ProtocolPackImport(_ => Task.FromResult<string?>(path), Root);
        var first = await importer.PickAndPreviewAsync(default);
        Assert.True(first.Valid);
        path = null;
        var result = await importer.PickAndPreviewAsync(default);
        Assert.False(result.Valid);
        Assert.Null(result.Error);
        Assert.Equal(Outcome.Invalid, await importer.ImportAsync(first, default));
        Assert.False(Directory.Exists(Root));
    }

    [Fact]
    public async Task NoOverwriteAndNoLeftoverTemporaryFiles()
    {
        File.WriteAllText(Input, Json);
        Directory.CreateDirectory(Root);
        var existing = Path.Join(Root, "axis-sample.json");
        File.WriteAllText(existing, "keep");
        var importer = Importer();
        var preview = await importer.PickAndPreviewAsync(default);
        Assert.True(preview.Valid);
        Assert.Equal(Outcome.Locked, await importer.ImportAsync(preview, default));
        Assert.Equal("keep", File.ReadAllText(Assert.Single(Directory.GetFiles(Root))));
    }

    [Theory]
    [InlineData("../packs")]
    [InlineData("packs/../escape")]
    [InlineData("packs./escape")]
    [InlineData("packs:stream")]
    public async Task RejectTraversalOrAmbiguousDestination(string suffix)
    {
        File.WriteAllText(Input, Json);
        var importer = Importer(root: Path.Combine(folder.FullName, suffix));
        var preview = await importer.PickAndPreviewAsync(default);
        Assert.True(preview.Valid);
        Assert.Equal(Outcome.Locked, await importer.ImportAsync(preview, default));
        Assert.Empty(folder.GetDirectories());
    }

    [Fact]
    public async Task RejectRedirectedParentEvenIfCreatedAfterPreview()
    {
        File.WriteAllText(Input, Json);
        var importer = Importer(root: Path.Join(Root, "nested"));
        var preview = await importer.PickAndPreviewAsync(default);
        Assert.True(preview.Valid);
        var outside = folder.CreateSubdirectory("outside");
        if (OperatingSystem.IsWindows())
        {
            using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
            {
                UseShellExecute = false, CreateNoWindow = true,
                ArgumentList = { "/d", "/c", "mklink", "/J", Root, outside.FullName }
            })!;
            Assert.True(process.WaitForExit(15000));
            Assert.Equal(0, process.ExitCode);
        }
        else Directory.CreateSymbolicLink(Root, outside.FullName);
        try
        {
            Assert.Equal(Outcome.Locked, await importer.ImportAsync(preview, default));
            Assert.Empty(outside.GetFileSystemInfos());
        }
        finally
        {
            // Recursive cleanup treats Windows junctions as volume mount points and
            // can require elevation. Unlink only the test redirect before teardown.
            Directory.Delete(Root, recursive: false);
        }
        Assert.True(Directory.Exists(outside.FullName));
    }
}
