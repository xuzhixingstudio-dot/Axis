using System.Collections.Immutable;
using System.Net;
using System.Runtime.CompilerServices;
using UniHub.Core.Firmware;
using UniHub.Core.Setup;
using UniHub.UI;
using static UniHub.Shared.BoardSetupPhase;

namespace UniHub.Core.Tests;

public sealed class BoardSetupTests
{
    private static string Source(string name, [CallerFilePath] string source = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(source)!, "../..", name)).ReplaceLineEndings("\n");

    private static readonly BoardBenefitReport Dual = new(BoardBenefit.Confirmed, ["cpu.tctl", "cpu.power"], "supported",
        BoardBenefit.Likely, ["vrm", "fan.1"], "likely");
    private static FirmwareDownloadResult Verified => new(true, Path.Combine(SetupDownload.DirectoryPath, SetupRelease.FileName),
        VerifiedSigner: SetupRelease.Publisher) { VerifiedSha256 = SetupRelease.Current.Digest };

    private sealed class Machine : IBoardSetupPlatform, IBoardBenefitSource, IFirmwareDownloader, IProgress<BoardSetupStatus>
    {
        public bool IsPortable { get; set; }
        public DaemonServiceState ServiceState { get; set; } = DaemonServiceState.NotInstalled;
        internal BoardObservation Observation = new(DaemonServiceState.NotInstalled);
        internal BoardBenefitReport Report = Dual;
        internal BoardSetupPhase Exit = Starting;
        internal FirmwareDownloadResult Download = Verified;
        internal int Downloads, Installs, Enables;
        internal readonly List<BoardSetupPhase> Events = [];
        internal readonly BoardSetup Setup;
        internal TaskCompletionSource? Wait;
        internal readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Machine() => Setup = new(this, this, (_, _, _) => Task.FromResult(Observation), () => this);
        public Task<BoardBenefitReport> AssessAsync(CancellationToken token) => Task.FromResult(Report);
        public Task<BoardSetupPhase> InstallAsync(FirmwareDownloadResult result, CancellationToken token)
        {
            Installs++;
            Events.Add(Setup.Status.Phase);
            return Task.FromResult(Exit);
        }
        public Task<BoardSetupPhase> EnableServiceAsync(CancellationToken token)
        {
            Enables++;
            Events.Add(Setup.Status.Phase);
            return Task.FromResult(Exit);
        }
        public async Task<FirmwareDownloadResult> DownloadAsync(FirmwareDirectDownload tool,
            IProgress<FirmwareDownloadProgress> progress, CancellationToken token)
        {
            Downloads++;
            Started.TrySetResult();
            progress.Report(new(FirmwareDownloadPhase.Downloading, 10, 20));
            if (Wait != null) await Wait.Task.WaitAsync(token);
            return Download;
        }
        public Task<bool> OpenAsync(FirmwareDirectDownload tool, FirmwareDownloadResult result, bool launch) =>
            throw new InvalidOperationException("Never launch via the downloader");
        void IProgress<BoardSetupStatus>.Report(BoardSetupStatus value) => Events.Add(value.Phase);
        internal async Task Prepare()
        {
            Assert.Equal(Offer, (await Setup.RefreshAsync(default)).Phase);
            Assert.Equal(ReadyToInstall, (await Setup.PrepareAsync(this, default)).Phase);
        }
    }

    [Fact]
    public void FixedReleaseAndCertificateAreBoundTogether()
    {
        var r = SetupRelease.Current;
        Assert.Equal(new Version(2, 2, 0), r.Version);
        Assert.Equal(3410960, r.Size);
        Assert.Equal("1f519a22e47187f70a1379a48ca604981c4fcf694f4e65b734aaa74a9fba3032", r.Digest);
        Assert.Equal("8166CB6A0B4D058ECF5E499193E3EE74F1DA7B3AAA6FDE89CA2111E61F0AF792", r.Certificate);
        Assert.True(r.Approved);
        Assert.False((r with { Certificate = new string('0', 64) }).Approved);
        Assert.False((r with { Version = new Version(3, 0, 0) }).Approved);
        Assert.False(r.Matches(new MemoryStream(new byte[r.Size])));
        Assert.False(r.Matches(new MemoryStream(new byte[r.Size - 1])));
    }

    [Fact]
    public void DowngradesAndRevokedBuildsAreRejected()
    {
        Assert.False(SetupRelease.AcceptVersion(new(2, 1, 9), []));
        Assert.False(SetupRelease.AcceptVersion(new(2, 2, 0), [new(2, 2, 0)]));
        Assert.True(SetupRelease.AcceptVersion(new(2, 2, 0), [new(2, 1, 9)]));
    }

    [Fact]
    public void FirstHopAndAssetRedirectStaySeparateFromFirmware()
    {
        var tool = SetupDownload.Tool;
        Assert.Equal("github.com", SetupDownload.Policy.ValidateDownload(tool).Host);
        Assert.True(SetupDownload.Policy.AllowedDownloadUri(new("https://release-assets.githubusercontent.com/a?sig=x"), tool));
        Assert.Throws<InvalidDataException>(() => FirmwareCatalog.ValidateDownload(tool));
        Assert.Throws<InvalidDataException>(() => SetupDownload.Policy.ValidateDownload(FirmwareDownloaderTests.Example));
    }

    [Theory]
    [InlineData("http://github.com/a")]
    [InlineData("https://github.com.example.org/a")]
    [InlineData("https://github.com:8443/a")]
    [InlineData("https://name@github.com/a")]
    [InlineData("https://release-assets.githubusercontent.com/a#extra")]
    public void RejectsUnapprovedOrigins(string url)
    {
        var tool = SetupDownload.Tool with { Url = url };
        Assert.Throws<InvalidDataException>(() => SetupDownload.Policy.ValidateDownload(tool));
        Assert.False(SetupDownload.Policy.AllowedDownloadUri(new Uri(url), tool));
    }

    private sealed class Redirects : HttpMessageHandler
    {
        internal readonly List<string> Hosts = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Hosts.Add(request.RequestUri!.Host);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect)
            {
                Headers = { Location = new(Hosts.Count == 1 ? "https://release-assets.githubusercontent.com/a" : "https://example.org/evil") }
            });
        }
    }

    [Fact]
    public async Task DownloaderChecksEveryRedirectBeforeSending()
    {
        var folder = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N")));
        try
        {
            var redirects = new Redirects();
            using var http = new HttpClient(redirects);
            var download = new FirmwareDownloader(http, new WindowsAuthenticodeVerifier(), folder.FullName, (_, _) => false, SetupDownload.Policy);
            var result = await download.DownloadAsync(SetupDownload.Tool, new FirmwareDownloaderTests.ProgressLog(), default);
            Assert.Equal("RedirectBlocked", result.ErrorCode);
            Assert.True(result.ShouldFallbackToWeb);
            Assert.Equal(["github.com", "release-assets.githubusercontent.com"], redirects.Hosts);
            Assert.Empty(folder.GetFileSystemInfos());
        }
        finally { folder.Delete(); }
    }

    [Fact]
    public void HelperMustBeAtExactFixedLocation()
    {
        var root = Path.GetFullPath("UniHub");
        var name = ProtectedDeployment.Helper;
        Assert.True(ProtectedDeployment.AtLocation(Path.Combine(root, name), root, name));
        Assert.False(ProtectedDeployment.AtLocation(Path.Combine(root + "-portable", name), root, name));
        Assert.False(ProtectedDeployment.AtLocation(Path.Combine(root, "..", name), root, name));
        Assert.False(ProtectedDeployment.AtLocation(name, ".", name));
        Assert.False(ProtectedDeployment.AtLocation(null, root, name));
    }

    [Fact]
    public void ReparsePointOrMissingParentIsRejected()
    {
        var folder = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N")));
        try
        {
            ProtectedDeployment.CheckParents(folder);
            var link = new DirectoryInfo(Path.Combine(folder.FullName, "link"));
            Assert.Throws<InvalidDataException>(() => ProtectedDeployment.CheckParents(link));
            if (OperatingSystem.IsWindows())
            {
                // Creating symlinks may require privilege on the ordinary Windows test account.
                Assert.Contains("FileAttributes.ReparsePoint", Source("src/UniHub.Core/Setup/EProtectedDeployment.cs"));
                return;
            }
            link.CreateAsSymbolicLink(folder.FullName);
            try { Assert.Throws<InvalidDataException>(() => ProtectedDeployment.CheckParents(link)); }
            finally { link.Delete(); }
        }
        finally { folder.Delete(); }
    }

    [Fact]
    public void SetupFilesMustStillMatchTheInstalledManifestBeforeElevation()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var lines = new List<string>();
            foreach (var name in new[] { "UniHub.SetupHelper.exe", "UniHub.SetupHelper.dll", "UniHub.SetupHelper.runtimeconfig.json",
                         "UniHub.SetupHelper.deps.json", "install-daemon.ps1", "uninstall-daemon.ps1" })
            {
                var bytes = System.Text.Encoding.ASCII.GetBytes(name);
                File.WriteAllBytes(Path.Combine(root.FullName, name), bytes);
                lines.Add($"{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))}  {name}");
            }
            File.WriteAllLines(Path.Combine(root.FullName, "UniHub.SetupHelper.sha256"), lines);
            ProtectedDeployment.VerifySetupFiles(root.FullName);
            File.AppendAllText(Path.Combine(root.FullName, "UniHub.SetupHelper.exe"), "changed");
            Assert.Throws<InvalidDataException>(() => ProtectedDeployment.VerifySetupFiles(root.FullName));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void AbandonedSetupStageIsOutsideInstalledTree()
    {
        var installation = new DirectoryInfo(Path.GetFullPath("UniHub"));
        var stage = ProtectedDeployment.NewStagePath(installation);
        Assert.Equal(installation.Parent!.FullName, stage.Parent!.FullName);
        Assert.Matches(@"^\.UniHub-Setup-[0-9a-f]{32}$", stage.Name);
        Assert.NotEqual(stage.FullName, ProtectedDeployment.NewStagePath(installation).FullName);
    }

    [Fact]
    public void CleanupRetriesTransientLocksAndStopsOnUnsafePaths()
    {
        int attempts = 0;
        ProtectedDeployment.CleanupStage(() =>
        {
            if (++attempts == 1) throw new IOException();
        });
        Assert.Equal(2, attempts);
        attempts = 0;
        ProtectedDeployment.CleanupStage(() => { attempts++; throw new InvalidDataException("UnsafePath"); });
        Assert.Equal(1, attempts);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3010)]
    [InlineData(1641)]
    public void PersistentCleanupFailurePreservesInstallerResult(int code)
    {
        int attempts = 0;
        int Run()
        {
            try { return ProtectedDeployment.InstallerExitCode(code); }
            finally
            {
                ProtectedDeployment.CleanupStage(() => { attempts++; throw new UnauthorizedAccessException(); });
            }
        }
        Assert.Equal(code, Run());
        Assert.Equal(4, attempts);
    }

    [Fact]
    public void StageAclAndReverificationPrecedeInteractiveLaunch()
    {
        var acl = Source("src/UniHub.Core/Setup/EProtectedDeployment.cs");
        Assert.Contains("security.SetAccessRuleProtection(true, false)", acl);
        Assert.Contains("new[] { Administrators, SystemSid }", acl);
        Assert.Contains("ValidateAcl(stage, staging: true)", acl);
        Assert.Contains("ValidateAcl(stage.Parent!)", acl);
        var helper = Source("src/UniHub.SetupHelper/Program.cs");
        Assert.Contains("ProtectedDeployment.CleanupStage(", helper);
        Assert.Contains("3010 or 1641 => RestartRequired", Source("src/UniHub.Core/Setup/EWindowsBoardSetup.cs"));
        var verify = helper.IndexOf("release.Verify(locked)", StringComparison.Ordinal);
        Assert.Contains("FileMode.CreateNew", acl);
        var copy = helper.IndexOf("ProtectedDeployment.CreateInstaller(path)", StringComparison.Ordinal);
        Assert.True(copy > 0 && copy < verify);
        Assert.True(verify > 0 && verify < helper.IndexOf("Run(Command(path, stage.FullName", StringComparison.Ordinal));
        Assert.Contains("TokenImpersonationLevel.Anonymous", helper);
        Assert.Contains("info.Environment.Clear()", helper);
        Assert.Contains("File.Delete(path)", helper);
        Assert.DoesNotContain("silent", helper, StringComparison.OrdinalIgnoreCase);
        var trust = Source("src/UniHub.Core/Setup/ESetupTrust.cs");
        Assert.Contains("WinVerifyTrust(-1, ref action, ref data) != 0", trust);
        Assert.Contains("chain.CounterCount < 1", trust);
        Assert.Contains("SHA256.HashData(der)", trust);
    }

    [Fact]
    public void CannotSubstitutePathPublisherOrHashAtLaunch()
    {
        Assert.True(SetupDownload.Matches(Verified));
        Assert.Null(SetupDownload.ReadVerified(Verified with { LocalPath = Path.GetFullPath("elsewhere.exe") }));
        Assert.Null(SetupDownload.ReadVerified(Verified with { VerifiedSigner = "Other" }));
        Assert.Null(SetupDownload.ReadVerified(Verified with { VerifiedSha256 = new string('1', 64) }));
    }

    [Fact]
    public async Task PortableNeverDownloadsOrElevates()
    {
        var m = new Machine { IsPortable = true };
        var status = await m.Setup.RefreshAsync(default);
        Assert.True(status.IsPortable);
        Assert.False(status.ServiceCanEnable);
        await m.Setup.PrepareAsync(m, default);
        await m.Setup.InstallAsync(default);
        await m.Setup.EnableServiceAsync(default);
        Assert.Equal((0, 0, 0), (m.Downloads, m.Installs, m.Enables));
    }

    [Fact]
    public async Task RecheckDeploymentAfterPreparing()
    {
        var m = new Machine();
        await m.Prepare();
        m.IsPortable = true;
        await m.Setup.InstallAsync(default);
        Assert.Equal(0, m.Installs);
    }

    [Theory]
    [InlineData(BoardBenefit.None, BoardBenefit.None, NoBenefit)]
    [InlineData(BoardBenefit.None, BoardBenefit.Likely, Offer)]
    [InlineData(BoardBenefit.Confirmed, BoardBenefit.None, Offer)]
    public async Task IndependentGains(BoardBenefit cpu, BoardBenefit board, BoardSetupPhase expected)
    {
        var m = new Machine { Report = Dual with { Cpu = cpu, Board = board } };
        var s = await m.Setup.RefreshAsync(default);
        Assert.Equal(expected, s.Phase);
        Assert.Equal(m.Report, s.BenefitReport);
        if (expected == NoBenefit) await m.Setup.PrepareAsync(m, default);
        await m.Setup.InstallAsync(default);
        Assert.Equal((0, 0), (m.Downloads, m.Installs));
    }

    [Theory]
    [InlineData("Network", Failed)]
    [InlineData("Cancelled", Cancelled)]
    [InlineData("HashMismatch", Untrusted)]
    [InlineData("SignatureVerificationFailed", Untrusted)]
    [InlineData("RedirectBlocked", Untrusted)]
    public async Task FailedDownloadNeverBecomesAnInstaller(string error, BoardSetupPhase phase)
    {
        var m = new Machine { Download = new(false, ErrorCode: error) };
        await m.Setup.RefreshAsync(default);
        Assert.Equal(phase, (await m.Setup.PrepareAsync(m, default)).Phase);
        await m.Setup.InstallAsync(default);
        Assert.Equal(0, m.Installs);
        Assert.Contains("https://pawnio.eu/", Source("src/UniHub.Core/Setup/EBoardSetup.cs"));
        Assert.Contains("Open(setup.OpenOfficialSite)", Source("src/UniHub.UI/MainWindow.BoardSetup.cs"));
    }

    [Fact]
    public async Task DuplicateClickCannotQueueElevationAndCancellationEndsDownload()
    {
        var m = new Machine { Wait = new() };
        await m.Setup.RefreshAsync(default);
        using var cancel = new CancellationTokenSource();
        var pending = m.Setup.PrepareAsync(m, cancel.Token);
        await m.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(Downloading, (await m.Setup.InstallAsync(default)).Phase);
        cancel.Cancel();
        Assert.Equal(Cancelled, (await pending).Phase);
        Assert.Equal(0, m.Installs);
    }

    [Theory]
    [InlineData(Cancelled, Cancelled)]
    [InlineData(Untrusted, Untrusted)]
    [InlineData(Failed, Failed)]
    [InlineData(RestartRequired, RestartRequired)]
    [InlineData(Starting, Failed)]
    public async Task HelperExitAloneNeverProvesSuccess(BoardSetupPhase exit, BoardSetupPhase expected)
    {
        var m = new Machine { Exit = exit };
        await m.Prepare();
        Assert.Contains(Downloading, m.Events);
        Assert.Equal(expected, (await m.Setup.InstallAsync(default)).Phase);
        Assert.Contains(Installing, m.Events);
        await m.Setup.InstallAsync(default);
        Assert.Equal(1, m.Installs);
    }

    [Fact]
    public async Task DriverInstallationRequiresSeparateServiceActionAndNewReading()
    {
        var m = new Machine();
        await m.Prepare();
        m.Observation = new(DaemonServiceState.Running);
        var status = await m.Setup.InstallAsync(default);
        Assert.Equal(Offer, status.Phase);
        Assert.True(status.ServiceCanEnable);
        Assert.Equal(0, m.Enables);
        m.ServiceState = DaemonServiceState.Running;
        m.Observation = new(DaemonServiceState.Running, true, true);
        Assert.Equal(Running, (await m.Setup.EnableServiceAsync(default)).Phase);
        Assert.Contains(Starting, m.Events);
        await m.Setup.EnableServiceAsync(default);
        Assert.Equal(1, m.Enables);
    }

    [Theory]
    [InlineData(DaemonServiceState.Stopped, false, false, Offer, true)]
    [InlineData(DaemonServiceState.NotInstalled, false, false, Offer, true)]
    [InlineData(DaemonServiceState.Running, false, true, Failed, false)]
    [InlineData(DaemonServiceState.Running, true, false, NoReadings, false)]
    [InlineData(DaemonServiceState.Running, true, true, Running, false)]
    public async Task ServicePipeAndReadingsAreIndependent(DaemonServiceState service, bool connected, bool readings,
        BoardSetupPhase phase, bool enable)
    {
        var m = new Machine { ServiceState = service, Observation = new(DaemonServiceState.Running, connected, readings) };
        var s = await m.Setup.RefreshAsync(default);
        Assert.Equal(phase, s.Phase);
        Assert.Equal(enable, s.ServiceCanEnable);
        Assert.Equal(service != DaemonServiceState.NotInstalled, s.ServiceInstalled);
        Assert.Equal(service, m.Setup.ServiceState);
    }

    [Theory]
    [InlineData(Failed, Failed)]
    [InlineData(Untrusted, Untrusted)]
    [InlineData(Cancelled, Cancelled)]
    [InlineData(Starting, Failed)]
    public async Task FailedOrUnconfirmedServiceStartDoesNotReportSuccess(BoardSetupPhase exit, BoardSetupPhase expected)
    {
        var m = new Machine { Exit = exit, ServiceState = DaemonServiceState.Stopped, Observation = new(DaemonServiceState.Running) };
        await m.Setup.RefreshAsync(default);
        Assert.Equal(expected, (await m.Setup.EnableServiceAsync(default)).Phase);
        Assert.Equal(1, m.Enables);
        Assert.Equal(0, m.Installs);
    }

    [Fact]
    public async Task StoppedDriverRequiresRestartAndBadDriverFailsClosed()
    {
        var m = new Machine { Observation = new(DaemonServiceState.Stopped) };
        Assert.Equal(RestartRequired, (await m.Setup.RefreshAsync(default)).Phase);
        m.Observation = new(DaemonServiceState.Unknown);
        Assert.Equal(Untrusted, (await m.Setup.RefreshAsync(default)).Phase);
    }

    [Fact]
    public void UnrelatedOldAndFutureSamplesAreNotSuccess()
    {
        long now = TimeProvider.System.GetTimestamp();
        bool Has(string key, long stamp)
        {
            var telemetry = new Telemetry("sample", [new(key, "sensor", 37, "C", 0)], stamp);
            var board = new Device("board", "sample", DeviceCategory.System, "board", "board",
                ImmutableDictionary<CapabilityId, Slot>.Empty.Add(telemetry.Id, new(telemetry, Access.Read)));
            var snapshot = new HubSnapshot(ImmutableDictionary<string, Device>.Empty.Add("board", board),
                [], [], null, null, false, false, []);
            return WindowsBoardSetup.HasReadings(snapshot, Dual, now);
        }
        Assert.True(Has("cpu.tctl", now));
        Assert.True(Has("vrm", now));
        Assert.False(Has("nvme", now));
        Assert.False(Has("board.chip", now));
        Assert.False(Has("cpu.tctl", now + 1));
        Assert.False(Has("vrm", now - 3 * TimeProvider.System.TimestampFrequency));
    }

    [Theory]
    [InlineData(DaemonServiceState.NotInstalled, false, false)]
    [InlineData(DaemonServiceState.Stopped, false, true)]
    [InlineData(DaemonServiceState.Running, false, true)]
    [InlineData(DaemonServiceState.Running, true, false)]
    [InlineData(DaemonServiceState.Unknown, false, true)]
    public void AttentionSeparatesOptOutFromBrokenService(DaemonServiceState service, bool connected, bool warning) =>
        Assert.Equal(warning, Loc.SetupAttention(service, connected));

    private static readonly long Now = 10 * TimeProvider.System.TimestampFrequency;
    private static readonly BoardSetupStatus PortableOffer = new(Offer, BoardBenefit.Confirmed, Dual, false, false, true);
    private static Metric Temp(string key) => new(key, "sensor", 42.6m, "°C", 1);
    private static HubSnapshot Sample(params Metric[] metrics)
    {
        var data = new Telemetry("sample", [.. metrics], Now);
        var board = new Device("board", "sample", DeviceCategory.System, "board", "board",
            ImmutableDictionary<CapabilityId, Slot>.Empty.Add(data.Id, new(data, Access.Read)));
        return new(ImmutableDictionary<string, Device>.Empty.Add(board.Id, board), [], [], null, null, false, false, [])
        {
            Live = new([]) { Unified = true, ServiceState = DaemonServiceState.NotInstalled, DaemonConnected = true }
        };
    }

    private static Metric? Summary(HubSnapshot snapshot, long? now = null) =>
        UiPolicy.SummaryTemperature(snapshot.Devices["board"], snapshot.Live, now ?? Now);

    [Fact]
    public void PortableConsoleReadingWinsOverSetupOfferOnAllThreeSurfaces()
    {
        var snapshot = Sample(Temp("cpu.tctl"));
        var sensors = UiPolicy.BoardTelemetry(snapshot, Now);
        Assert.Equal(42.6m, Summary(snapshot)!.Value);
        Assert.Equal(BoardSource.Connected, sensors.Source);
        Assert.False(sensors.ServiceWarning);
        Assert.Equal("传感器已连接", Loc.BoardLabel(sensors, PortableOffer).Zh);
        var message = Loc.BoardSummary(sensors, PortableOffer);
        Assert.Contains(Loc.SetupConnected.Text, message);
        Assert.DoesNotContain(Loc.SetupInstalledCopy.Text, message);
        var view = Source("src/UniHub.UI/MainWindow.BoardSetup.cs");
        Assert.Contains("Loc.BoardLabel(sensors, boardSetup?.Status)", view);
        Assert.Contains("Loc.BoardSummary(sensors, status)", view);
        Assert.Contains("Loc.BoardSummary(sensors, boardSetup.Status)", view);
        Assert.DoesNotContain("主板温度未开启", Source("src/UniHub.UI/Loc.BoardSetup.cs"));
    }

    [Fact]
    public void PortableCopyCanUseAnExistingService()
    {
        var snapshot = Sample(Temp("board.system"));
        snapshot = snapshot with { Live = snapshot.Live! with { ServiceState = DaemonServiceState.Running } };
        var sensors = UiPolicy.BoardTelemetry(snapshot, Now);
        Assert.Equal(BoardSource.Service, sensors.Source);
        Assert.Equal(Loc.BackgroundService, Loc.BoardLabel(sensors, PortableOffer with { Phase = Running, ServiceInstalled = true }));
        Assert.False(sensors.ServiceWarning);
    }

    [Fact]
    public void InstalledServiceWithoutBoardDataDoesNotPromptPortableUserToEnableItAgain()
    {
        var snapshot = Sample(Temp("nvme"));
        snapshot = snapshot with { Live = snapshot.Live! with { ServiceState = DaemonServiceState.Running } };
        var sensors = UiPolicy.BoardTelemetry(snapshot, Now);
        Assert.Equal(Loc.SetupWaiting, Loc.BoardLabel(sensors, PortableOffer with { ServiceInstalled = true }));
    }

    [Theory]
    [InlineData("cpu.tctl")]
    [InlineData("tctl")]
    [InlineData("cpu.tdie")]
    [InlineData("cpu.pkg")]
    [InlineData("cpu.ccd1")]
    [InlineData("cpu.ccd.1.tdie")]
    [InlineData("ccd.2")]
    [InlineData("board.cpu.package")]
    [InlineData("board.cpu.core")]
    [InlineData("board.cpu.tdie")]
    public void LocalCpuOnlyDoesNotPromiseBoardTemperature(string key)
    {
        var snapshot = Sample(Temp(key));
        snapshot = snapshot with { Live = snapshot.Live! with { DaemonConnected = false } };
        var sensors = UiPolicy.BoardTelemetry(snapshot, Now * 2);
        Assert.Equal(BoardSource.Local, sensors.Source);
        Assert.Equal(BoardSensorPresence.Cpu, sensors.Fresh);
        Assert.Equal(Loc.SetupLocal, Loc.BoardLabel(sensors, PortableOffer));
        Assert.Contains(Loc.SetupOnly.Format(Loc.SetupCpuTemp.Text), Loc.BoardSummary(sensors, PortableOffer));
    }

    [Theory]
    [InlineData("board.temp1")]
    [InlineData("board.temp.system")]
    [InlineData("vrm.mos")]
    [InlineData("board.ite.temp.1")]
    [InlineData("board.auxtin.0")]
    [InlineData("board.peci.0")]
    [InlineData("board.cpu")]
    [InlineData("motherboard.temperature")]
    [InlineData("VRM")]
    [InlineData("pch")]
    [InlineData("chipset.temp")]
    [InlineData("system1")]
    public void BoardReadingsAreRecognizedWithoutCpu(string key)
    {
        var snapshot = Sample(Temp(key));
        var sensors = UiPolicy.BoardTelemetry(snapshot, Now);
        Assert.Equal(BoardSensorPresence.Board, sensors.Fresh);
        Assert.Equal(key, Summary(snapshot)!.Key);
        Assert.Contains(Loc.SetupOnly.Format(Loc.BoardTemperatures.Text), Loc.BoardSummary(sensors, PortableOffer));
    }

    [Theory]
    [InlineData("fan.1", 0, false)]
    [InlineData("fan.chipset", 500, false)]
    [InlineData("board.fan1.rpm", 800, false)]
    [InlineData("pump.1", 1800, true)]
    public void SpeedsWithoutTemperatureIdentifyOnlyTheirOwnChannel(string key, int rpm, bool pump)
    {
        var snapshot = Sample(new Metric(key, "speed", rpm, "RPM", 0, rpm == 0 ? "0 RPM" : null));
        var sensors = UiPolicy.BoardTelemetry(snapshot, Now);
        Assert.Equal(pump ? BoardSensorPresence.Pump : BoardSensorPresence.Fan, sensors.Fresh);
        Assert.Contains(Loc.SetupOnly.Format((pump ? Loc.SetupPumpSpeed : Loc.SetupSpeed).Text), Loc.BoardSummary(sensors, PortableOffer));
        Assert.Null(Summary(snapshot));
    }

    [Theory]
    [InlineData("nvme")]
    [InlineData("nvme.1")]
    [InlineData("nvmeWarning")]
    [InlineData("nvmeCritical.1")]
    [InlineData("ssd.temp")]
    [InlineData("board.temp.nvme")]
    [InlineData("board.tempWarning")]
    [InlineData("board.temp.critical")]
    [InlineData("cpu.tctl.threshold")]
    [InlineData("cpu.ccd1Max")]
    [InlineData("system.limit")]
    [InlineData("gpu.temperature")]
    [InlineData("board.chip")]
    [InlineData("bios")]
    [InlineData("ddr5")]
    [InlineData("cpu.power", "W")]
    [InlineData("package", "W")]
    [InlineData("cpu.tctl", "W")]
    [InlineData("fan.1", "%")]
    [InlineData("fan.1.max", "RPM")]
    [InlineData("gpu.fan", "RPM")]
    [InlineData("nvme", "RPM")]
    public void UnrelatedOrLimitValuesNeverCountAsSensorsOrSummary(string key, string unit = "°C")
    {
        var snapshot = Sample(Temp(key) with { Unit = unit });
        var sensors = UiPolicy.BoardTelemetry(snapshot, Now);
        Assert.Equal(BoardSource.None, sensors.Source);
        Assert.False(sensors.HasReadings);
        Assert.Null(Summary(snapshot));
        Assert.Equal(Loc.SetupInstalledCopy, Loc.BoardLabel(sensors, PortableOffer));
        Assert.Equal(Loc.SetupAvailable, Loc.BoardLabel(sensors, PortableOffer with { IsPortable = false }));
        Assert.Equal(Loc.SetupWaiting, Loc.BoardLabel(sensors, PortableOffer with { Phase = Running }));
    }

    [Fact]
    public void OutOfRangeOrFailedMeasurementsDoNotCount()
    {
        var snapshot = Sample(Temp("cpu.tctl") with { Status = "Unavailable" }, Temp("board.system") with { Value = 255 },
            new("fan.1", "fan", 65535, "RPM", 0), new("pump.1", "pump", -1, "RPM", 0),
            new("fan.2", "fan", 0, "RPM", 0, "Unavailable"));
        Assert.Equal(BoardSource.None, UiPolicy.BoardTelemetry(snapshot, Now).Source);
        Assert.Null(Summary(snapshot));
    }

    [Fact]
    public void FailedBoardProbeDoesNotHideFreshCpuReadingInTheSameSlot()
    {
        var snapshot = Sample(Temp("cpu.tctl"), Temp("board.system") with { Status = "Unavailable" });
        var board = snapshot.Devices["board"];
        var slot = board.Capabilities[CapabilityId.Telemetry] with { Health = Health.Degraded };
        board = board with { Capabilities = board.Capabilities.SetItem(CapabilityId.Telemetry, slot) };
        snapshot = snapshot with { Devices = snapshot.Devices.SetItem(board.Id, board) };
        Assert.Equal(BoardSensorPresence.Cpu, UiPolicy.BoardTelemetry(snapshot, Now).Fresh);
        Assert.Equal("cpu.tctl", Summary(snapshot)!.Key);
    }

    [Theory]
    [InlineData(false, HandleState.Acquired)]
    [InlineData(true, HandleState.Maintenance)]
    [InlineData(true, HandleState.Released)]
    public void InactiveBoardCannotSupplyLiveSummary(bool connected, HandleState handle)
    {
        var snapshot = Sample(Temp("board.system"));
        var board = snapshot.Devices["board"] with { Connected = connected, Handle = handle };
        snapshot = snapshot with { Devices = snapshot.Devices.SetItem(board.Id, board) };
        Assert.Equal(BoardSource.Stale, UiPolicy.BoardTelemetry(snapshot, Now).Source);
        Assert.Null(Summary(snapshot));
    }

    [Fact]
    public void OtherCategoriesCannotSupplyBoardReadings()
    {
        var snapshot = Sample(Temp("cpu.tctl"), new("fan.1", "fan", 1200, "RPM", 0));
        var gpu = snapshot.Devices["board"] with { Category = DeviceCategory.Gpu };
        snapshot = snapshot with { Devices = snapshot.Devices.SetItem(gpu.Id, gpu) };
        Assert.Equal(BoardSource.None, UiPolicy.BoardTelemetry(snapshot, Now).Source);
        Assert.Equal(42.6m, Summary(snapshot)!.Value);
    }

    [Fact]
    public void FocusPrefersCpuThenBoardAndSkipsDrivesAndThresholds()
    {
        var readings = new[] { Temp("nvmeWarning"), Temp("nvme"), Temp("cpu.tctl.max"), Temp("board.system") };
        Assert.Equal("board.system", Summary(Sample(readings))!.Key);
        Assert.Equal("cpu.pkg", Summary(Sample([.. readings, Temp("cpu.pkg")]))!.Key);
        var full = Sample([.. readings, Temp("cpu.ccd1"), Temp("cpu.tctl"), new("fan.1", "fan", 700, "RPM", 0)]);
        Assert.Equal("cpu.tctl", Summary(full)!.Key);
        var sensors = UiPolicy.BoardTelemetry(full, Now);
        Assert.Equal(BoardSensorPresence.Cpu | BoardSensorPresence.Board | BoardSensorPresence.Fan, sensors.Fresh);
        Assert.Contains("UiPolicy.SummaryTemperature(d, state.Live", Source("src/UniHub.UI/Focus.cs"));
    }

    [Fact]
    public void StaleOrFutureDaemonSampleCannotBePresentedAsFresh()
    {
        var snapshot = Sample(Temp("cpu.tctl"));
        var expiry = Now + 3 * TimeProvider.System.TimestampFrequency;
        Assert.True(UiPolicy.BoardTelemetry(snapshot, expiry - TimeProvider.System.TimestampFrequency / 1000).HasReadings);
        foreach (var now in new[] { expiry, Now - 1 })
        {
            var sensors = UiPolicy.BoardTelemetry(snapshot, now);
            Assert.False(sensors.HasReadings);
            Assert.Equal(Loc.SetupExpired, Loc.BoardLabel(sensors, PortableOffer));
            Assert.Null(Summary(snapshot, now));
        }
    }

    [Fact]
    public void LostServiceKeepsCachedDataSeparateFromLocalReadingsAndRecovers()
    {
        var snapshot = Sample(Temp("board.temp"));
        var offline = snapshot.Live! with { ServiceState = DaemonServiceState.Running, DaemonConnected = false };
        var stale = snapshot with { Live = offline with { StaleSince = DateTimeOffset.UnixEpoch } };
        var cached = UiPolicy.BoardTelemetry(stale, Now);
        Assert.Equal(BoardSource.Stale, cached.Source);
        Assert.True(cached.ServiceWarning);
        Assert.Null(Summary(stale));
        Assert.Equal(BoardSource.Disconnected, UiPolicy.BoardTelemetry(Sample() with { Live = stale.Live }, Now).Source);
        var local = UiPolicy.BoardTelemetry(snapshot with { Live = offline }, Now);
        Assert.Equal(BoardSource.Local, local.Source);
        Assert.True(local.ServiceWarning);
        var recovered = UiPolicy.BoardTelemetry(snapshot with { Live = offline with { DaemonConnected = true } }, Now);
        Assert.Equal(BoardSource.Service, recovered.Source);
        Assert.False(recovered.ServiceWarning);
        Assert.Contains("if (sensors.ServiceWarning)", Source("src/UniHub.UI/MainWindow.BoardSetup.cs"));
    }

    [Fact]
    public void UnchangedSetupStillRebuildsForAvailabilitySourceAndExpiryOnly()
    {
        var binder = new Binder();
        var snapshot = Sample(Temp("nvme"));
        var now = Now;
        List<BoardSource> renders = [];
        binder.Region(() => (PortableOffer, UiPolicy.BoardTelemetry(snapshot, now)),
            () => renders.Add(UiPolicy.BoardTelemetry(snapshot, now).Source));
        snapshot = Sample(Temp("cpu.tctl"));
        binder.Refresh();
        snapshot = Sample(Temp("cpu.tctl") with { Value = 50m });
        binder.Refresh();
        snapshot = Sample(Temp("board.system"));
        binder.Refresh();
        snapshot = snapshot with { Live = snapshot.Live! with { ServiceState = DaemonServiceState.Running } };
        binder.Refresh();
        now += 3 * TimeProvider.System.TimestampFrequency;
        binder.Refresh();
        Assert.Equal([BoardSource.None, BoardSource.Connected, BoardSource.Connected, BoardSource.Service, BoardSource.Stale], renders);
        var view = Source("src/UniHub.UI/MainWindow.BoardSetup.cs");
        Assert.Contains("Area(() => (page, boardSetup.Status, BoardState)", view);
        Assert.Contains("Area(() => (boardSetup.Status, BoardState)", view);
    }

    [Theory]
    [InlineData("portable", DaemonServiceState.NotInstalled)]
    [InlineData("src/UniHub.Host/bin/Release", DaemonServiceState.Running)]
    public async Task LiveTemperatureCannotAuthorizeInstallationOutsideProtectedRoot(string folder, DaemonServiceState driver)
    {
        var root = Path.GetFullPath("Program Files/UniHub");
        var executable = Path.GetFullPath(Path.Combine(folder, "UniHub.Host.exe"));
        var machine = new Machine
        {
            IsPortable = !ProtectedDeployment.AtLocation(executable, root, "UniHub.Host.exe"),
            Observation = new(driver, true, true)
        };
        var status = await machine.Setup.RefreshAsync(default);
        var sensors = UiPolicy.BoardTelemetry(Sample(Temp("cpu.tctl")), Now);
        Assert.Equal(Loc.SetupConnected, Loc.BoardLabel(sensors, status));
        Assert.True(status.IsPortable);
        Assert.False(status.ServiceCanEnable);
        await machine.Setup.PrepareAsync(machine, default);
        await machine.Setup.InstallAsync(default);
        await machine.Setup.EnableServiceAsync(default);
        Assert.Equal((0, 0, 0), (machine.Downloads, machine.Installs, machine.Enables));
    }

    [Fact]
    public void UpgradeRemovalDoesNotInheritAndRegistrationIsIdempotent()
    {
        var recipe = Source("installer/UniHub.iss");
        Assert.Contains("""Name: "removeservice"; Description: "{cm:RemoveService}"; Flags: unchecked dontinheritcheck; Check: CanRemoveDaemon""", recipe);
        Assert.Contains("Flags: unchecked checkedonce; Check: not DaemonInstalled", recipe);
        Assert.Contains("if DaemonWasRunning or WizardIsTaskSelected('service') then", recipe);
        var script = Source("scripts/install-daemon.ps1");
        Assert.Contains("$existing.State -notin 'Stopped','Running','Start Pending'", script);
        Assert.Contains("if ((Get-Service UniHubDaemon -ErrorAction Stop).Status -eq 'Stopped')", script);
        Assert.Contains("$existing.StartName -ne 'LocalSystem'", script);
    }

    [Fact]
    public void EveryPhaseIsBilingualAndThemeBacked()
    {
        foreach (var phase in Enum.GetValues<BoardSetupPhase>())
        {
            var word = Loc.SetupMessage(new(phase, BoardBenefit.Likely, Dual, false, false, false));
            Assert.Matches(@"[\u3400-\u9fff]", word.Zh);
            Assert.DoesNotMatch(@"[\u3400-\u9fff]", word.En);
            Assert.NotEmpty(word.En);
        }
        var view = Source("src/UniHub.UI/MainWindow.BoardSetup.cs");
        Assert.DoesNotMatch("\"#?[0-9a-fA-F]{6,8}\"", view);
        Assert.Contains("WindowTheme.StyleDialog", view);
        Assert.Contains("P.Muted", view);
        Assert.Contains("Open(setup.OpenInstalledApps)", view);
        Assert.Contains("Official", Loc.SetupRisk.Zh);
        Assert.Contains("Unrestricted", Loc.SetupRisk.En);
        Assert.Contains("个别游戏平台可能要求更新或停用它", Loc.SetupRisk.Zh);
        Assert.Contains("在应用内安装驱动和启用后台服务", Loc.SetupPortable.Zh);
        Assert.Contains("display existing readings", Loc.SetupPortable.En);
        Assert.Contains("!ReadOnly && !s.IsPortable && s.Benefit != BoardBenefit.None", view);
    }
}
