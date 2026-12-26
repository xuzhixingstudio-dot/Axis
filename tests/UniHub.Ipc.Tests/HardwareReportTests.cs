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

    private static JsonElement Exported(ProtocolDiagnostics source, ProtocolOverview overview)
    {
        using var json = JsonDocument.Parse(File.ReadAllBytes(source.Export()));
        var rows = json.RootElement.Clone();
        Assert.Equal(overview.Exact + overview.Family + overview.Unknown, rows.GetArrayLength());
        Assert.Equal(overview.Unknown, rows.EnumerateArray().Count(r => r.GetProperty("matchStatus").GetString() == "Unknown"));
        return rows;
    }

    [Fact]
    public void ExclusionsApplyBeforeMatchingAndKeepOtherDevicesFromTheSameVendor()
    {
        var folder = TestDirectory.CreateRoot();
        try
        {
            var absent = Path.Join(folder.FullName, "absent");
            InventoryEntry[] items =
            [
                new(new(0x0DB0, 0xE5C3)), new(new(0x2188, 0x7112)),
                new(new(0x0451, 0xACE1)), new(new(0x3679, 1)), new(new(0x18D1, 0xD002)),
                new(new(0x1781, 0x0E3A)), new(new(0x5E2A, 0x71B4)),
                new(new(0x1234, 1), @"ROOT\ViGEmBus"), new(new(0x1234, 2), product: "UUYCInput"),
                new(new(0x1377, 0x8048)), new(new(0x0FD9, 0x009B)),
                new(new(0x0DB0, 0xE5C4, 0, 1, 2, 0)), new(new(0x2188, 0x7113, 0, 1, 2, 0))
            ];
            var source = new ProtocolDiagnostics(new(absent, absent), () => items, folder.FullName, new(folder.FullName));
            var state = source.Inspect(Empty, false);
            Assert.Equal(["1377:8048", "0FD9:009B", "0DB0:E5C4", "2188:7113"], state.Unmatched.Select(d => d.Summary));
            Assert.Equal(4, state.Unknown);
            Assert.Equal(["1377", "0FD9", "0DB0", "2188"],
                Exported(source, state).EnumerateArray().Select(r => r.GetProperty("vid").GetString()));
            Assert.Equal(Outcome.Invalid, source.Ignore(new(["1377:8048"]), out _));
            Assert.Equal(Outcome.Invalid, source.Restore(new(["0451:ACE1"])));
            Assert.Empty(state.Ignored);
        }
        finally { folder.Delete(true); }
    }

#if VIA_PROBE
    private static string Packs([CallerFilePath] string file = "") =>
        Path.GetFullPath("../../protocols/packs", Path.GetDirectoryName(file)!);

    [Fact]
    public void IncompatibleViaDoesNotReappearAsFamilyInCountsDraftOrExport()
    {
        var folder = TestDirectory.CreateRoot();
        try
        {
            var packs = Packs();
            var loader = new DevicePackLoader(packs, Path.Join(folder.FullName, "absent"));
            HardwareFingerprint[] devices =
            [
                new(0x1234, 1, 0, 0xFF60, 0x61) { InputLength = 33, OutputLength = 32 },
                new(0x1234, 1, 1, 0xFF60, 0x61) { InputLength = 32, OutputLength = 33 },
                new(0x1234, 2, 0, 0xFF60, 0x61) { InputLength = 33, OutputLength = 33 }
            ];
            Assert.Equal(MatchKind.Family, new ProtocolMatcher(loader.Load()).Match(devices[0]).Kind);
            var source = new ProtocolDiagnostics(loader, () => devices, folder.FullName, new(folder.FullName));
            Assert.Equal("protocol/1234:0002", Assert.Single(source.ReadCards()).Id);
            var state = source.Inspect(Empty, false);
            var candidate = Assert.Single(state.Unmatched);
            Assert.Equal("1234:0001", candidate.Summary);
            Assert.Equal((0, 1, 1), (state.Exact, state.Family, state.Unknown));
            Assert.Equal(1, state.Packs.Sum(p => p.Matches));
            var rows = Exported(source, state);
            Assert.Equal("Unknown", rows[0].GetProperty("matchStatus").GetString());
            Assert.Equal(JsonValueKind.Null, rows[0].GetProperty("suggestedProtocolFamily").ValueKind);
            using var draft = JsonDocument.Parse(source.Prepare(new([candidate.Key], null))!.Json);
            Assert.Equal(rows[0].GetRawText(), draft.RootElement[0].GetRawText());
            Assert.Equal(Outcome.Applied, source.Ignore(new([candidate.Key]), out _));
            var after = source.Inspect(Empty, false);
            Assert.Equal("0002", Assert.Single(Exported(source, after).EnumerateArray()).GetProperty("pid").GetString());
            Assert.Empty(after.Unmatched);
        }
        finally { folder.Delete(true); }
    }
#endif

    [Fact]
    public async Task ReadOnlyIgnoreIsLocalImmediateAndPersistsAcrossEitherStartupOrder()
    {
        var folder = TestDirectory.CreateRoot();
        try
        {
            int scans = 0;
            var absent = Path.Join(folder.FullName, "absent");
            ProtocolDiagnostics Start() => new(new(absent, absent), () =>
            {
                scans++;
                return new[] { Entry(), Entry("Twin"), new InventoryEntry(new(0xBCDE, 1)) };
            }, folder.FullName, new(folder.FullName));
            var source = Start();
            using var rig = new LiveControlRig();
            using var client = new UnifiedLiveHubClient(rig.Client, true, protocols: source);
            var keys = (await client.PullAsync()).Live!.Protocols!.Unmatched.Select(d => d.Key).ToArray();
            Assert.Equal(3, keys.Length);
            Assert.Equal(Outcome.Invalid, source.Ignore(new([keys[0], keys[0]]), out _));
            Assert.Equal(Outcome.Invalid, source.Ignore(new([keys[0], Guid.NewGuid().ToString("N")]), out _));
            Assert.Equal(Outcome.Invalid, source.Ignore(new(default), out _));
            var reply = await client.ExecuteAsync(new IgnoreUnmatchedDevices([keys[0], keys[1]]));
            Assert.True(reply.Success);
            Assert.Equal("ABCD:4321", Assert.Single(reply.AddedIgnoredIds));
            var after = reply.State.Live!.Protocols!;
            Assert.Equal("Alice Mouse", Assert.Single(after.Ignored).LocalName);
            Assert.Equal("BCDE:0001", Assert.Single(after.Unmatched).Summary);
            Assert.Equal(1, after.Unknown);
            Assert.Single(Exported(source, after).EnumerateArray());
            Assert.Null(source.Prepare(new([keys[0]], null)));
            Assert.Equal(Outcome.Invalid, source.Ignore(new([keys[0]]), out _));
            Assert.Equal(1, scans);
            foreach (bool cardsFirst in new[] { true, false })
            {
                var restart = Start();
                if (cardsFirst) restart.ReadCards();
                var loaded = restart.Inspect(Empty, false);
                Assert.Equal("ABCD:4321", Assert.Single(loaded.Ignored).Id);
                Assert.Equal("BCDE:0001", Assert.Single(loaded.Unmatched).Summary);
            }
            var restored = await client.ExecuteAsync(new RestoreIgnoredDevices(reply.AddedIgnoredIds));
            Assert.True(restored.Success);
            Assert.Empty(restored.State.Live!.Protocols!.Ignored);
            Assert.Equal(3, restored.State.Live.Protocols.Unmatched.Length);
            Assert.Equal(3, scans);
            Assert.Empty(Start().Inspect(Empty, false).Ignored);
            Assert.Empty(rig.Calls);
            Assert.Empty(rig.Packets);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void UndoOnlyRemovesNewModelsEvenIfAnotherWriterUpdatedTheList()
    {
        var folder = TestDirectory.CreateRoot();
        try
        {
            var absent = Path.Join(folder.FullName, "absent");
            var store = new IgnoredDeviceStore(folder.FullName);
            InventoryEntry[] entries = [Entry(), new(new(0xBCDE, 1))];
            var source = new ProtocolDiagnostics(new(absent, absent), () => entries, folder.FullName, store);
            var keys = source.Inspect(Empty, false).Unmatched.Select(d => d.Key).ToImmutableArray();
            new IgnoredDeviceStore(folder.FullName).Update([new("BCDE:0001", "Other")], [], out _);
            Assert.Equal(Outcome.Applied, source.Ignore(new(keys), out var added));
            Assert.Equal("ABCD:4321", Assert.Single(added));
            using var hidden = JsonDocument.Parse(File.ReadAllBytes(source.Export()));
            Assert.Empty(hidden.RootElement.EnumerateArray());
            Assert.Equal(Outcome.Applied, source.Restore(new(added)));
            using var visible = JsonDocument.Parse(File.ReadAllBytes(source.Export()));
            Assert.Equal("ABCD", Assert.Single(visible.RootElement.EnumerateArray()).GetProperty("vid").GetString());
            Assert.Equal("BCDE:0001", Assert.Single(store.Load()).Id);
        }
        finally { folder.Delete(true); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RestoreDuringMaintenanceOrAfterDisconnectNeverReplaysOldCandidates(bool paused)
    {
        var folder = TestDirectory.CreateRoot();
        try
        {
            int scans = 0;
            InventoryEntry[] devices = [Entry()];
            var absent = Path.Join(folder.FullName, "absent");
            var source = new ProtocolDiagnostics(new(absent, absent), () => { scans++; return devices; },
                folder.FullName, new(folder.FullName));
            var key = Single(source).Key;
            Assert.Equal(Outcome.Applied, source.Ignore(new([key]), out var ids));
            var snapshot = Empty with { GlobalMaintenance = paused };
            if (!paused) { devices = []; source.ReadCards(); }
            Assert.Empty(source.Inspect(snapshot, false).Unmatched);
            if (paused) Assert.Equal(Outcome.PolicyDisabled, source.Ignore(new([key]), out _));
            Assert.Equal(Outcome.Applied, source.Restore(new(ids)));
            var state = source.Inspect(snapshot, false);
            Assert.Empty(state.Ignored);
            Assert.Empty(state.Unmatched);
            Assert.Empty(Exported(source, state).EnumerateArray());
            Assert.Empty(source.Inspect(Empty, false).Unmatched);
            Assert.Equal(paused ? 1 : 2, scans);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public async Task ReloadRetainsLastGoodListAndReportsLockedWithoutReplacingDamagedData()
    {
        var folder = TestDirectory.CreateRoot();
        try
        {
            var absent = Path.Join(folder.FullName, "absent");
            var store = new IgnoredDeviceStore(folder.FullName);
            var source = new ProtocolDiagnostics(new(absent, absent), () => new[] { Entry() }, folder.FullName, store);
            using var rig = new LiveControlRig();
            using var client = new UnifiedLiveHubClient(rig.Client, true, protocols: source);
            Assert.Empty((await client.PullAsync()).Live!.Protocols!.Ignored);
            store.Update([new("1111:2222", "Other")], [], out _);
            Assert.Single((await client.ExecuteAsync(new ReloadProtocolPacks())).State.Live!.Protocols!.Ignored);
            var file = Path.Join(folder.FullName, "ignored-devices.json");
            var damaged = File.ReadAllText(file).Replace("\"version\":1", "\"version\":3");
            File.WriteAllText(file, damaged);
            var state = (await client.ExecuteAsync(new ReloadProtocolPacks())).State.Live!.Protocols!;
            Assert.True(state.IgnoreListUnavailable);
            var previous = Assert.Single(state.Ignored);
            var key = Assert.Single(state.Unmatched).Key;
            var reply = await client.ExecuteAsync(new IgnoreUnmatchedDevices([key]));
            Assert.Equal(Outcome.Locked, reply.Outcome);
            Assert.Contains("未能保存", reply.Message);
            Assert.Equal(Outcome.Locked, (await client.ExecuteAsync(new RestoreIgnoredDevices([previous.Id]))).Outcome);
            Assert.Equal(damaged, File.ReadAllText(file));
            Assert.Empty(rig.Calls);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void BothEntryPointsShareSelectionAndRefreshFromTheLocalReply()
    {
        var sheet = Ui("MainWindow.Report.cs");
        Assert.Contains("ignoreOnly: true", sheet);
        Assert.Contains("IsChecked = ignoreOnly && devices.Length == 1", sheet);
        Assert.Contains("Send(new IgnoreUnmatchedDevices(keys))", sheet);
        Assert.Contains("SnapshotChanged += Observe", sheet);
        Assert.Contains("ignore.IsEnabled = false", sheet);
        var commands = Ui("Commands.cs");
        Assert.Contains("RestoreIgnoredDevices(addedIds)", commands);
        Assert.Contains("seconds: 6", commands);
        Assert.Contains("Refresh(settled: WriteQueue.Everything)", commands);
        var safety = Ui("HardwareSession.cs");
        Assert.Contains("!overview.Ignored.IsDefaultOrEmpty", safety);
        Assert.Contains("overview.Ignored.Length > 5 ? new ScrollViewer { MaxHeight = 200", safety);
        Assert.Contains("RestoreIgnoredDevices([device.Id])", safety);
        Assert.Contains("RestoreIgnoredDevices([.. overview.Ignored.Select(d => d.Id)])", safety);
    }

    [Fact]
    public async Task ImportedRecognitionRemovesUnknownAndOnlyProvidesReadOnlySummary()
    {
        var folder = TestDirectory.CreateRoot();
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
            var source = new ProtocolDiagnostics(new(packs + "-absent", packs), () => new[] { Entry() },
                folder.FullName, new(folder.FullName));
            var device = Single(source);
            Assert.Equal(Outcome.Applied, source.Ignore(new([device.Key]), out _));
            Assert.Empty(source.Inspect(Empty, false).Unmatched);
            var importer = new ProtocolPackImport(_ => Task.FromResult<string?>(input), packs);
            var preview = await importer.PickAndPreviewAsync(default);
            Assert.True(preview.Valid);
            Assert.Equal(Outcome.Applied, await importer.ImportAsync(preview, default));
            var recognized = source.Inspect(Empty, true);
            Assert.Empty(recognized.Unmatched);
            Assert.Single(recognized.Ignored);
            Assert.Equal(1, recognized.Exact);
            Assert.Equal("Exact", Assert.Single(Exported(source, recognized).EnumerateArray()).GetProperty("matchStatus").GetString());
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
