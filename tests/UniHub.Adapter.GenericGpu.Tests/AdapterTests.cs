using System.Runtime.InteropServices;
using System.Text.Json;
using UniHub.Shared;
using Xunit;

namespace UniHub.Adapter.GenericGpu.Tests;

public sealed class AdapterTests
{
    [Theory]
    [InlineData(0x1002, 0x13c0, true)]
    [InlineData(0x8086, 0x56a0, true)]
    [InlineData(0x10de, 0x2b87, false)]
    [InlineData(0x1414, 0x008c, false)]
    [InlineData(0x1002, 0, false)]
    [InlineData(0x8086, 0xffff, false)]
    public void OnlyKnownVendorsAndValidDevices(int vendor, int device, bool expected) =>
        Assert.Equal(expected, Probe.Matches((uint)vendor, (uint)device));

    [Fact]
    public void WindowsSdkLayout()
    {
        Assert.Equal(20, Marshal.SizeOf<AdapterInfo>());
        Assert.Equal(28, Marshal.SizeOf<DeviceIds>());
        Assert.Equal(64, Marshal.SizeOf<PerfData>());
        var bytes = new byte[64];
        bytes[48] = 99;
        bytes[52] = 37;
        bytes[56] = 61;
        var sample = MemoryMarshal.Read<PerfData>(bytes);
        Assert.Equal((99u, 37u, 61u), (sample.FanRpm, sample.Power, sample.Temperature));
    }

    private sealed record Fixture(string Model, uint Temperature, uint FanRpm, uint Power);

    [Theory]
    [InlineData(0, 643, 1450, 725)]
    [InlineData(1, 517, 980, 392)]
    [InlineData(2, 398, 0, 0)]
    [InlineData(3, 0, 0, 124)]
    [InlineData(4, 0, 0, 0)]
    [InlineData(5, 0, 0, 0)]
    public void FixtureUsesTenthsAndNeverWatts(int index, int temperature, int fan, int power)
    {
        var sample = JsonSerializer.Deserialize<Fixture[]>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sample.json")))![index];
        var reading = Codec.Decode(sample.Temperature, sample.FanRpm, sample.Power);
        if (temperature + fan + power == 0)
        {
            Assert.Null(reading);
            return;
        }
        Assert.Equal("D3DKMT", reading!.Source);
        var values = reading.Metrics.ToDictionary(m => m.Unit, m => m.Value);
        Assert.Equal(temperature / 10m, values.GetValueOrDefault("°C"));
        Assert.Equal(fan, values.GetValueOrDefault("RPM"));
        Assert.Equal(power / 10m, values.GetValueOrDefault("%"));
        Assert.DoesNotContain("W", values.Keys);
        Assert.All(values.Values, value => Assert.True(value > 0));
    }

    [Theory]
    [InlineData(1501, 0, 0)]
    [InlineData(0, 30001, 0)]
    [InlineData(0, 0, 1001)]
    [InlineData(65535, 65535, 65535)]
    [InlineData(uint.MaxValue, uint.MaxValue, uint.MaxValue)]
    public void InvalidSamplesAreAbsent(uint temperature, uint rpm, uint power) =>
        Assert.Null(Codec.Decode(temperature, rpm, power));

    [Fact]
    public void InvalidFieldsDoNotHideValidOnes()
    {
        var metric = Assert.Single(Codec.Decode(uint.MaxValue, 0, 1)!.Metrics);
        Assert.Equal(("powerPercent", "%", 0.1m), (metric.Key, metric.Unit, metric.Value));
    }

    private sealed class Fake(params AdapterInfo[] batch) : IKmt
    {
        public readonly List<uint> Closed = [];
        public readonly List<uint> Queried = [];
        public bool FailEnumeration, FailQuery, FailClose;
        public uint PhysicalCount = 1;
        public int Enumerate(AdapterInfo[] adapters)
        {
            batch.CopyTo(adapters, 0);
            return FailEnumeration ? 0 : batch.Length;
        }
        public uint Count(uint handle) => PhysicalCount;
        public DeviceIds Identity(uint handle, uint index) => new()
        {
            Index = index, Vendor = handle switch { 1 => 0x1002, 2 => 0x8086, 3 => 0x10de, _ => 0x1002 },
            Device = 0x1234
        };
        public PerfData Performance(uint handle, uint index)
        {
            Queried.Add(handle);
            if (FailQuery) throw new IOException();
            return new() { Index = index, Temperature = handle == 4 ? 0u : 500u };
        }
        public int Close(uint handle)
        {
            Closed.Add(handle);
            return FailClose && handle == 1 ? -1 : 0;
        }
    }

    private static AdapterInfo Card(uint handle, uint low) => new() { Handle = handle, Low = low, High = 0xabcd1234 };

    [Fact]
    public void MixedBatchClosesEvenSkippedAndEmptyCards()
    {
        var fake = new Fake(Card(3, 10), Card(1, 11), Card(2, 12), Card(4, 13));
        var driver = new Driver(fake);
        Assert.Equal(Access.Read, driver.Access);
        Assert.Equal(DeviceCategory.Gpu, driver.Category);
        var readings = driver.Read();
        Assert.Equal(["gpu/amd/abcd12340000000b/0", "gpu/intel/abcd12340000000c/0"], readings.Select(r => r.Key));
        Assert.Equal(["amd", "intel"], readings.Select(r => r.VendorKey));
        Assert.Equal([1u, 2u, 4u], fake.Queried);
        Assert.Equal([3u, 1u, 2u, 4u], fake.Closed);
    }

    [Fact]
    public void LinkedCardsAreDistinctAndDuplicateLuidsCollapse()
    {
        var fake = new Fake(Card(1, 7), Card(5, 7)) { PhysicalCount = 2 };
        var readings = new Driver(fake).Read();
        Assert.Equal(["gpu/amd/abcd123400000007/0", "gpu/amd/abcd123400000007/1"], readings.Select(r => r.Key));
        Assert.Equal([1u, 5u], fake.Closed);
    }

    [Fact]
    public void EnumerationOrderDoesNotDetermineKeys()
    {
        var first = new Driver(new Fake(Card(1, 8), Card(2, 9))).Read();
        var second = new Driver(new Fake(Card(2, 9), Card(1, 8))).Read();
        Assert.Equal(first.Select(r => r.Key), second.Reverse().Select(r => r.Key));
    }

    [Fact]
    public void QueryExceptionClosesUnvisitedHandles()
    {
        var fake = new Fake(Card(1, 8), Card(2, 9)) { FailQuery = true };
        Assert.Throws<IOException>(() => new Driver(fake).Read());
        Assert.Equal([1u, 2u], fake.Closed);
    }

    [Fact]
    public void PartialEnumerationClosesPopulatedSlots()
    {
        var fake = new Fake(Card(1, 8), Card(2, 9)) { FailEnumeration = true };
        Assert.Empty(new Driver(fake).Read());
        Assert.Equal([1u, 2u], fake.Closed);
    }

    [Fact]
    public void CloseFailureStillAttemptsRemainingHandles()
    {
        var fake = new Fake(Card(1, 8), Card(2, 9)) { FailClose = true };
        Assert.Throws<InvalidOperationException>(() => new Driver(fake).Read());
        Assert.Equal([1u, 2u], fake.Closed);
    }

    [Fact]
    public void MissingIdentityIsNeverGuessed()
    {
        var fake = new Fake(new AdapterInfo { Handle = 1 }, Card(0, 1));
        Assert.Empty(new Driver(fake).Read());
        Assert.Empty(fake.Queried);
        Assert.Equal([1u], fake.Closed);
    }
}
