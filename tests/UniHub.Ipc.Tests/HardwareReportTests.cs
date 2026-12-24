using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.Json;
using UniHub.Core.Protocols;
using UniHub.Host;
using UniHub.Shared;

namespace UniHub.Ipc.Tests;

public sealed class HardwareReportTests
{
    private static readonly HubSnapshot Empty = new(ImmutableDictionary<string, Device>.Empty, [], [],
        null, null, false, false, []);
    private static InventoryEntry Entry(string parent = "AliceSecret", string name = "Alice Mouse", byte index = 1) =>
        new(new(0xABCD, 0x4321, index, 1, 2), @"USB\VID_ABCD&PID_4321\" + parent, name);
    private static ProtocolDiagnostics Create(params InventoryEntry[] items)
    {
        string missing = Path.Join(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        return new(new(missing, missing), () => items);
    }
    private static UnmatchedDevice Single(ProtocolDiagnostics source) =>
        Assert.Single(source.Inspect(Empty, false).Unmatched);

    [Fact]
    public void PhysicalParentGroupsInterfacesWithoutMergingTwoIdenticalMice()
    {
        var source = Create(Entry(), Entry(index: 2), Entry("Other"));
        var devices = source.Inspect(Empty, false).Unmatched;
        Assert.Equal([2, 1], devices.Select(d => d.Interfaces));
        Assert.Equal(2, devices.Select(d => d.Key).Distinct().Count());
        Assert.All(devices, d => Assert.Equal(4, Guid.ParseExact(d.Key, "N").Version));
        Assert.DoesNotContain("AliceSecret", JsonSerializer.Serialize(devices));
    }

    [Fact]
    public void PeriodicIdenticalScansKeepSelectionButReloadExpiresIt()
    {
        var source = Create(Entry());
        var device = Single(source);
        source.ReadCards();
        Assert.Equal(device, Single(source));
        Assert.NotEqual(device.Key, Assert.Single(source.Inspect(Empty, true).Unmatched).Key);
        Assert.Null(source.Prepare(new([device.Key], null)));
    }

    [Fact]
    public void ReplacementWithSameVidPidInvalidatesBeforeNextSnapshot()
    {
        InventoryEntry[] entries = [Entry()];
        var source = Create(entries);
        var device = Single(source);
        entries[0] = Entry("Other");
        source.ReadCards();
        Assert.Null(source.Prepare(new([device.Key], null)));
        Assert.NotEqual(device.Key, Single(source).Key);
    }

    [Fact]
    public void CurrentSessionRejectsForeignDuplicateMissingAndMixedKeys()
    {
        var source = Create(Entry(), Entry("Other"));
        var key = source.Inspect(Empty, false).Unmatched[0].Key;
        var other = Single(Create(Entry())).Key;
        Assert.Null(source.Prepare(new([other], null)));
        Assert.Null(source.Prepare(new([key, other], null)));
        Assert.Null(source.Prepare(new([key, key], null)));
        Assert.Null(source.Prepare(new([null!], null)));
        Assert.Null(source.Prepare(new(default, null)));
        Assert.Null(source.Prepare(new([], null)));
    }

    [Fact]
    public void PauseRevokesSelection()
    {
        var source = Create(Entry());
        var key = Single(source).Key;
        Assert.Empty(source.Inspect(Empty with { GlobalMaintenance = true }, false).Unmatched);
        Assert.Null(source.Prepare(new([key], null)));
    }

    [Fact]
    public void NonHidDedicatedAndForbiddenDevicesAreNotOffered()
    {
        Assert.Empty(Create(new InventoryEntry(new(0x1532, 0x00E6)), new(new(0x0451, 0xACE1)),
            new(new(0x3679, 1)), new(new(0x18D1, 0xD002)), new(new(0x10DE, 2, Nvml: true)),
            new(new(DisplayEdid: "ABC1234"))).Inspect(Empty, false).Unmatched);
    }

    [Theory]
    [InlineData(@"C:\Users\private-user")]
    [InlineData(@"\\?\HID#VID_ABCD")]
    [InlineData("SN-ABC123")]
    [InlineData("Serial 4321")]
    [InlineData("AA-BB-CC-DD-EE-FF")]
    [InlineData("AA:BB:CC:DD:EE:FF")]
    [InlineData("ABCD.1234.4321")]
    [InlineData("Mouse 10.0.0.1")]
    [InlineData("Name\nMouse")]
    public void UnsafeDescriptionAndFreeTextNeverReachReport(string secret)
    {
        var source = Create(Entry(name: secret));
        var device = Single(source);
        Assert.Equal("HID", device.LocalName);
        var draft = source.Prepare(new([device.Key], secret))!;
        Assert.DoesNotContain(secret, draft.Json);
        Assert.DoesNotContain("model", draft.Json);
    }

    [Fact]
    public async Task LocalPreviewOnlyIncludesCheckedFingerprintAndBlankForm()
    {
        var source = Create(Entry(), new(new(0xBCDE, 1)));
        using var rig = new LiveControlRig();
        using var client = new UnifiedLiveHubClient(rig.Client, true, protocols: source);
        var device = (await client.PullAsync()).Live!.Protocols!.Unmatched[0];
        Assert.Equal("Alice Mouse", device.LocalName);
        var reply = await client.ExecuteAsync(new PrepareHardwareReport([device.Key], "Gaming Mouse 5"));
        Assert.True(reply.Success);
        var draft = Assert.IsType<HardwareReportDraft>(reply.Report);
        Assert.Equal(1, draft.DeviceCount);
        Assert.Equal("https://github.com/xuzhixingstudio-dot/Axis/issues/new?template=device-fingerprint.yml", draft.BlankIssueUrl);
        using var json = JsonDocument.Parse(draft.Json);
        Assert.Equal("Gaming Mouse 5", json.RootElement.GetProperty("model").GetString());
        Assert.Equal("ABCD", Assert.Single(json.RootElement.GetProperty("devices").EnumerateArray()).GetProperty("vid").GetString());
        foreach (var secret in new[] { "Alice", "BCDE", device.Key, "USB", "LocalName", "PhysicalGroupKey" })
            Assert.DoesNotContain(secret, draft.Json);
        Assert.Empty(rig.Packets);
    }

    [Fact]
    public async Task ImportedRecognitionRemovesUnknownAndOnlyProvidesReadOnlySummary()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var input = Path.Join(folder.FullName, "mouse.json");
            var packs = Path.Join(folder.FullName, "packs");
            File.WriteAllText(input, """
                {"version":1,"id":"mouse","license":"MIT","verifiedOnHardware":true,
                 "forbiddenOpcodes":["firmware","bootloader","flash","ota","bios","vbios"],
                 "rules":[{"protocolFamily":"hid-feature-90","vid":"ABCD","pid":"4321",
                           "permission":"read","capabilities":["dpi"]}]}
                """);
            var source = new ProtocolDiagnostics(new(packs + "-absent", packs), () => new[] { Entry() });
            var device = Single(source);
            var importer = new ProtocolPackImport(_ => Task.FromResult<string?>(input), packs);
            var preview = await importer.PickAndPreviewAsync(default);
            Assert.True(preview.Valid);
            Assert.Equal(Outcome.Applied, await importer.ImportAsync(preview, default));
            Assert.Empty(source.Inspect(Empty, true).Unmatched);
            Assert.Null(source.Prepare(new([device.Key], null)));
            var slot = Assert.Single(Assert.Single(source.ReadCards()).Capabilities);
            Assert.Equal(CapabilityId.HidSummary, slot.Key);
            Assert.Equal(Access.Read, slot.Value.Access);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public async Task PipeAndDirectFramesRejectRequestsAndDrafts()
    {
        var request = new PrepareHardwareReport([Single(Create(Entry())).Key], null);
        await Assert.ThrowsAsync<NotSupportedException>(() => new NamedPipeHubClient().ExecuteAsync(request).AsTask());
        using var stream = new MemoryStream();
        await Assert.ThrowsAsync<NotSupportedException>(() => Frames.WriteAsync(stream, request).AsTask());
        await Assert.ThrowsAsync<NotSupportedException>(() => Frames.WriteAsync(stream, new HardwareReportDraft("{}", "", 1)).AsTask());
        Assert.Equal(0, stream.Length);
    }

    private static string Ui(string file, [CallerFilePath] string source = "") =>
        File.ReadAllText(Path.GetFullPath("../../src/UniHub.UI/" + file, Path.GetDirectoryName(source)!));

    [Fact]
    public void PreviewCopyAndUtf8SaveUseTheUnmodifiedDraft()
    {
        var ui = Ui("MainWindow.Report.cs");
        Assert.Contains("draft = value;", ui);
        Assert.Contains("preview.Text = value?.Json", ui);
        Assert.Contains("data.SetText(draft.Json)", ui);
        Assert.Contains("draft is not { } selected", ui);
        Assert.Contains("WriteBytesAsync(file, System.Text.Encoding.UTF8.GetBytes(selected.Json))", ui);
        Assert.Contains("new FileSavePicker", ui);
        Assert.Contains("IsRoamable = false", ui);
        Assert.Contains("IsAllowedInHistory = false", ui);
        Assert.DoesNotContain("ExportHardwareReport", Ui("HardwareSession.cs"));
        Assert.DoesNotContain("LocalApplicationData", ui);
        Assert.DoesNotContain("HttpClient", ui);
        Assert.Contains("new Uri(draft.BlankIssueUrl)", ui);
    }

    [Fact]
    public void DialogUsesThemeAndPairedPlainLanguageEntries()
    {
        string ui = Ui("MainWindow.Report.cs");
        Assert.DoesNotMatch("#[0-9A-Fa-f]{6}", ui);
        Assert.Contains("WindowTheme.StyleDialog(dialog)", ui);
        var words = Ui("Loc.Report.cs");
        Assert.DoesNotContain("Microsoft.UI", words);
        var entries = words.Split('\n').Where(line => line.Contains("readonly Entry")).ToArray();
        Assert.NotEmpty(entries);
        Assert.All(entries, line => Assert.Matches("new\\(\"[^\"]*[一-龥][^\"]*\", \"[^\"]*[a-zA-Z][^\"]*\"\\)", line));
        foreach (var term in new[] { "指纹", "句柄", "权限门禁", "白名单", "脱敏", "LocalAppData" })
            Assert.DoesNotContain(term, words);
    }
}
