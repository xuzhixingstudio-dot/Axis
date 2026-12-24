using System.Text.Json;
using UniHub.Adapter.PlatformSensors;

namespace UniHub.Adapter.Telemetry.Tests;

public class Nct6687ReadOnlyCodecTests
{
    private static (byte[] Page, int Channel) Fixture()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "nct6687-readonly-page.json");
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        var root = json.RootElement;
        Assert.StartsWith("Synthetic", root.GetProperty("source").GetString());
        Assert.Equal("0x100", root.GetProperty("base").GetString());
        var page = Convert.FromHexString(string.Concat(root.GetProperty("hexRows").EnumerateArray().Select(r => r.GetString())));
        Assert.Equal(96, page.Length);
        return (page, root.GetProperty("thermistorChannel").GetInt32());
    }

    [Fact]
    public void DecodesSignedHalfDegreesMillivoltsAndBigEndianTachometersWithoutChangingInput()
    {
        var (page, channel) = Fixture();
        var before = page.ToArray();
        var sensors = Nct6687ReadOnlyCodec.Decode(page, channel);
        Assert.Equal(before, page);
        Assert.All(sensors, s =>
        {
            Assert.Equal("board", s.Hardware);
            Assert.Contains(s.Kind, new[] { "Temperature", "Voltage", "Fan" });
        });
        var values = sensors.ToDictionary(s => s.Name, s => s.Value);
        Assert.Equal(62.5m, values["CPU"]);
        Assert.Equal(33, values["System"]);
        Assert.Equal(54.5m, values["VRM MOS"]);
        Assert.Equal(44, values["PCH"]);
        Assert.Equal(30.5m, values["T_SENSOR"]);
        Assert.Equal(1.19m, values["VSOC"]);
        Assert.Equal(1.25m, values["Vcore"]);
        Assert.Equal(900, values["CPU Fan"]);
        Assert.Equal(2400, values["Pump Fan"]);
        Assert.Equal(900, values["System Fan #1"]);
        Assert.Equal(800, values["System Fan #2"]);
        Assert.Equal(700, values["System Fan #3"]);
        Assert.Equal(600, values["System Fan #4"]);
        Assert.Equal(0, values["System Fan #5"]);
        Assert.False(values.ContainsKey("System Fan #6"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(16)]
    public void DoesNotGuessExternalProbeRouting(int? channel) =>
        Assert.DoesNotContain(Nct6687ReadOnlyCodec.Decode(Fixture().Page, channel), s => s.Name == "T_SENSOR");

    [Fact]
    public void IgnoresInvalidChannelsAndPreservesNegativeFraction()
    {
        var (page, channel) = Fixture();
        page[0] = 0x80;
        page[2] = 0;
        page[4] = 127;
        page[14] = 0xfd;
        page[0x24] = page[0x25] = 0;
        page[0x28] = page[0x29] = 0xff;
        page[0x40] = page[0x41] = 0xff;
        var sensors = Nct6687ReadOnlyCodec.Decode(page, channel);
        Assert.DoesNotContain(sensors, s => s.Name is "CPU" or "System" or "VRM MOS" or "CPU Fan" or "VSOC" or "Vcore");
        Assert.Equal(-2.5m, Assert.Single(sensors, s => s.Name == "T_SENSOR").Value);
    }

    [Fact]
    public void RejectsIncompleteOrBlankPagesAndIgnoresUnrelatedBytes()
    {
        var (page, channel) = Fixture();
        Assert.Empty(Nct6687ReadOnlyCodec.Decode(page[..^1]));
        Assert.Empty(Nct6687ReadOnlyCodec.Decode(new byte[96]));
        Assert.Empty(Nct6687ReadOnlyCodec.Decode(Enumerable.Repeat(byte.MaxValue, 96).ToArray()));
        Assert.Equal(Nct6687ReadOnlyCodec.Decode(page, channel),
            Nct6687ReadOnlyCodec.Decode([.. page, 0xde, 0xad], channel));
    }

    [Theory]
    [InlineData(-40)]
    [InlineData(-30)]
    [InlineData(125)]
    public void CalibratedInputsOmitOpenProbesAndUnknownDividers(int sentinel)
    {
        var page = new byte[96];
        page[10] = 53;
        page[11] = 128;
        page[12] = page[14] = unchecked((byte)sentinel);
        for (int i = 0x20; i < 0x40; i += 2) page[i] = 0x40;
        var sensors = Nct6687ReadOnlyCodec.Decode(page, 6);
        Assert.Equal(53.5m, Assert.Single(sensors, s => s.Kind == "Temperature" && s.Name == "Aux").Value);
        Assert.DoesNotContain(sensors, s => s.Name == "T_SENSOR");
        Assert.Equal(["+12V", "+5V", "VSOC", "DIMM", "Vcore", "+3.3V", "AVSB", "VREF"],
            sensors.Where(s => s.Kind == "Voltage").Select(s => s.Name));
    }
}
