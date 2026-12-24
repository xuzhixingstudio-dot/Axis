using System.ComponentModel;
using System.Text.Json;
using UniHub.Adapter.PlatformSensors;

namespace UniHub.Adapter.Telemetry.Tests;

public class NvmeTempProbeTests
{
    private static byte[] Descriptor()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "nvme-temperature.json");
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        return Convert.FromHexString(json.RootElement.GetProperty("hex").GetString()!);
    }

    [Fact]
    public void StandardQueryUsesDeviceTemperatureAndTheReferenceComposite()
    {
        Assert.Equal(0x002D1400u, NvmeTempProbe.IoctlStorageQueryProperty);
        Assert.Equal(52u, NvmeTempProbe.StorageDeviceTemperatureProperty);
        var bytes = Descriptor();
        Assert.Equal(72, bytes.Length);
        Assert.Equal(new NvmeTempProbe.Reading(53, 84, 88), NvmeTempProbe.Parse(bytes));
        bytes[24] = 1;
        Assert.Null(NvmeTempProbe.Parse(bytes));
        bytes[40] = 0;
        Assert.Equal(new NvmeTempProbe.Reading(59, 84, 88), NvmeTempProbe.Parse(bytes));
    }

    [Fact]
    public void RejectsEveryTruncationAndNeverReadsBeyondReportedSize()
    {
        var bytes = Descriptor();
        for (int length = 0; length < bytes.Length; length++)
            Assert.Null(NvmeTempProbe.Parse(bytes.AsSpan(0, length)));
        bytes[4] = 40;
        Assert.Null(NvmeTempProbe.Parse(bytes));
        bytes[12] = 1;
        Assert.Equal(53, NvmeTempProbe.Parse(bytes)?.Celsius);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 41)]
    [InlineData(4, 73)]
    [InlineData(7, 255)]
    [InlineData(12, 0)]
    [InlineData(13, 255)]
    [InlineData(26, 255)]
    public void RejectsInvalidHeaderCountOrTemperature(int offset, byte value)
    {
        var bytes = Descriptor();
        bytes[offset] = value;
        Assert.Null(NvmeTempProbe.Parse(bytes));
    }

    [Fact]
    public void MissingCompositeIsNotReplacedWithAnIndividualSensor()
    {
        var bytes = Descriptor();
        bytes[26] = 0;
        bytes[27] = 0x80;
        Assert.Null(NvmeTempProbe.Parse(bytes));
    }

    [Fact]
    public void ThresholdsCanBeMissingAndSignedTemperaturesIncludeZero()
    {
        var bytes = Descriptor();
        bytes[8] = bytes[10] = 0;
        bytes[9] = bytes[11] = 0x80;
        bytes[26] = 0xfc;
        bytes[27] = 0xff;
        Assert.Equal(new NvmeTempProbe.Reading(-4, null, null), NvmeTempProbe.Parse(bytes));
        bytes[26] = bytes[27] = 0;
        var drive = NvmeTempProbe.Read(new(null, null, null, null), () => bytes);
        var slot = Codec.Decode(new(Drives: [drive]));
        var metric = Assert.Single(Assert.IsType<Shared.Telemetry>(slot.Value).Metrics);
        Assert.Equal("nvme", metric.Key);
        Assert.Equal(0, metric.Value);
    }

    [Fact]
    public void AccessFailuresKeepOnlyTheCurrentCimSample()
    {
        Drive empty = new(null, null, null, null);
        Drive fallback = new(null, 0, 41, 6);
        Func<byte[]?>[] failures = [
            () => null, () => [0, 1], () => throw new UnauthorizedAccessException(),
            () => throw new Win32Exception(5), () => throw new IOException()
        ];
        foreach (var failure in failures)
        {
            Assert.Same(fallback, NvmeTempProbe.Read(fallback, failure));
            var slot = Codec.Decode(new(Drives: [NvmeTempProbe.Read(empty, failure)]));
            Assert.Equal(Health.Degraded, slot.Health);
            var telemetry = Assert.IsType<Shared.Telemetry>(slot.Value);
            Assert.Empty(telemetry.Metrics);
            Assert.DoesNotContain("IOCTL", telemetry.Source);
        }
    }

    [Fact]
    public void OneDeniedDriveDoesNotSuppressOtherDisksAndDoesNotRequirePawnIo()
    {
        Drive fallback = new(null, 0, 41, 6);
        var first = NvmeTempProbe.Read(fallback, () => throw new Win32Exception(5));
        var second = NvmeTempProbe.Read(fallback, Descriptor);
        var slot = Codec.Decode(new(Elevated: false, PawnIoRunning: false, Drives: [first, second]));
        Assert.Equal(Access.Read, slot.Access);
        Assert.Equal(Health.Degraded, slot.Health);
        var data = Assert.IsType<Shared.Telemetry>(slot.Value);
        Assert.Contains("NVMe IOCTL", data.Source);
        var m = data.Metrics.ToDictionary(x => x.Key);
        Assert.Equal(41, m["nvme"].Value);
        Assert.False(m.ContainsKey("nvmeWarning"));
        Assert.Equal(53, m["nvme.1"].Value);
        Assert.Equal("NVMe 2 温度", m["nvme.1"].Label);
        Assert.Equal("°C", m["nvme.1"].Unit);
        Assert.Equal(84, m["nvmeWarning.1"].Value);
        Assert.Equal(88, m["nvmeCritical.1"].Value);
        Assert.Equal(94, m["smart.1"].Value);
        Assert.Equal(0, m["health.1"].Value);
    }
}
