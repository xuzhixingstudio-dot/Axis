using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using UniHub.Transport;
using Gpu = UniHub.Adapter.NvidiaGpu;
using Platform = UniHub.Adapter.PlatformSensors;

namespace UniHub.Adapter.Telemetry.Tests;

public class TelemetryTests
{
    private static T Fixture<T>(string name)
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", name + "-sample.json"));
        foreach (var key in new[] { "uuid", "serial", "PNPDeviceID", "instanceId", "objectId" })
            Assert.DoesNotContain(key, json, StringComparison.OrdinalIgnoreCase);
        return JsonSerializer.Deserialize<T>(json, new JsonSerializerOptions
        {
            UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
        })!;
    }

    private static Platform.Sample PlatformSample => Fixture<Platform.Sample>("x870e-9950x3d");
    private static Gpu.Sample GpuSample => Fixture<Gpu.Sample>("rtx5090d");

    private static Shared.Telemetry ReadOnly(Slot slot, Health health)
    {
        Assert.Equal(Access.Read, slot.Access);
        Assert.Equal(health, slot.Health);
        Assert.Equal(CapabilityId.Telemetry, slot.Value.Id);
        var data = Assert.IsType<Shared.Telemetry>(slot.Value);
        Assert.Distinct(data.Metrics.Select(m => m.Key));
        return data;
    }

    [Fact]
    public void NvmlSamplePreservesRealZerosAndConvertsNativeUnits()
    {
        var data = ReadOnly(Gpu.Codec.Decode(GpuSample), Health.Healthy);
        Assert.Equal(1, data.Samples);
        Assert.Contains("RTX 5090 D", data.Source);
        Assert.Contains("VBIOS 98.02.31.00.a4", data.Source);
        var m = data.Metrics.ToDictionary(x => x.Key);
        Assert.Equal(34, m["core"].Value);
        Assert.Equal(31.896m, m["board"].Value);
        Assert.Equal("W", m["board"].Unit);
        Assert.Equal(400, m["limitMin"].Value);
        Assert.Equal(600, m["limitMax"].Value);
        Assert.Equal(600, m["limit"].Value);
        Assert.Equal(300, m["clock"].Value);
        Assert.Equal(2.541290283203125m, m["vram"].Value);
        Assert.Equal("GiB", m["vram"].Unit);
        Assert.Equal(31.8427734375m, m["vramTotal"].Value);
        Assert.Equal("GiB", m["vramTotal"].Unit);
        Assert.Equal(0, m["fan"].Value);
        Assert.Equal(0, m["fanPercent"].Value);
        Assert.Equal("RPM", m["fan"].Unit);
        Assert.Equal("PCIe 2.0 x8 · 低于最大链路", m["pcie"].Status);
    }

    [Fact]
    public void MissingNvmlOrUnsupportedFanDoesNotProduceSyntheticValues()
    {
        var empty = ReadOnly(Gpu.Codec.Decode(new(Error: "NvmlUnavailable")), Health.Degraded);
        Assert.Empty(empty.Metrics);
        Assert.Equal(0, empty.Samples);
        var partial = ReadOnly(Gpu.Codec.Decode(GpuSample with
        {
            FanRpm = null, InstantMilliwatts = null, MinMilliwatts = 350000, MaxMilliwatts = 575000
        }), Health.Degraded);
        Assert.DoesNotContain(partial.Metrics, m => m.Key is "fan" or "board");
        Assert.Contains(partial.Metrics, m => m.Key == "limitMin" && m.Value == 350);
        Assert.Contains(partial.Metrics, m => m.Key == "limitMax" && m.Value == 575);
    }

    [Theory]
    [InlineData(5, 16, false)]
    [InlineData(4, 16, true)]
    [InlineData(5, 8, true)]
    [InlineData(2, 8, true)]
    [InlineData(0, 0, false)]
    public void ComparesGenerationAndLanesIndependently(int gen, int lanes, bool lower)
    {
        var gpu = GpuSample with { Generation = (uint)gen, Width = (uint)lanes };
        var link = PlatformSample.Pcie! with { Generation = (uint)gen, Width = (uint)lanes };
        Assert.Equal(lower, Gpu.Codec.IsDownshifted(gpu));
        Assert.Equal(lower, Platform.Codec.IsDownshifted(link));
        Assert.False(Gpu.Codec.IsDownshifted(gpu with { MaxGeneration = null, MaxWidth = null }));
        Assert.False(Platform.Codec.IsDownshifted(link with { MaxGeneration = null, MaxWidth = null }));
    }

    [Fact]
    public void NonElevatedPlatformSampleRetainsOnlyObservedMetrics()
    {
        var s = PlatformSample;
        Assert.False(s.Elevated);
        Assert.False(s.PawnIoRunning);
        Assert.Equal("ElevationRequired", s.Status);
        Assert.Empty(s.Sensors!);
        var data = ReadOnly(Platform.Codec.Decode(s), Health.Degraded);
        Assert.Contains("MEG X870E GODLIKE", data.Source);
        Assert.Contains("9950X3D", data.Source);
        Assert.Contains("ElevationRequired", data.Source);
        var m = data.Metrics.ToDictionary(x => x.Key);
        Assert.Equal("BIOS 1.A73 2026-06-26", m["bios"].Status);
        Assert.Equal("PCIe 5.0 x8 · 低于最大链路", m["pcie"].Status);
        Assert.Equal(3, m.Values.Count(x => x.Label.Contains("9100 PRO") && x.Status == "正常"));
        Assert.Equal(5, m.Count);
        Assert.Equal(new DateOnly(2026, 6, 26), Platform.Codec.ParseDate("20260626000000.000000+000"));
        Assert.Null(Platform.Codec.ParseDate("********000000.000000+000"));
    }

    [Theory]
    [InlineData(false, true, "ElevationRequired")]
    [InlineData(true, false, "PawnIOUnavailable")]
    [InlineData(true, null, "PawnIOUnavailable")]
    public void StalePrivilegedSensorsCannotBypassAccessGates(bool elevated, bool? pawn, string status)
    {
        var s = PlatformSample with
        {
            Elevated = elevated, PawnIoRunning = pawn, Sensors = [new("Tctl", "Temperature", 72)]
        };
        Assert.Equal(status, s.Status);
        var data = ReadOnly(Platform.Codec.Decode(s), Health.Degraded);
        Assert.DoesNotContain(data.Metrics, m => m.Key == "tctl");
    }

    [Fact]
    public void SyntheticAuthorizedInputMapsSensorTypesAndPerDiskWear()
    {
        var s = PlatformSample with
        {
            Elevated = true, PawnIoRunning = true,
            Sensors = [
                new("Core (Tctl/Tdie)", "Temperature", 62.5m), new("Package", "Power", 95, "amdcpu"),
                new("Package", "Power", 177, "gpu"),
                new("VRM MOS", "Temperature", 48), new("PCH", "Temperature", 50),
                new("T_SENSOR", "Temperature", 36), new("W_FLOW", "Flow", 130),
                new("DDR5 DIMM A", "Temperature", 47), new("DIMM B", "Temperature", 41),
                new("SoC (SVI2 TFN)", "Voltage", 1.205m), new("VSOC", "Temperature", 55),
                new("W_FLOW", "Control", 100)
            ],
            Drives = [new("A", 0, 45, 2), new("B", 1, 42, 4)]
        };
        var data = ReadOnly(Platform.Codec.Decode(s), Health.Healthy);
        var m = data.Metrics.ToDictionary(x => x.Key);
        Assert.Equal(62.5m, m["tctl"].Value);
        Assert.Equal(95, m["package"].Value);
        Assert.Equal(48, m["vrm"].Value);
        Assert.Equal(50, m["pch"].Value);
        Assert.Equal(36, m["T_SENSOR"].Value);
        Assert.Equal(130, m["W_FLOW"].Value);
        Assert.Equal(47, m["ddr5"].Value);
        Assert.Equal(1.205m, m["vsoc"].Value);
        Assert.Equal(45, m["nvme"].Value);
        Assert.Equal(98, m["smart"].Value);
        Assert.Equal(96, m["smart.1"].Value);
        Assert.Equal("警告", m["health.1"].Status);
        var partial = ReadOnly(Platform.Codec.Decode(s with
        {
            Drives = [new("A", null, null, 255)], Sensors = []
        }), Health.Degraded);
        Assert.DoesNotContain(partial.Metrics, x => x.Key is "nvme" or "smart" or "health" or "tctl");
    }

    [Theory]
    [InlineData(typeof(Gpu.Driver))]
    [InlineData(typeof(Platform.Driver))]
    public void PluginExposesOnlyReadTelemetryAndQueryImports(Type driver)
    {
        Assert.True(typeof(IReadOnlySource<Shared.Telemetry>).IsAssignableFrom(driver));
        var methods = driver.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        Assert.All(methods, method => Assert.Contains(method.Name, new[] { "Read", "ReadSlot" }));
        var id = driver.Assembly.GetName().Name!;
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, id, "manifest.json")));
        var manifest = doc.RootElement;
        Assert.Equal(driver.FullName, manifest.GetProperty("entryPoint").GetString());
        var cap = Assert.Single(manifest.GetProperty("capabilities").EnumerateArray());
        Assert.Equal("Telemetry", cap.GetProperty("id").GetString());
        Assert.Equal("Read", cap.GetProperty("access").GetString());

        var imports = driver.Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
            .Select(m => m.GetCustomAttribute<DllImportAttribute>()).OfType<DllImportAttribute>().ToArray();
        Assert.NotEmpty(imports);
        foreach (var import in imports)
        {
            if (driver == typeof(Gpu.Driver))
            {
                Assert.Equal("nvml.dll", import.Value);
                Assert.Matches("^nvml(Init_v2|Shutdown|DeviceGet[A-Za-z0-9_]+)$", import.EntryPoint!);
            }
            else if (import.Value == "wintrust.dll")
                Assert.Contains(import.EntryPoint, new[] { "WinVerifyTrust", "WTHelperGetProvSignerFromChain",
                    "WTHelperProvDataFromStateData", "CryptCATAdminAcquireContext2",
                    "CryptCATAdminCalcHashFromFileHandle2", "CryptCATAdminReleaseContext" });
            else if (import.Value == "crypt32.dll")
                Assert.Contains(import.EntryPoint, new[] { "CertGetNameStringW", "CertVerifyCertificateChainPolicy" });
            else if (import.Value == "powrprof.dll")
            {
                Assert.Contains(import.EntryPoint, new[] { "PowerRegisterSuspendResumeNotification",
                    "PowerUnregisterSuspendResumeNotification" });
            }
            else if (import.Value == "kernel32.dll")
            {
                Assert.Contains(import.EntryPoint, new[] { "CreateFileW", "DeviceIoControl" });
            }
            else
            {
                Assert.Equal("cfgmgr32.dll", import.Value);
                Assert.Contains(import.EntryPoint, new[] { "CM_Locate_DevNodeW", "CM_Get_DevNode_PropertyW" });
            }
        }
    }
}
