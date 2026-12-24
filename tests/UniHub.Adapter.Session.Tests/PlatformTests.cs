using System.Net.NetworkInformation;
using System.Text.Json;
using UniHub.Adapter.WindowsPlatform;

namespace UniHub.Adapter.Session.Tests;

public sealed class PlatformTests
{
    [Theory]
    [InlineData("10Gbit", 10000, false)]
    [InlineData("10Gbit", 5000, true)]
    [InlineData("10Gbit", 2500, true)]
    [InlineData("10Gbit", 1000, true)]
    [InlineData("10Gbit", 100, true)]
    [InlineData("5GbE", 5000, false)]
    [InlineData("5GbE", 2500, true)]
    [InlineData("2.5GbE", 2500, false)]
    [InlineData("2.5GbE", 1000, true)]
    [InlineData("1GbE", 100, true)]
    [InlineData("unknown", 100, false)]
    public void SpeedAlertsUseTheRatedLink(string description, int mbps, bool alert)
    {
        var link = Codec.Describe("nic", description, NetworkInterfaceType.Ethernet,
            OperationalStatus.Up, mbps * 1_000_000L);
        Assert.Equal(mbps, link.Mbps);
        Assert.Equal(alert, link.Warning != null);
    }

    [Fact]
    public void DisconnectedOrWirelessLinkIsNotAnEthernetDowngrade()
    {
        var down = Codec.Describe("nic", "5GbE", NetworkInterfaceType.Ethernet, OperationalStatus.Down, 100000000);
        var wifi = Codec.Describe("wifi", "5GHz", NetworkInterfaceType.Wireless80211, OperationalStatus.Up, 100000000);
        Assert.Null(wifi.RatedMbps);
        Assert.Null(down.Warning);
        Assert.Equal(0, down.Mbps);
    }

    [Fact]
    public void FixtureContainsNoAddressesAndPreservesNegotiatedRates()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "platform-net-power.json"));
        Assert.DoesNotMatch(@"(?i)(?:[a-f0-9]{2}[:-]){5}[a-f0-9]{2}|(?:\d{1,3}\.){3}\d{1,3}|(?:[a-f0-9]{1,4}:){3}", json);
        var state = JsonSerializer.Deserialize<PlatformState>(json)!;
        var driver = new Driver(() => state);
        Assert.Equal(Plan.Balanced, Codec.Scheme(state.Power.Id, state.Power.Name).Mode);
        Assert.Equal(10000, driver.Read().PrimaryMbps);
        Assert.Equal(2500, driver.Read().SecondaryMbps);
        Assert.True(driver.Read().Wifi);
        Assert.False(driver.Read().Bluetooth);
        Assert.Contains(state.Links, l => l.RatedMbps == 5000 && l.Warning != null);
    }

    [Fact]
    public void CustomAndPerformancePlansRetainTheirIdentityWithOnlyGuidance()
    {
        Guid custom = new("11111111-2222-3333-4444-555555555555");
        Assert.Empty(Codec.Scheme(custom, "Custom").Guidance);
        Assert.Empty(Codec.Scheme(custom, "Custom", "Intel Core i9").Guidance);
        Assert.Empty(Codec.Scheme(custom, "Custom", "AMD Ryzen 7 9800X3D").Guidance);
        Assert.Contains("7950X3D", Codec.Scheme(custom, "Custom", "AMD Ryzen 9 7950X3D").Guidance);
        var plan = Codec.Scheme(custom, "Custom", "AMD Ryzen 9 9950X3D 16-Core Processor");
        Assert.Equal(custom, plan.Id);
        Assert.Null(plan.Mode);
        Assert.Contains("9950X3D", plan.Guidance);
        Assert.Contains("平衡", plan.Guidance);
        Assert.Equal(Plan.Performance, Codec.Scheme(new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"), "Fast").Mode);
        Assert.Equal(Plan.Saver, Codec.Scheme(new("a1841308-3541-4fab-bc81-f71556f20b4a"), "Save").Mode);
    }

    [Fact]
    public void PacketHasSixSyncBytesAndSixteenCopiesOfTarget()
    {
        byte[] mac = [0x02, 1, 2, 3, 4, 5];
        var packet = Codec.MagicPacket(mac);
        Assert.Equal(102, packet.Length);
        Assert.All(packet.Take(6), b => Assert.Equal(0xff, b));
        for (int i = 0; i < 16; i++)
            Assert.Equal(mac, packet.AsSpan(6 + i * 6, 6).ToArray());
    }

    [Theory]
    [InlineData("000000000000")]
    [InlineData("FFFFFFFFFFFF")]
    [InlineData("010203040506")]
    [InlineData("0203040506")]
    [InlineData("02030405060708")]
    public void RejectsInvalidTargets(string hex) =>
        Assert.Throws<ArgumentException>(() => Codec.MagicPacket(Convert.FromHexString(hex)));
}
