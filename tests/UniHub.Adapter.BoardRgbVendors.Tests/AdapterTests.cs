using System.Security.Cryptography;
using System.Text.Json;

namespace UniHub.Adapter.BoardRgbVendors.Tests;

internal static class Fixture
{
    internal static readonly string PathName = Path.Combine(AppContext.BaseDirectory, "fixtures", "sample.json");
    internal static byte[] Get(string key)
    {
        using var json = JsonDocument.Parse(File.ReadAllBytes(PathName));
        return Convert.FromHexString(json.RootElement.GetProperty(key).GetString()!.Replace(" ", ""));
    }
}

public sealed class AdapterTests
{
    [Theory]
    [InlineData(0x5702)]
    [InlineData(0x8297)]
    public void FusionRequiresVendorCollectionAndFeatureLength(ushort pid)
    {
        Assert.True(Probe.Matches(0x048D, pid, 0xFF89, 0xCC, 0, 0, 64));
        Assert.False(Probe.Matches(0x048D, pid, 0xFF89, 0xCC, 0, 0, 65));
        Assert.False(Probe.Matches(0x048D, pid, 0xFF89, 0xCD, 0, 0, 64));
        Assert.False(Probe.Matches(0x048D, pid, 0xFF88, 0xCC, 0, 0, 64));
    }

    [Theory]
    [InlineData(0x18F3)]
    [InlineData(0x1939)]
    [InlineData(0x19AF)]
    [InlineData(0x1AA6)]
    [InlineData(0x1BED)]
    public void AuraRequiresBothReportLengths(ushort pid)
    {
        Assert.True(Probe.Matches(0x0B05, pid, 0xFF72, 0xA1, 65, 65, 0));
        Assert.False(Probe.Matches(0x0B05, pid, 0xFF72, 0xA1, 64, 65, 0));
        Assert.False(Probe.Matches(0x0B05, pid, 0xFF72, 0xA1, 65, 64, 0));
        Assert.False(Probe.Matches(0x0B05, pid, 0x0001, 0xA1, 65, 65, 0));
    }

    [Fact]
    public void Aura19AfIsCollectionSpecific()
    {
        Assert.False(Probe.Matches(0x0B05, 0x19AF, 0xFF73, 0xA1, 65, 65, 0));
        Assert.False(Probe.Matches(0x0B05, 0x19AF, 0xFF72, 0xA2, 65, 65, 0));
    }

    [Theory]
    [InlineData(0x048D, 0x5701)]
    [InlineData(0x0B05, 0x1A52)]
    [InlineData(0x0B05, 0x1B11)]
    [InlineData(0x0B05, 0x1B8C)]
    public void UnverifiedIdsCannotAcquireAChannel(ushort vid, ushort pid)
    {
        Assert.Equal(BoardFamily.Unverified, Probe.Identify(vid, pid));
        Assert.False(Probe.Matches(vid, pid, 0xFF89, 0xCC, 65, 65, 64));
    }

    [Theory]
    [InlineData(0x0451, 0xACE1)]
    [InlineData(0x3679, 0x0001)]
    [InlineData(0x18D1, 0xD002)]
    [InlineData(0x048D, 0x18F3)]
    [InlineData(0x0B05, 0x5702)]
    public void RejectForbiddenOrCrossVendorIds(ushort vid, ushort pid) =>
        Assert.Equal(BoardFamily.Unknown, Probe.Identify(vid, pid));

    [Theory]
    [InlineData(0x32)]
    [InlineData(0x33)]
    [InlineData(0x60)]
    [InlineData(0x61)]
    [InlineData(0xFF)]
    public void FusionRejectsNonEffectOpcodesOnWrite(int opcode)
    {
        var packet = Fixture.Get("fusionPulse");
        packet[1] = (byte)opcode;
        Assert.False(WindowsReports.Allowed(BoardFamily.Gigabyte, packet));
    }

    [Theory]
    [InlineData(0x3B)]
    [InlineData(0x3F)]
    [InlineData(0x52)]
    [InlineData(0x82)]
    [InlineData(0xB0)]
    public void AuraRejectsOtherOperationsOnWrite(int opcode)
    {
        var packet = Fixture.Get("auraSaveBlocked");
        packet[1] = (byte)opcode;
        Assert.False(WindowsReports.Allowed(BoardFamily.Asus, packet));
    }

    [Fact]
    public void RejectsShutdownEffectsAndCrossProtocolPackets()
    {
        var packet = Fixture.Get("auraMode");
        packet[4] = 1;
        Assert.False(WindowsReports.Allowed(BoardFamily.Asus, packet));
        Assert.False(WindowsReports.Allowed(BoardFamily.Gigabyte, packet));
        Assert.False(WindowsReports.Allowed(BoardFamily.Asus, Fixture.Get("fusionPulse")));
    }

    [Fact]
    public void ManifestMatchesFixtureAndReadOnlyDefaults()
    {
        using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            "UniHub.Adapter.BoardRgbVendors", "manifest.json")));
        var m = json.RootElement;
        Assert.True(m.GetProperty("writeLocked").GetBoolean());
        Assert.False(m.GetProperty("verifiedOnHardware").GetBoolean());
        Assert.Equal("Read", m.GetProperty("access").GetString());
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Fixture.PathName))),
            m.GetProperty("fixtures")[0].GetProperty("sha256").GetString());
        foreach (var value in m.GetProperty("ids").EnumerateArray())
        {
            var id = value.GetString()!.Split(':');
            Assert.True(Probe.Identify(Convert.ToUInt16(id[0], 16), Convert.ToUInt16(id[1], 16))
                is BoardFamily.Asus or BoardFamily.Gigabyte);
        }
    }
}
