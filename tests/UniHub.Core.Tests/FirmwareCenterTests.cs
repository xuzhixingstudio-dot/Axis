using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using UniHub.Core.Firmware;

namespace UniHub.Core.Tests;

public sealed class FirmwareCenterTests
{
    private static string Root([CallerFilePath] string path = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "../.."));
    private static FirmwareCatalog Catalog => FirmwareCatalog.Load(Root());
    private static string CatalogText => File.ReadAllText(Path.Combine(Root(), "protocols/firmware/catalog.json"));

    [Fact]
    public void EveryOfficialChannelIsValidatedAndBilingual()
    {
        var channels = Catalog.Channels;
        Assert.True(channels.Length >= 10);
        Assert.Equal(channels.Length, channels.DistinctBy(c => c.Id).Count());
        Assert.Equal(Enum.GetValues<FirmwareChannelKind>(), channels.Select(c => c.Kind).Distinct().Order());
        foreach (var c in channels)
        {
            Assert.Equal("https", c.Url.Scheme);
            Assert.Equal(c.Url, FirmwareCatalog.ValidateUrl(c.Url.OriginalString));
            Assert.Matches(@"[\u3400-\u9fff]", c.TitleZh);
            Assert.Matches(@"[\u3400-\u9fff]", c.StepsZh);
            Assert.DoesNotMatch(@"[\u3400-\u9fff]", c.TitleEn + c.StepsEn);
        }
    }

    [Fact]
    public void OnlyReviewedToolsOfferDirectDownloads()
    {
        Assert.Equal(["logitech-support", "razer-pointer"],
            Catalog.Channels.Where(c => c.DirectDownload != null).Select(c => c.Id).Order());
    }

    [Fact]
    public void LogitechOffersThePinnedOnboardToolAndKeepsFirmwareOnTheSupportPage()
    {
        var channel = Catalog.Channels.Single(c => c.Id == "logitech-support");
        Assert.Equal("https://support.logi.com/", channel.Url.AbsoluteUri);
        Assert.Contains("官方网页", channel.StepsZh);
        Assert.Contains("Official Page", channel.StepsEn);
        var tool = Assert.IsType<FirmwareDirectDownload>(channel.DirectDownload);
        Assert.Equal("OnboardMemoryManager_2.5.358.exe", tool.FileName);
        Assert.Equal("https://download01.logi.com/web/ftp/pub/techsupport/gaming/" + tool.FileName, tool.Url);
        Assert.Equal("download01.logi.com", Assert.Single(tool.AllowedHosts));
        Assert.Equal("exe", tool.Kind);
        Assert.Equal("Logitech Inc", Assert.Single(tool.ExpectedSigners!));
        Assert.Equal(67108864L, tool.MaxBytes);
        Assert.Equal("CF9888C01FE9EC84E9B20346C300C0D9E809779421FAB3898562750B5BE0314A", tool.ExpectedSha256);
    }

    [Theory]
    [InlineData(0x00E6)]
    [InlineData(0x00E5)]
    public void ViperReceiverAndWiredMouseOfferThePinnedStandaloneUpdater(int pid)
    {
        var channel = Assert.IsType<FirmwareChannel>(Catalog.Match(DeviceFor(DeviceCategory.Pointer, "unknown"),
            new(0x1532, (ushort)pid)));
        Assert.Equal("razer-pointer", channel.Id);
        Assert.Equal("https://mysupport.razer.com/app/answers/detail/a_id/4166", channel.Url.AbsoluteUri);
        foreach (var steps in new[] { channel.StepsZh, channel.StepsEn })
        {
            Assert.Contains("RZ01-0563", steps);
            Assert.Contains("v1.04.01_r1", steps);
        }
        var tool = Assert.IsType<FirmwareDirectDownload>(channel.DirectDownload);
        Assert.Equal("ViperV4Pro_00E600E5_FirmwareUpdater_v1.04.01_r1.exe", tool.FileName);
        Assert.Equal("https://dl.razerzone.com/drivers/ViperV4Pro/win/D00937B5E998B0489F3D98DAD62F9B2F/" + tool.FileName, tool.Url);
        Assert.Equal("dl.razerzone.com", Assert.Single(tool.AllowedHosts));
        Assert.False(FirmwareCatalog.AllowedDownloadUri(channel.Url, tool));
        Assert.Equal("exe", tool.Kind);
        Assert.Equal(67108864L, tool.MaxBytes);
        Assert.Equal("ADEE072A5CE007923E545B8B9885C1E5AA8593651B94AE449EE8A43A218E9DF9", tool.ExpectedSha256);
    }

    [Fact]
    public void ViperPublisherMustMatchTheFullCommonNameOrOrganization()
    {
        var signers = Catalog.Channels.Single(c => c.Id == "razer-pointer").DirectDownload!.ExpectedSigners!;
        Assert.Equal("Razer USA Ltd.", Assert.Single(signers));
        string? Match(string subject) => WindowsAuthenticodeVerifier.MatchPublisher(new X500DistinguishedName(subject), signers);
        Assert.Equal("Razer USA Ltd.", Match("CN=Razer USA Ltd."));
        Assert.Equal("Razer USA Ltd.", Match("O=Razer USA Ltd."));
        Assert.Null(Match("CN=Razer USA Ltd. Tools, OU=Razer USA Ltd."));
    }

    [Theory]
    [InlineData("download01.logi.com", "download01.logi.com.example")]
    [InlineData("download01.logi.com", "other.download01.logi.com")]
    [InlineData("download01.logi.com", "download02.logi.com")]
    [InlineData("dl.razerzone.com", "dl.razerzone.com.example")]
    [InlineData("dl.razerzone.com", "other.dl.razerzone.com")]
    [InlineData("dl.razerzone.com", "razerzone.com")]
    public void CatalogCannotApproveOtherDownloadHosts(string approved, string host)
    {
        // Change both the URL and the catalog allowlist. The compiled list must still reject it.
        var json = CatalogText.Replace(approved, host);
        Assert.Throws<InvalidDataException>(() => FirmwareCatalog.Parse(Encoding.UTF8.GetBytes(json)));
    }

    private const string M10sUrl = "https://www.sony.com/electronics/support/monitors-sdm-series/sdm-27q10s";
    private const string M10s2Url = "https://www.sony.com/electronics/support/monitors-sdm-series/sdm-27q102";
    private const string HeadsetUrl = "https://www.sony.com/electronics/support/audio-support/wh-g910n/downloads";

    [Theory]
    [InlineData("SDM-27Q102", null, M10s2Url)]
    [InlineData("SDM27Q102", null, M10s2Url)]
    [InlineData("SDM27Q102*30", null, M10s2Url)]
    [InlineData("SNY0838", null, M10s2Url)]
    [InlineData("INZONE M10S II", null, M10s2Url)]
    [InlineData("Sony INZONE M10S II", null, M10s2Url)]
    [InlineData("unknown", "SNY0838", M10s2Url)]
    [InlineData("Sony INZONE M10S OLED", "SNY0838", M10s2Url)]
    [InlineData("SDM-27Q10S", null, M10sUrl)]
    [InlineData("SDM27Q10S", null, M10sUrl)]
    [InlineData("INZONE M10S", null, M10sUrl)]
    [InlineData("Sony INZONE M10S OLED", null, M10sUrl)]
    public void MonitorSupportMatchesTheExactUsbFirmware(string model, string? edid, string url)
    {
        var channel = Assert.IsType<FirmwareChannel>(Catalog.Match(DeviceFor(DeviceCategory.Display, model),
            edid == null ? null : new(DisplayEdid: edid)));
        Assert.Equal(url, channel.Url.AbsoluteUri);
        Assert.Equal(url == M10s2Url ? "inzone-display-m10s2" : "inzone-display-m10s", channel.Id);
        Assert.Equal(FirmwareChannelKind.SupportPage, channel.Kind);
        Assert.Null(channel.DirectDownload);
        foreach (var steps in new[] { channel.StepsZh, channel.StepsEn })
        {
            Assert.Contains(url == M10s2Url ? "SDM-27Q102.bin" : "SDM-27Q10S.bin", steps);
            Assert.DoesNotContain(url == M10s2Url ? "SDM-27Q10S.bin" : "SDM-27Q102.bin", steps);
        }
        Assert.Contains("U 盘根目录", channel.StepsZh);
        Assert.Contains("无需在电脑安装驱动或 INZONE Hub", channel.StepsZh);
        Assert.Contains("USB drive", channel.StepsEn);
        Assert.Contains("No PC driver or INZONE Hub", channel.StepsEn);
    }

    [Theory]
    [InlineData("unknown", "054C:0FA8")]
    [InlineData("WH-G910N", "target")]
    [InlineData("Sony INZONE H9 II", "target")]
    public void HeadsetSupportUsesModelDownloadsAndExplainsBothApps(string model, string id)
    {
        var channel = Assert.IsType<FirmwareChannel>(Catalog.Match(DeviceFor(DeviceCategory.Audio, model) with { Id = id }));
        Assert.Equal("inzone-headset", channel.Id);
        Assert.Equal(HeadsetUrl, channel.Url.AbsoluteUri);
        Assert.Equal(FirmwareChannelKind.SupportPage, channel.Kind);
        Assert.Null(channel.DirectDownload);
        Assert.Contains("蓝牙", channel.StepsZh);
        Assert.Contains("Bluetooth", channel.StepsEn);
        foreach (var steps in new[] { channel.StepsZh, channel.StepsEn })
        {
            Assert.Contains("Sony | Sound Connect", steps);
            Assert.Contains("INZONE Hub", steps);
        }
    }

    [Fact]
    public void SimilarSonyModelNumbersAndUnrelatedReceiversDoNotMatch()
    {
        var catalog = Catalog;
        Assert.Null(catalog.Match(DeviceFor(DeviceCategory.Display, "SDM-27Q1020")));
        Assert.Null(catalog.Match(DeviceFor(DeviceCategory.Display, "SDM-27Q10SX")));
        Assert.Null(catalog.Match(DeviceFor(DeviceCategory.Audio, "WH-G910NX")));
        Assert.Null(catalog.Match(DeviceFor(DeviceCategory.Audio, "WH-G910N"), new(0x054C, 0x0FA9)));
    }

    [Theory]
    [InlineData("http://gearlink.asus.com/")]
    [InlineData("file:///C:/Windows/calc.exe")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ms-msdt:/id")]
    [InlineData("https://untrusted.example/")]
    [InlineData("https://gearlink.asus.com.other.example/")]
    [InlineData("https://other.gearlink.asus.com/")]
    [InlineData("https://gearlink.asus.com./")]
    [InlineData("https://gearlink.asus.com:443/")]
    [InlineData("https://gearlink.asus.com@evil.example/")]
    [InlineData("https://user@gearlink.asus.com/")]
    [InlineData("https://gearlink.asus.com/ --flag")]
    [InlineData("https://gearlink.asus.com/%0a--flag")]
    [InlineData("https://gearlink.asus.com/\r\n")]
    [InlineData("https://gearlink.asus.com/\u202eexe")]
    [InlineData("https://gearlink.asus.com/../file")]
    [InlineData("https://gearlink.asus.com/?next=https://evil.example")]
    [InlineData("https://gearlink.asus.com/\\server")]
    [InlineData("https://gearlink.asus.com/#x")]
    public void BadUrlRejectsTheEntireCatalog(string url)
    {
        var json = CatalogText.Replace("\"https://gearlink.asus.com/\"", System.Text.Json.JsonSerializer.Serialize(url));
        Assert.Throws<InvalidDataException>(() => FirmwareCatalog.Parse(Encoding.UTF8.GetBytes(json)));
    }

    [Theory]
    [InlineData("rog-gear-link", "razer-pointer")]
    [InlineData("web-updater", "shell")]
    [InlineData("0B05", "ZZZZ")]
    [InlineData("1C7D", "00001")]
    [InlineData("Keyboard", "Keyboard ")]
    [InlineData("ROG Gear Link keyboard update", "bad\\u0001label")]
    public void BadMetadataIsRejected(string source, string replacement) =>
        Assert.Throws<InvalidDataException>(() => FirmwareCatalog.Parse(Encoding.UTF8.GetBytes(CatalogText.Replace(source, replacement))));

    [Fact]
    public void LoadingRejectsTraversalNetworkAndLinkedParentsOrFiles()
    {
        Assert.Throws<InvalidDataException>(() => FirmwareCatalog.Load(Path.Combine(Root(), "src", "..")));
        Assert.Throws<InvalidDataException>(() => FirmwareCatalog.Load("//remote/share"));
        if (OperatingSystem.IsWindows()) return; // Creating symbolic links may require elevation.
        var root = Directory.CreateTempSubdirectory("unihub-firmware-");
        try
        {
            var folder = root.CreateSubdirectory("protocols/firmware");
            File.CreateSymbolicLink(Path.Combine(folder.FullName, "catalog.json"), Path.Combine(Root(), "protocols/firmware/catalog.json"));
            Assert.Throws<InvalidDataException>(() => FirmwareCatalog.Load(root.FullName));
            var link = Path.Combine(root.FullName, "other");
            Directory.CreateSymbolicLink(link, Root());
            Assert.Throws<InvalidDataException>(() => FirmwareCatalog.Load(link));
        }
        finally { root.Delete(true); }
    }

    [Theory]
    [InlineData(DeviceCategory.Keyboard, 0x0B05, 0x1C7D, "gearlink.asus.com")]
    [InlineData(DeviceCategory.Pointer, 0x1532, 0x00E5, "mysupport.razer.com")]
    [InlineData(DeviceCategory.Pointer, 0x1532, 0x00E6, "mysupport.razer.com")]
    [InlineData(DeviceCategory.Audio, 0x054C, 0x0FA8, "www.sony.com")]
    [InlineData(DeviceCategory.Gpu, 0x10DE, 0x2B87, "www.nvidia.com")]
    [InlineData(DeviceCategory.Pointer, 0x046D, 0x1234, "support.logi.com")]
    public void MatchesAuthoritativeHardware(DeviceCategory category, int vid, int pid, string host)
    {
        var device = DeviceFor(category, "unknown");
        Assert.Equal(host, Catalog.Match(device, new((ushort)vid, (ushort)pid))?.Url.Host);
    }

    [Theory]
    [InlineData(0x0451, 0xACE1)]
    [InlineData(0x3679, 0x0001)]
    [InlineData(0x18D1, 0xD002)]
    [InlineData(0x1532, 0x9999)]
    public async Task BlockedOrContradictoryIdCannotUseModelFallback(int vid, int pid)
    {
        var hub = new RecordingHub(DeviceFor(DeviceCategory.Pointer, "Razer Viper V4 Pro"));
        var center = new FirmwareUpdateCoordinator(Catalog, hub, _ => new((ushort)vid, (ushort)pid));
        await Assert.ThrowsAsync<InvalidOperationException>(() => center.PrepareUpdate("target", hub.State));
        Assert.Empty(hub.Commands);
    }

    [Fact]
    public void MatchesBoardAndCommunityKeyboard()
    {
        var catalog = Catalog;
        Assert.Equal(FirmwareChannelKind.BiosFlash, catalog.Match(DeviceFor(DeviceCategory.System, "MS-7E48"))?.Kind);
        Assert.Equal("usevia.app", catalog.Match(DeviceFor(DeviceCategory.Keyboard, "QMK custom"))?.Url.Host);
        Assert.Null(catalog.Match(DeviceFor(DeviceCategory.Keyboard, "VIABLE")));
        Assert.Null(catalog.Match(DeviceFor(DeviceCategory.Pointer, "QMK custom")));
        Assert.Equal("razer-pointer", catalog.Match(DeviceFor(DeviceCategory.Pointer, "unknown") with { Id = "1532:00E6" })?.Id);
        Assert.Null(catalog.Match(DeviceFor(DeviceCategory.Keyboard, "QMK custom") with { Id = "VID_18D1&PID_D002" }));
    }

    [Fact]
    public async Task RealSandboxReleasesOnlyTheSelectedDeviceAndPullsItBack()
    {
        using var client = new MockHubClient();
        var center = new FirmwareUpdateCoordinator(Catalog, client);
        var snapshot = await client.PullAsync();
        var entries = center.Entries(snapshot);
        Assert.Equal(snapshot.Devices.Values.Count(d => d.Connected && d.Category != DeviceCategory.Session), entries.Length);
        foreach (var id in new[] { "mouse", "he", "headset", "monitor", "gpu", "system" })
            Assert.NotNull(entries.Single(e => e.DeviceId == id).Channel);
        Assert.Equal(M10sUrl, entries.Single(e => e.DeviceId == "monitor").Channel?.Url.AbsoluteUri);
        Assert.Equal(HeadsetUrl, (await center.PrepareUpdate("headset", snapshot)).AbsoluteUri);
        var paused = await client.PullAsync();
        Assert.Equal(HandleState.Released, paused.Devices["headset"].Handle);
        Assert.Equal(HandleState.Acquired, paused.Devices["monitor"].Handle);
        await Assert.ThrowsAsync<InvalidOperationException>(() => center.PrepareUpdate("mouse", paused));
        await Assert.ThrowsAsync<InvalidOperationException>(() => center.CompleteAndVerify("mouse", paused));
        var result = await center.CompleteAndVerify("headset", paused);
        Assert.Equal(FirmwareVerification.Unchanged, result.Verification);
        Assert.Equal(HandleState.Acquired, (await client.PullAsync()).Devices["headset"].Handle);
    }

    [Theory]
    [InlineData("1.3.0.0", FirmwareVerification.Updated)]
    [InlineData("1.2.1.0", FirmwareVerification.Unchanged)]
    [InlineData(null, FirmwareVerification.Pending)]
    public async Task ComparesOnlyThePostResumePull(string? next, FirmwareVerification expected)
    {
        var hub = new RecordingHub(Mouse("1.2.1.0"));
        var center = new FirmwareUpdateCoordinator(Catalog, hub);
        var url = await center.PrepareUpdate("target", hub.State);
        Assert.Equal("https://mysupport.razer.com/app/answers/detail/a_id/4166", url.AbsoluteUri);
        Assert.Equal("1.2.1.0", center.Session.Baseline?.Version);
        Assert.True(center.Session.SafeToUpdate);
        hub.AfterResume = Mouse(next);
        var result = await center.CompleteAndVerify("target", hub.State);
        Assert.Equal(expected, result.Verification);
        Assert.Equal(next, result.CurrentVersion);
        Assert.False(result.SafeToUpdate);
        Assert.Null(result.UpdatingDeviceId);
        Assert.Equal(2, hub.Pulls);
        Assert.Equal<HubCommand>([new SetReleased("target", true), new SetReleased("target", false)], hub.Commands);
    }

    private static Device Board() => DeviceFor(DeviceCategory.System, "MS-7E48",
        new Telemetry("CIM", [new("bios", "BIOS", 20260101, "yyyyMMdd", 0, "BIOS 1.A0 2026-01-01")]),
        new FanCurve([], [], ""));

    [Fact]
    public async Task CoolingIsRestoredBeforeReleaseAndBaselineContainsOnlyTheVersion()
    {
        var hub = new RecordingHub(Board());
        var center = new FirmwareUpdateCoordinator(Catalog, hub);
        Assert.Equal("www.msi.com", (await center.PrepareUpdate("target", hub.State)).Host);
        Assert.Equal<HubCommand>([new Write("target", new RestoreAuto()), new SetReleased("target", true)], hub.Commands);
        Assert.Equal("1.A0", center.Session.Baseline?.Version);
        Assert.True(center.Session.SafeToUpdate);
        Assert.True(Assert.Single(center.Entries(hub.State)) is { ThermalReturned: true, HandleReleased: true });
        var paused = hub.State.Devices["target"] with { Capabilities = Board().Capabilities.Remove(CapabilityId.FanCurve) };
        var projected = hub.State with { Devices = hub.State.Devices.SetItem("target", paused) };
        Assert.True(Assert.Single(center.Entries(projected)) is { ThermalReturned: true, ThermalRequired: true });
        var gpu = new RecordingHub(DeviceFor(DeviceCategory.Gpu, "GIGABYTE AORUS",
            new Telemetry("NVML · GPU · VBIOS 99.88.77 · other", []), new GpuPowerLimit(400, new(100, 500, 1))));
        var graphics = new FirmwareUpdateCoordinator(Catalog, gpu);
        Assert.Equal("www.gigabyte.com", (await graphics.PrepareUpdate("target", gpu.State)).Host);
        Assert.Equal("99.88.77", graphics.Session.Baseline?.Version);
        Assert.Equal(new Write("target", new RestoreAuto()), gpu.Commands[0]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task FailedCoolingOrReleaseNeverReturnsALink(int failAt)
    {
        var hub = new RecordingHub(Board()) { RefuseAt = failAt };
        var center = new FirmwareUpdateCoordinator(Catalog, hub);
        await Assert.ThrowsAsync<InvalidOperationException>(() => center.PrepareUpdate("target", hub.State));
        Assert.False(center.Session.SafeToUpdate);
        Assert.Equal(failAt, hub.Commands.Count);
    }

    [Fact]
    public async Task SuccessfulReplyWithoutReleaseDoesNotAuthorizeNavigation()
    {
        var hub = new RecordingHub(Mouse("1")) { IgnoreRelease = true };
        var center = new FirmwareUpdateCoordinator(Catalog, hub);
        await Assert.ThrowsAsync<InvalidOperationException>(() => center.PrepareUpdate("target", hub.State));
        Assert.False(center.Session.SafeToUpdate);
        Assert.Equal("target", center.Session.UpdatingDeviceId);
        Assert.Equal(FirmwareVerification.Unchanged, (await center.CompleteAndVerify("target", hub.State)).Verification);
    }

    [Fact]
    public async Task ReadOnlyThermalOverrideCannotBeDeclaredSafe()
    {
        var board = Board();
        var fans = board.Find<FanCurve>()! with { TemperatureTarget = 65 };
        var hub = new RecordingHub(board with { Capabilities = board.Capabilities.SetItem(fans.Id, new(fans, Access.Read)) });
        var center = new FirmwareUpdateCoordinator(Catalog, hub);
        await Assert.ThrowsAsync<InvalidOperationException>(() => center.PrepareUpdate("target", hub.State));
        Assert.Empty(hub.Commands);
        Assert.False(center.Session.SafeToUpdate);
    }

    [Fact]
    public async Task MissingBaselineAndDateOnlyBiosAreNeverVersions()
    {
        var hub = new RecordingHub(Mouse(null)) { AfterResume = Mouse("1") };
        var center = new FirmwareUpdateCoordinator(Catalog, hub);
        await center.PrepareUpdate("target", hub.State);
        Assert.Equal(FirmwareVerification.Pending, (await center.CompleteAndVerify("target", hub.State)).Verification);
        var board = new RecordingHub(DeviceFor(DeviceCategory.System, "MS-7E48",
            new Telemetry("CIM", [new("bios", "BIOS", 20260101, "yyyyMMdd", 0, "2026-01-01")])));
        Assert.Null(Assert.Single(center.Entries(board.State)).Version);
    }

    [Fact]
    public async Task OfflineOrAlreadyReleasedDevicesAreNotTakenOver()
    {
        var hub = new RecordingHub(Mouse("1") with { Connected = false });
        var center = new FirmwareUpdateCoordinator(Catalog, hub);
        Assert.Empty(center.Entries(hub.State));
        await Assert.ThrowsAsync<InvalidOperationException>(() => center.PrepareUpdate("target", hub.State));
        var other = new RecordingHub(Mouse("1") with { Handle = HandleState.Released });
        await Assert.ThrowsAsync<InvalidOperationException>(() => new FirmwareUpdateCoordinator(Catalog, other).PrepareUpdate("target", other.State));
        Assert.Empty(hub.Commands);
        Assert.Empty(other.Commands);
    }

    [Fact]
    public async Task FailedResumeCanRetryAndDisconnectedReadbackRemainsPending()
    {
        var hub = new RecordingHub(Mouse("1")) { RefuseAt = 2, AfterResume = Mouse("2") with { Connected = false } };
        var center = new FirmwareUpdateCoordinator(Catalog, hub);
        await center.PrepareUpdate("target", hub.State);
        await Assert.ThrowsAsync<InvalidOperationException>(() => center.CompleteAndVerify("target", hub.State));
        Assert.Equal("target", center.Session.UpdatingDeviceId);
        Assert.False(center.Session.SafeToUpdate);
        var result = await center.CompleteAndVerify("target", hub.State);
        Assert.Equal(FirmwareVerification.Pending, result.Verification);
        Assert.Null(result.CurrentVersion);
    }

    [Fact]
    public void PanelUsesOnlyContractDataAndPaletteTokens()
    {
        var code = File.ReadAllText(Path.Combine(Root(), "src/UniHub.UI/FirmwareCenterPanel.cs"));
        Assert.DoesNotMatch(@"(?i)razer|\brog\b|asus|sony|\bmsi\b|gigabyte|nvidia|logitech|viper|falchion|inzone|godlike|qmk|https?://|UniHub\.Core|Process\.Start", code);
        Assert.DoesNotMatch(@"(?i)(?:#|0x|"")[a-f0-9]{6,8}|Colors\.|FromArgb|FromRgb", code);
        Assert.Contains("center.PrepareUpdate", code);
        Assert.Contains("center.CompleteAndVerify", code);
        Assert.Contains("Launcher.LaunchUriAsync(url)", code);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task DownloadNeedsBothCoolingAndReleaseConfirmation(int refuseAt)
    {
        var hub = new RecordingHub(Board()) { RefuseAt = refuseAt };
        var download = new RecordingDownload(hub);
        var center = new FirmwareUpdateCoordinator(FirmwareDownloaderTests.Catalog(FirmwareDownloaderTests.Example),
            hub, downloader: download);
        var log = new FirmwareDownloaderTests.ProgressLog();
        if (refuseAt > 0)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                center.PrepareAndDownloadAsync("target", hub.State, log, default));
            Assert.False(download.Started);
            Assert.False(center.Session.SafeToUpdate);
            return;
        }
        var result = await center.PrepareAndDownloadAsync("target", hub.State, log, default);
        Assert.Equal(FirmwareDownloadPhase.Releasing, log.Events[0].Phase);
        Assert.Same(result, center.Session.Download);
        Assert.True(download.Started);
        Assert.False(download.Opened);
        Assert.False(await center.OpenDownloadAsync("other", true));
        Assert.True(await center.OpenDownloadAsync("target", true));
        Assert.True(download.Opened);
        await center.CompleteAndVerify("target", hub.State);
        Assert.False(await center.OpenDownloadAsync("target", true));
        Assert.Null(center.Session.Download);
    }

    private sealed class RecordingDownload(RecordingHub hub) : IFirmwareDownloader
    {
        public bool Started, Opened;
        public Task<FirmwareDownloadResult> DownloadAsync(FirmwareDirectDownload tool,
            IProgress<FirmwareDownloadProgress> progress, CancellationToken cancellationToken)
        {
            Assert.Equal<HubCommand>([new Write("target", new RestoreAuto()), new SetReleased("target", true)], hub.Commands);
            Assert.Equal(HandleState.Released, hub.State.Devices["target"].Handle);
            Started = true;
            return Task.FromResult(new FirmwareDownloadResult(true, VerifiedSigner: "Example, Inc."));
        }
        public Task<bool> OpenAsync(FirmwareDirectDownload tool, FirmwareDownloadResult result, bool launch) =>
            Task.FromResult(Opened = true);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MockProgressAndCancellationNeverCreateAFileOrLaunchAnything(bool cancel)
    {
        using var client = new MockHubClient();
        using var cts = new CancellationTokenSource();
        var sandbox = Catalog.WithSimulatedDownloads();
        var center = new FirmwareUpdateCoordinator(sandbox, client, downloader: new SimulatedFirmwareDownloader());
        var state = await client.PullAsync();
        var entries = center.Entries(state);
        Assert.NotNull(entries.Single(e => e.DeviceId == "mouse").Channel?.DirectDownload);
        Assert.Null(entries.Single(e => e.DeviceId == "he").Channel?.DirectDownload);
        var log = new FirmwareDownloaderTests.ProgressLog
        {
            OnReport = p => { if (cancel && p.ReceivedBytes > 0) cts.Cancel(); }
        };
        var result = await center.PrepareAndDownloadAsync("mouse", state, log, cts.Token);
        Assert.Equal(!cancel, result.Success);
        Assert.Null(result.LocalPath);
        Assert.Contains(log.Events, p => p.Phase == FirmwareDownloadPhase.Downloading && p.ReceivedBytes > 0);
        Assert.Equal(cancel ? FirmwareDownloadPhase.Cancelled : FirmwareDownloadPhase.Ready, log.Events[^1].Phase);
        if (!cancel) Assert.Equal("Axis Demo", result.VerifiedSigner);
        Assert.False(await center.OpenDownloadAsync("mouse", true));
        Assert.False(await center.OpenDownloadAsync("mouse", false));
        await center.CompleteAndVerify("mouse", await client.PullAsync());
        Assert.Equal(HandleState.Acquired, (await client.PullAsync()).Devices["mouse"].Handle);
    }

    private static Device Mouse(string? version) => DeviceFor(DeviceCategory.Pointer, "Razer Viper V4 Pro",
        version == null ? [] : [new FirmwareHealth(version, "GET")]);

    private static Device DeviceFor(DeviceCategory category, string model, params Capability[] capabilities) =>
        new("target", "vendor", category, "label", model, capabilities.ToImmutableDictionary(c => c.Id, c => new Slot(c, Access.ReadWrite)));

    private sealed class RecordingHub(Device device) : IHubIpcClient
    {
        public HubSnapshot State { get; private set; } = new(ImmutableDictionary<string, Device>.Empty.Add(device.Id, device),
            [], [], null, null, false, false, []);
        public List<HubCommand> Commands { get; } = [];
        public int Pulls { get; private set; }
        public int RefuseAt { get; init; }
        public bool IgnoreRelease { get; init; }
        public Device? AfterResume { get; set; }

        public ValueTask<HubSnapshot> PullAsync(CancellationToken cancellationToken = default)
        {
            Pulls++;
            if (Commands.LastOrDefault() is SetReleased { Released: false } && AfterResume != null)
                State = State with { Devices = State.Devices.SetItem(AfterResume.Id, AfterResume) };
            return ValueTask.FromResult(State);
        }

        public ValueTask<Reply> ExecuteAsync(HubCommand command, CancellationToken cancellationToken = default)
        {
            Commands.Add(command);
            if (Commands.Count == RefuseAt) return ValueTask.FromResult(new Reply(Outcome.ReadbackMismatch, State, []));
            if (command is SetReleased(var id, var release))
                State = State with { Devices = State.Devices.SetItem(id, State.Devices[id] with
                    { Handle = release && !IgnoreRelease ? HandleState.Released : HandleState.Acquired }) };
            else Assert.IsType<RestoreAuto>(Assert.IsType<Write>(command).Change);
            return ValueTask.FromResult(new Reply(Outcome.Applied, State, []));
        }
    }
}
