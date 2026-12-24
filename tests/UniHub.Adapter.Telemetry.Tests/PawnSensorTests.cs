using System.ComponentModel;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using UniHub.Adapter.PlatformSensors;

namespace UniHub.Adapter.Telemetry.Tests;

public class PawnSensorTests
{
    [Fact]
    public void AirCoolingAndTwoDimmsAreNotMissingWaterOrOtherChannels()
    {
        var sample = new Sample(Elevated: true, PawnIoRunning: true,
            Sensors: [new("CPU Fan", "Fan", 900, "board"), new("DIMM 1", "Temperature", 40, "dimm"),
                new("DIMM 2", "Temperature", 42, "dimm")]);
        Assert.Equal("Healthy", sample.Status);
        Assert.Equal("SensorsUnsupported", (sample with { Sensors = [] }).Status);
        Assert.Equal("PawnIoNotInstalled", (sample with { Error = "PawnIoNotInstalled" }).Status);
    }

    [Fact]
    public void MicrosoftWhcpAndBothVersionFieldsAreRequired()
    {
        const string name = "Microsoft Windows Hardware Compatibility Publisher";
        Version min = new(2, 2, 0), newer = new(2, 2, 1), old = new(2, 1, 9);
        Assert.True(DriverTrust.PawnIoTrust.Accept(true, true, name, min, min));
        Assert.True(DriverTrust.PawnIoTrust.Accept(true, true, name, newer, newer));
        Assert.False(DriverTrust.PawnIoTrust.Accept(true, true, name, old, newer));
        Assert.False(DriverTrust.PawnIoTrust.Accept(true, true, name, newer, old));
        Assert.False(DriverTrust.PawnIoTrust.Accept(true, false, name, min, min));
        Assert.False(DriverTrust.PawnIoTrust.Accept(false, true, name, min, min));
        Assert.False(DriverTrust.PawnIoTrust.Accept(true, true, name + " fake", min, min));
    }

    [Fact]
    public void NvmlRequiresRealHandlesAndPreservesIndices()
    {
        Assert.Empty(NvidiaGpu.Probe.Enumerate(0, _ => throw new Exception()));
        var cards = NvidiaGpu.Probe.Enumerate(3, i => i == 1 ? null : new(Name: "RTX") { FanCount = 2 });
        Assert.Equal([0u, 2u], cards.Select(c => c.Index));
        var metrics = Assert.IsType<Shared.Telemetry>(NvidiaGpu.Codec.Decode(cards[0].Sample).Value).Metrics;
        Assert.Contains(metrics, m => m.Key == "fanCount" && m.Value == 2);
    }

    [Fact]
    public void FailedCpuEnumerationPreservesIndependentReadingsAndReportsUnavailable()
    {
        static IEnumerable<Sensor> FailingCpu()
        {
            yield return new("CPU Package", "Power", 12);
            throw new Win32Exception(5);
        }

        Sensor[] published = [new("VRM MOS", "Temperature", 46, "board")];
        var (readings, error) = Probe.WithCpu(published, FailingCpu);
        Assert.Equal("PawnIoReadUnavailable", error);
        Assert.Same(published, readings);
        var slot = Codec.Decode(new(Elevated: true, PawnIoRunning: true, Sensors: readings, Error: error));
        Assert.Equal(Health.Degraded, slot.Health);
        Assert.Equal("vrm", Assert.Single(Assert.IsType<Shared.Telemetry>(slot.Value).Metrics).Key);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void BlockedCaptureDoesNotEvenConstructTheProvider(bool elevated, bool running)
    {
        Assert.Empty(PawnSensors.Capture(elevated, running, () => throw new InvalidOperationException()));
    }

    [Theory]
    [InlineData(true, false, "PawnIOUnavailable")]
    [InlineData(false, true, "ElevationRequired")]
    [InlineData(false, false, "ElevationRequired")]
    public void DaemonReportsBlockedProviderAndDiscardsOldReadings(bool elevated, bool running, string status)
    {
        var sample = new Sample(Elevated: elevated, PawnIoRunning: running,
            Sensors: [new("Tctl", "Temperature", 70)]);
        Assert.Equal(status, sample.Status);
        var slot = Codec.Decode(sample);
        Assert.Equal(Health.Degraded, slot.Health);
        Assert.Empty(Assert.IsType<Shared.Telemetry>(slot.Value).Metrics);
    }

    [Fact]
    public void AuthorizedCaptureOnlyEnumeratesOnce()
    {
        int calls = 0;
        var result = PawnSensors.Capture(true, true, () =>
        {
            calls++;
            return [new("CPU Package", "Power", 100)];
        });
        Assert.Single(result);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void CpuPowerUsesSuccessiveSamplesAndDropsStaleOrInvalidBaselines()
    {
        var sampler = new PawnSensors.EnergySampler();
        long second = System.Diagnostics.Stopwatch.Frequency;
        const uint units = 10 << 8;
        Assert.Null(sampler.Sample(units, 100, 0));
        Assert.Equal(50m, sampler.Sample(units, 102500, second * 2));
        Assert.Null(sampler.Sample(units, 99, second));
        Assert.Equal(100m, sampler.Sample(units, 204900, second * 3));
        Assert.Null(sampler.Sample(units, 0, second * 4));
        Assert.Null(sampler.Sample(units, 200, second * 5));
        Assert.Null(sampler.Sample(units, 2000, second * 40));
        Assert.Null(sampler.Sample(11 << 8, uint.MaxValue - 2047, second * 41));
        Assert.Equal(2m, sampler.Sample(11 << 8, 2048, second * 42));
    }

    private const string Granite = "AMD Ryzen 9 9950X3D 16-Core Processor";
    private static CpuProfile? GraniteProfile(int signature) => CpuProfile.Match(new("Other", "Desktop"), Granite,
        new("AuthenticAMD", signature, Granite, 0, true, false));

    [Fact]
    public void UnsupportedProcessorNeverOpensAmdModule()
    {
        var sample = new Sample(Elevated: true, PawnIoRunning: true);
        var platform = new PlatformIdentity(new("Other", "Desktop"), "Other CPU",
            new("AuthenticAMD", 0x00B40F40, "Other CPU", 0, true, false));
        Assert.Same(sample, Probe.ReadApprovedCpu(sample, platform, _ => throw new InvalidOperationException()));
    }

    [Fact]
    public void GraniteRidgeReadsOnlyTctlAndTwoCcdRegisters()
    {
        Assert.NotNull(GraniteProfile(0x00B40F40));
        Assert.NotNull(GraniteProfile(0x00B40F4F));
        Assert.Null(GraniteProfile(0x00A60F12));
        Assert.Null(GraniteProfile(0x00B40F50));
        List<uint> addresses = [];
        Sensor[] sensors = PawnSensors.ReadTemperatures(address =>
        {
            addresses.Add(address);
            return address switch
            {
                0x59800 => 500u << 21,
                0x59B08 => 0x800 | 832,
                0x59B0C => 0x800 | 913,
                _ => throw new InvalidOperationException()
            };
        }, GraniteProfile(0x00B40F40)!);
        Assert.Equal([0x59800u, 0x59B08u, 0x59B0Cu], addresses);
        var slot = Codec.Decode(new(Elevated: true, PawnIoRunning: true, Sensors: sensors));
        Assert.Equal(Access.Read, slot.Access);
        var metrics = Assert.IsType<Shared.Telemetry>(slot.Value).Metrics.ToDictionary(m => m.Key, m => m.Value);
        Assert.Equal(3, metrics.Count);
        Assert.Equal(62.5m, metrics["tctl"]);
        Assert.Equal(55m, metrics["ccd.1"]);
        Assert.Equal(65.125m, metrics["ccd.2"]);
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(uint.MaxValue)]
    [InlineData(832u)]
    [InlineData(0x800u | 392u)]
    [InlineData(0x800u | 1392u)]
    public void InvalidCcdDoesNotProduceAPhantomReading(uint raw)
    {
        var sensors = PawnSensors.ReadTemperatures(address => address == 0x59B0C ? 0x800u | 840u :
            address == 0x59B08 ? raw : 0, GraniteProfile(0x00B40F40)!);
        Assert.Equal("CCD2 (Tdie)", Assert.Single(sensors).Name);
    }

    [Theory]
    [InlineData(0u, null)]
    [InlineData(uint.MaxValue, null)]
    [InlineData(500u << 21, 62.5)]
    [InlineData((880u << 21) | 0x80000u, 61.0)]
    public void DecodesTctlOnlyWhenPlausible(uint raw, double? expected) =>
        Assert.Equal((decimal?)expected, PawnSensors.Temperature(raw));

    [Fact]
    public void EnergyCounterWrapIsUnsigned()
    {
        Assert.Equal(100m, PawnSensors.PackagePower(16 << 8, uint.MaxValue - 3276799, 3276800, TimeSpan.FromSeconds(1)));
    }

    [Theory]
    [InlineData(0, 20, 21)]
    [InlineData(4096, 0, 21)]
    [InlineData(4096, 20, 0)]
    [InlineData(4096, 20, 20)]
    [InlineData(4096, 200, 20)]
    public void RejectsMissingOrInvalidCounter(uint unit, uint first, uint last) =>
        Assert.Null(PawnSensors.PackagePower(unit, first, last, TimeSpan.FromMilliseconds(150)));

    [Fact]
    public void PublishedTreeUsesOnlySemanticLabelsAndReadOnlyChannels()
    {
        Sensor[] tree = [
            Probe.Published("Core (Tctl/Tdie)", "Temperature", 60, "/amdcpu/0")!,
            Probe.Published("Package", "Power", 77, "/amdcpu/0")!,
            Probe.Published("CPU Northbridge/SoC", "Voltage", 1.19m, "/lpc/nct6687dr/0")!,
            Probe.Published("Vcore", "Voltage", 1.25m, "/lpc/nct6687dr/0")!,
            Probe.Published("VRM MOS", "Temperature", 54, "/lpc/nct6687dr/0")!,
            Probe.Published("Chipset", "Temperature", 52, "/lpc/nct6687dr/0")!,
            Probe.Published("Thermistor Sensor", "Temperature", 33, "/lpc/nct6687dr/0")!,
            Probe.Published("W_FLOW", "Flow", 110, "/motherboard")!,
            Probe.Published("CPU Fan PRIVATE", "Fan", 901, "/lpc/nct6687dr/0")!,
            Probe.Published("Pump Fan #1", "Fan", 2000, "/lpc/nct6687dr/0")!,
            Probe.Published("Pump Fan #1", "Control", 50, "/lpc/nct6687dr/0")!,
            .. Enumerable.Range(1, 4).Select(i => Probe.Published("DIMM PRIVATE", "Temperature", 41-i,
                $"/memory/dimm/{i}")!)
        ];
        var sample = new Sample(Elevated: true, PawnIoRunning: true, Sensors: tree, Drives: [new(null, 0, 44, 7)]);
        Assert.Empty(Codec.MissingChannels(sample));
        Assert.Empty(Codec.MissingChannels(sample with { Sensors = [] }));
        Assert.Equal(["board.chip"], Codec.MissingChannels(sample with { Error = "Nct6687ReadUnavailable" }));
        var slot = Codec.Decode(sample);
        Assert.Equal(Access.Read, slot.Access);
        var t = Assert.IsType<Shared.Telemetry>(slot.Value);
        var metrics = t.Metrics.ToDictionary(m => m.Key, m => m.Value);
        Assert.Equal(60, metrics["tctl"]);
        Assert.Equal(77, metrics["package"]);
        Assert.Equal(1.19m, metrics["vsoc"]);
        Assert.Equal(1.25m, metrics["vcore"]);
        Assert.Equal(54, metrics["vrm"]);
        Assert.Equal(52, metrics["pch"]);
        Assert.Equal(33, metrics["T_SENSOR"]);
        Assert.Equal(110, metrics["W_FLOW"]);
        Assert.Equal(901, metrics["fan.1"]);
        Assert.Equal(2000, metrics["pump.1"]);
        Assert.False(metrics.ContainsKey("pump.2"));
        Assert.Equal(40, metrics["ddr5"]);
        for (int i = 1; i <= 4; i++) Assert.Equal(41-i, metrics[$"ddr5.{i}"]);
        Assert.Equal(44, metrics["nvme"]);
        Assert.Equal(93, metrics["smart"]);
        Assert.DoesNotContain("PRIVATE", JsonSerializer.Serialize(t));
    }

    [Theory]
    [InlineData("/gpu/0")]
    [InlineData("/hdd/0")]
    [InlineData("/battery/0")]
    [InlineData(null)]
    public void DiscardsUnrelatedTreeBranches(string? path) =>
        Assert.Null(Probe.Published("Package", "Power", 100, path));

    [Fact]
    public void AdapterReferencesOnlyAuditedLhmMethods()
    {
        using var file = File.OpenRead(typeof(Probe).Assembly.Location);
        using var pe = new PEReader(file);
        var metadata = pe.GetMetadataReader();
        var lhm = metadata.TypeReferences.Where(h =>
            metadata.GetString(metadata.GetTypeReference(h).Namespace).StartsWith("LibreHardwareMonitor", StringComparison.Ordinal))
            .ToDictionary(h => metadata.GetString(metadata.GetTypeReference(h).Name));
        Assert.Equal(["AmdFamily17", "IntelMsr", "PawnIo"], lhm.Keys.Order(StringComparer.Ordinal));
        Assert.All(lhm.Values, h => Assert.Equal("LibreHardwareMonitor.PawnIo",
            metadata.GetString(metadata.GetTypeReference(h).Namespace)));
        IEnumerable<string> Calls(string type) => metadata.MemberReferences.Select(metadata.GetMemberReference)
            .Where(r => r.Parent == lhm[type])
            .Select(r => metadata.GetString(r.Name) + ":" + Convert.ToHexString(metadata.GetBlobBytes(r.Signature)))
            .Order(StringComparer.Ordinal);
        Assert.Equal([".ctor:200001", "Close:200001", "ReadMsr:2003020910091009", "ReadSmn:20010909"], Calls("AmdFamily17"));
        Assert.Equal([".ctor:200001", "Close:200001", "ReadMsr:2003020910091009"], Calls("IntelMsr"));
        Assert.Collection(Calls("PawnIo"),
            c => Assert.Equal("Close:200001", c),
            c => Assert.Equal("ExecuteHr:2006080E1D0A091D0A091009", c),
            c => Assert.Equal("get_IsLoaded:200002", c));
        var references = metadata.MemberReferences.Select(h => metadata.GetString(metadata.GetMemberReference(h).Name));
        var definitions = metadata.MethodDefinitions.Select(h => metadata.GetMethodDefinition(h));
        var imports = definitions.Where(m => m.Attributes.HasFlag(MethodAttributes.PinvokeImpl))
            .Select(m => metadata.GetString(m.GetImport().Name)).Order(StringComparer.Ordinal);
        Assert.Equal(["CM_Get_DevNode_PropertyW", "CM_Locate_DevNodeW", "CertGetNameStringW",
            "CertVerifyCertificateChainPolicy", "CreateFileW", "CryptCATAdminAcquireContext2",
            "CryptCATAdminCalcHashFromFileHandle2", "CryptCATAdminReleaseContext", "DeviceIoControl", "PowerRegisterSuspendResumeNotification",
            "PowerUnregisterSuspendResumeNotification", "WTHelperGetProvSignerFromChain",
            "WTHelperProvDataFromStateData", "WinVerifyTrust"], imports);
        Assert.DoesNotContain(references.Concat(definitions.Select(m => metadata.GetString(m.Name))), name =>
            name is "SetControl" or "SetSoftware" or "SetDefault" ||
            name.StartsWith("Write", StringComparison.OrdinalIgnoreCase) && name is not ("WritePort" or "WriteFanRegister"));
        // Also check late-bound type and operation strings in the PE user-string heap.
        List<string> literals = [];
        for (var h = metadata.GetNextHandle(default(UserStringHandle)); !h.IsNil; h = metadata.GetNextHandle(h))
            literals.Add(metadata.GetUserString(h));
        Assert.Contains("LibreHardwareMonitor.PawnIo.LpcIo", literals);
        Assert.Equal(["ioctl_find_bars", "ioctl_pio_inb", "ioctl_pio_outb", "ioctl_select_slot",
            "ioctl_superio_inb", "ioctl_superio_inw", "ioctl_superio_outb"],
            literals.Where(s => s.StartsWith("ioctl_", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal));
        foreach (string forbidden in new[] { "WinRing0", "MsIo64", "NTIOLib", "LibreHardwareMonitor.Hardware.Computer",
            "Computer.Open", "SetControl", "SetSoftware", "SetDefault" })
            Assert.DoesNotContain(literals, s => s.Contains(forbidden, StringComparison.OrdinalIgnoreCase));
        var dependencies = metadata.AssemblyReferences.Select(h => metadata.GetString(metadata.GetAssemblyReference(h).Name))
            .Concat(definitions.Where(m => m.Attributes.HasFlag(MethodAttributes.PinvokeImpl))
                .Select(m => metadata.GetString(metadata.GetModuleReference(m.GetImport().Module).Name)));
        Assert.DoesNotContain(dependencies, IsForbidden);
    }

    private static bool IsForbidden(string name) => new[] { "WinRing0", "MsIo", "NTIOLib", "RAMSPDToolkit", "HAWK" }
        .Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void PinnedBinaryHasOnlyPawnResourcesAndNoLegacyDriver()
    {
        var library = Assembly.Load("LibreHardwareMonitorLib");
        Assert.Equal("984B539048880D37257A5EDEAB36378152C54943069F400D68A34565292D35DA",
            Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(library.Location))));
        Assert.NotNull(library.GetType("LibreHardwareMonitor.PawnIo.AmdFamily17", throwOnError: true));
        var lpc = library.GetType("LibreHardwareMonitor.PawnIo.LpcIo", throwOnError: true)!;
        Assert.Equal("LibreHardwareMonitor.PawnIo.PawnIo",
            lpc.GetField("_pawnIO", BindingFlags.NonPublic | BindingFlags.Instance)!.FieldType.FullName);
        var resources = library.GetManifestResourceNames();
        string[] modules = ["AMDFamily0F", "AMDFamily10", "AMDFamily17", "IntelMSR", "IsaBridgeEC", "LpcACPIEC",
            "LpcCrOSEC", "LpcIO", "RyzenSMU", "SmbusI801", "SmbusNCT6793", "SmbusPIIX4"];
        Assert.Equal(modules.Select(m => $"LibreHardwareMonitor.Resources.PawnIo.{m}.bin"), resources.Order(StringComparer.Ordinal));
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(), a =>
            a.GetName().Name!.StartsWith("WinRing0", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(Directory.EnumerateFiles(AppContext.BaseDirectory, "*", SearchOption.AllDirectories),
            path => IsForbidden(Path.GetFileName(path)));
    }
}
