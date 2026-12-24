using System.Diagnostics;
using UniHub.Adapter.PlatformSensors;

namespace UniHub.Adapter.Telemetry.Tests;

public sealed class BoardBenefitTests
{
    private const string Granite = "AMD Ryzen 9 9950X3D 16-Core Processor";
    private const string Raptor = "13th Gen Intel(R) Core(TM) i9-13900K";
    private static readonly BoardIdentity Msi = new("MSI", "MS-7E48", PcSystemType: "1");
    private static readonly BoardIdentity Other = new("Other", "Desktop", PcSystemType: "1");
    private static readonly Sample Enabled = new(Elevated: true, PawnIoRunning: true);
    private static CpuIdentity Ryzen(string name = Granite, int signature = 0xB40F40) =>
        new("AuthenticAMD", signature, name, 0, true, false);
    private static CpuIdentity Intel(string name = Raptor, int signature = 0xB0671) =>
        new("GenuineIntel", signature, name, 0x41, true, false);
    private static PlatformIdentity Platform(BoardIdentity board, CpuIdentity cpu) => new(board, cpu.Brand, cpu);
    private static Dictionary<string, Metric> Metrics(Sample sample) =>
        Assert.IsType<Shared.Telemetry>(Codec.Decode(sample).Value).Metrics.ToDictionary(m => m.Key);

    [Fact]
    public async Task RegistrationIsLazyAndCancellationDoesNotStartAssessment()
    {
        IBoardBenefitSource source = new BoardBenefitSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.AssessAsync(new(true)));
        if (!OperatingSystem.IsWindows())
        {
            var report = await source.AssessAsync(default);
            Assert.Equal(BoardBenefit.None, report.Board);
            Assert.Equal(BoardBenefit.None, report.Cpu);
            Assert.Equal("WindowsRequired", report.CpuReasonCode);
        }
    }

    [Fact]
    public void PreviouslySampledHardwareIsConfirmedWithoutOpeningDrivers()
    {
        var report = Platform(Msi, Ryzen()).Assess();
        Assert.Equal(BoardBenefit.Confirmed, report.Cpu);
        Assert.Equal("RyzenDesktop", report.CpuReasonCode);
        Assert.Equal(["tctl", "package", "ccd.1", "ccd.2"], report.CpuReadings.ToArray());
        Assert.Equal(BoardBenefit.Confirmed, report.Board);
        Assert.Equal("Nct6687", report.BoardReasonCode);
        Assert.Contains("fan.1", report.BoardReadings);
        Assert.Contains("board.system", report.BoardReadings);
    }

    [Theory]
    [InlineData("MSI", "MS-7E48", BoardBenefit.Confirmed, "board.system", "Nct6687")]
    [InlineData("ASRock", "B650M-C", BoardBenefit.Likely, "board.system", "Nct679x")]
    [InlineData("Gigabyte", "X570 AORUS MASTER", BoardBenefit.Likely, "board.ite.temp.1", "Ite")]
    public void UnknownCpuLeavesBoardAvailable(string vendor, string product, BoardBenefit expected,
        string temperature, string reason)
    {
        var platform = Platform(new(vendor, product), Ryzen("AMD EPYC 9654"));
        var report = platform.Assess();
        Assert.Equal(BoardBenefit.None, report.Cpu);
        Assert.Empty(report.CpuReadings);
        Assert.Equal("UnknownCpu", report.CpuReasonCode);
        Assert.Equal(expected, report.Board);
        Assert.Equal(reason, report.BoardReasonCode);
        Assert.Contains(temperature, report.BoardReadings);
        Assert.Contains("fan.1", report.BoardReadings);
        Assert.Same(Enabled, Probe.ReadApprovedCpu(Enabled, platform, _ => throw new InvalidOperationException()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MissingOrUnapprovedBaseboardCannotSuppressSupportedCpu(bool missing)
    {
        var board = missing ? new BoardIdentity(null, null, PcSystemType: "1") : Other;
        var platform = Platform(board, Intel());
        var report = platform.Assess();
        Assert.Equal(BoardBenefit.None, report.Board);
        Assert.Empty(report.BoardReadings);
        Assert.Equal(missing ? "MissingBoardIdentity" : "UnknownBoard", report.BoardReasonCode);
        Assert.Equal(BoardBenefit.Likely, report.Cpu);
        Assert.Equal("IntelDesktop", report.CpuReasonCode);
        Assert.Equal(["board.cpu.package"], report.CpuReadings.ToArray());
        var sample = Probe.ReadApprovedCpu(Enabled, platform, profile =>
            PawnSensors.ReadIntel(profile.CoreDts, a => a == 0x1A2 ? 100u << 16 : 0x80140000u));
        sample = Probe.ReadBoard(sample, board, () => throw new InvalidOperationException(), "", out var reason);
        Assert.Equal("SuperIoUnapproved." + report.BoardReasonCode, reason);
        Assert.Equal(80, Assert.Single(Metrics(sample)).Value.Value);
    }

    [Theory]
    [InlineData("Notebook", false, "MobileOrLaptop")]
    [InlineData("Rackmount", false, "Server")]
    [InlineData("VMware", false, "VirtualMachine")]
    [InlineData("Desktop", true, "VirtualMachine")]
    public void SystemVetoPrecedesBothDirectPaths(string model, bool guest, string reason)
    {
        foreach (var cpu in new[] { Intel(), Ryzen() })
        {
            var platform = Platform(Msi with { SystemModel = model }, cpu with { Guest = guest });
            var report = platform.Assess();
            Assert.Equal(BoardBenefit.None, report.Cpu);
            Assert.Equal(BoardBenefit.None, report.Board);
            Assert.Empty(report.CpuReadings);
            Assert.Empty(report.BoardReadings);
            Assert.Equal(reason, report.BoardReasonCode);
            Assert.Equal(reason, report.CpuReasonCode);
            Assert.Same(Enabled, Probe.ReadApprovedCpu(Enabled, platform, _ => throw new InvalidOperationException()));
            Probe.ReadBoard(Enabled, platform.Board, () => throw new InvalidOperationException(), "", out var denial);
            Assert.Equal($"SuperIoUnapproved.{reason}", denial);
        }
    }

    [Fact]
    public void NoSystemOrAmbiguousProcessorOrInconsistentEvidenceCannotOpenModule()
    {
        PlatformIdentity[] denied =
        [
            Platform(default, Ryzen()), new(Msi, null, Intel()), new(Msi, Granite, Intel()),
            new(Msi, Granite, Ryzen(Granite + " ES")), Platform(Msi, Intel() with { Vendor = "AuthenticAMD" }),
            Platform(Msi, Ryzen() with { HasMsr = false }), Platform(Msi, Intel() with { ThermalFeatures = 1 }),
            Platform(Msi, Ryzen() with { Signature = 0xA60F12 })
        ];
        foreach (var platform in denied)
        {
            Assert.Equal(BoardBenefit.None, platform.Assess().Cpu);
            Assert.Same(Enabled, Probe.ReadApprovedCpu(Enabled, platform, _ => throw new InvalidOperationException()));
        }
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ProfileCannotReplaceDriverAndPrivilegeChecks(bool elevated, bool running)
    {
        var sample = Enabled with { Elevated = elevated, PawnIoRunning = running };
        Assert.Same(sample, Probe.ReadApprovedCpu(sample, Platform(Msi, Ryzen()), _ => throw new InvalidOperationException()));
    }

    [Theory]
    [InlineData("AMD Ryzen 5 1600X Six-Core Processor", 0x800F11, 20)]
    [InlineData("AMD Ryzen 7 1700X Eight-Core Processor", 0x800F11, 20)]
    [InlineData("AMD Ryzen 7 1800X", 0x800F11, 20)]
    [InlineData("AMD Ryzen 7 2700X Eight-Core Processor", 0x800F82, 10)]
    [InlineData("AMD Ryzen 5 1600", 0x800F11, 0)]
    [InlineData("AMD Ryzen 7 1700", 0x800F11, 0)]
    [InlineData("AMD Ryzen 7 2700", 0x800F82, 0)]
    [InlineData("AMD Ryzen 5 2600X", 0x800F82, 0)]
    public void ControlOffsetIsSeparateFromRegisterRangeAndDieTemperature(string name, int signature, int offset)
    {
        var platform = Platform(Other, Ryzen(name, signature));
        Assert.Equal(BoardBenefit.Likely, platform.Assess().Cpu);
        var sample = Probe.ReadApprovedCpu(Enabled, platform, profile => PawnSensors.ReadTemperatures(address =>
        {
            Assert.Equal(0x59800u, address);
            return (952u << 21) | 0x80000;
        }, profile));
        var metrics = Metrics(sample);
        Assert.Equal(70, metrics["tctl"].Value);
        Assert.Equal(offset == 0 ? 1 : 2, metrics.Count);
        if (offset != 0) Assert.Equal(70 - offset, metrics["board.cpu.tdie"].Value);
        Assert.All(metrics.Keys, key => Assert.Contains(key, platform.Assess().CpuReadings));
    }

    [Theory]
    [InlineData("AMD Ryzen 5 3600", 0x870F10, 0x59954, 1)]
    [InlineData("AMD Ryzen 9 3950X", 0x870F10, 0x59954, 2)]
    [InlineData("AMD Ryzen 7 5800X3D", 0xA20F12, 0x59954, 1)]
    [InlineData("AMD Ryzen 9 5950X", 0xA20F10, 0x59954, 2)]
    [InlineData("AMD Ryzen 7 7800X3D", 0xA60F12, 0x59B08, 1)]
    [InlineData("AMD Ryzen 9 7950X3D", 0xA60F12, 0x59B08, 2)]
    [InlineData("AMD Ryzen 7 9800X3D", 0xB40F40, 0x59B08, 1)]
    [InlineData(Granite, 0xB40F40, 0x59B08, 2)]
    public void OnlyPopulatedCcdAddressesAreRead(string name, int signature, uint first, int count)
    {
        var platform = Platform(Other, Ryzen(name, signature));
        List<uint> reads = [];
        var sample = Probe.ReadApprovedCpu(Enabled, platform, profile => PawnSensors.ReadTemperatures(address =>
        {
            reads.Add(address);
            return address == 0x59800 ? 480u << 21 : 0x800 | 832u;
        }, profile));
        Assert.Equal(count == 2 ? [0x59800u, first, first + 4] : new[] { 0x59800u, first }, reads);
        var metrics = Metrics(sample);
        Assert.Equal(count + 1, metrics.Count);
        Assert.Equal(60, metrics["tctl"].Value);
        Assert.Equal(55, metrics["ccd.1"].Value);
        Assert.All(metrics.Keys, key => Assert.Contains(key, platform.Assess().CpuReadings));
    }

    [Theory]
    [InlineData("AMD Ryzen 9 9950X3D ES")]
    [InlineData("AMD Ryzen 9 9950X3D 16-Core Processor QS")]
    [InlineData("AMD Engineering Sample")]
    [InlineData("AMD Ryzen 9 9950X3D2")]
    [InlineData("AMD Ryzen 9 9955HX3D")]
    [InlineData("AMD EPYC 9755")]
    [InlineData("AMD Ryzen Threadripper 9980X")]
    [InlineData("AMD Ryzen 9 7950X3D")]
    [InlineData("Intel(R) Xeon(R) Platinum")]
    [InlineData("Intel(R) Core(TM) i9-13900HX")]
    [InlineData("Intel(R) Core(TM) i9-13900K QS")]
    [InlineData("12th Gen Intel(R) Core(TM) i9-13900K")]
    [InlineData("Intel(R) Core(TM) i9-12900K")]
    public void RejectsUnknownMobileServerSampleAndWrongArchitecture(string name)
    {
        var platform = Platform(Other, name.StartsWith("AMD", StringComparison.Ordinal) ? Ryzen(name) : Intel(name));
        Assert.Equal(BoardBenefit.None, platform.Assess().Cpu);
        Assert.Same(Enabled, Probe.ReadApprovedCpu(Enabled, platform, _ => throw new InvalidOperationException()));
    }

    [Theory]
    [InlineData("Intel(R) Core(TM) i7-6700K CPU @ 4.00GHz", 0x506E3, true)]
    [InlineData("Intel(R) Core(TM) i9-9900K CPU @ 3.60GHz", 0x906ED, true)]
    [InlineData("Intel(R) Core(TM) i9-10900K CPU @ 3.70GHz", 0xA0655, true)]
    [InlineData("11th Gen Intel(R) Core(TM) i9-11900K @ 3.50GHz", 0xA0671, true)]
    [InlineData("12th Gen Intel(R) Core(TM) i9-12900K", 0x90672, false)]
    [InlineData(Raptor, 0xB0671, false)]
    [InlineData("13th Gen Intel(R) Core(TM) i5-13400F", 0xB06F2, false)]
    [InlineData("Intel(R) Core(TM) i9-14900K", 0xB0671, false)]
    public void IntelUsesMeasuredTargetAndNeverSubstitutesOneHybridCore(string name, int signature, bool core)
    {
        var platform = Platform(Other, Intel(name, signature));
        List<uint> reads = [];
        var sample = Probe.ReadApprovedCpu(Enabled, platform, p => PawnSensors.ReadIntel(p.CoreDts, address =>
        {
            reads.Add(address);
            return address switch { 0x1A2 => 97u << 16, 0x1B1 => 0x80140000, 0x19C => 0x80200000, _ => null };
        }));
        Assert.Equal(core ? [0x1A2u, 0x1B1u, 0x19Cu] : new[] { 0x1A2u, 0x1B1u }, reads);
        var metrics = Metrics(sample);
        Assert.Equal(77, metrics["board.cpu.package"].Value);
        if (core) Assert.Equal(65, metrics["board.cpu.core"].Value);
        Assert.Equal(platform.Assess().CpuReadings.ToArray(), metrics.Keys);
        Assert.DoesNotContain("tctl", metrics.Keys);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0u)]
    [InlineData(60u << 16)]
    [InlineData(130u << 16)]
    [InlineData(uint.MaxValue)]
    public void MissingOrImplausibleTjMaxStopsBeforeStatus(uint? raw) =>
        Assert.Empty(PawnSensors.ReadIntel(true, a => a == 0x1A2 ? raw : throw new InvalidOperationException()));

    [Theory]
    [InlineData(null)]
    [InlineData(0u)]
    [InlineData(0x00140000u)]
    [InlineData(0x80640000u)]
    [InlineData(0x80800000u)]
    [InlineData(uint.MaxValue)]
    public void BothDtsStatusRegistersRequireValidAndPlausibleReadings(uint? raw) =>
        Assert.Empty(PawnSensors.ReadIntel(true, a => a == 0x1A2 ? 100u << 16 : raw));

    [Fact]
    public void InvalidPackageCannotBeReplacedWithASingleCore()
    {
        var readings = PawnSensors.ReadIntel(true, a => a switch { 0x1A2 => 100u << 16, 0x19C => 0x80100000, _ => 0u });
        Assert.Equal("board.cpu.core", Assert.Single(Metrics(Enabled with { Sensors = readings })).Key);
        var failed = Probe.ReadApprovedCpu(Enabled, Platform(Msi, Intel()), _ => []);
        Assert.Equal(["board.cpu.package"], Codec.MissingChannels(failed));
    }

    [Theory]
    [InlineData(0x30000u, 61)]
    [InlineData(0x80000u, 61)]
    [InlineData(0xB0000u, 61)]
    [InlineData(0x20000u, 110)]
    public void AmdRangeSelectorsDoNotStack(uint selector, int expected) =>
        Assert.Equal(expected, PawnSensors.Temperature((880u << 21) | selector));

    [Fact]
    public void PowerRejectsJumpStaleUnitCorruptionAndTooShortIntervals()
    {
        const uint units = 16 << 8;
        long second = Stopwatch.Frequency;
        var sampler = new PawnSensors.EnergySampler();
        Assert.Null(sampler.Sample(units, 1, 0));
        Assert.Null(sampler.Sample(units, 600 * 65536 + 1, second));
        Assert.Equal(80, sampler.Sample(units, 680 * 65536 + 1, second * 2));
        Assert.Null(PawnSensors.PackagePower(units, 100, 200, TimeSpan.FromMilliseconds(1)));
        Assert.Null(PawnSensors.PackagePower(units, 100, 6553600, TimeSpan.FromSeconds(31)));
        Assert.Null(PawnSensors.PackagePower(20 << 8, 200, 100, TimeSpan.FromSeconds(30)));
        Assert.Null(PawnSensors.PackagePower(units, uint.MaxValue, 65535, TimeSpan.FromSeconds(1)));
        Assert.Null(PawnSensors.PackagePower(uint.MaxValue, 100, 6553600, TimeSpan.FromSeconds(1)));
    }
}
