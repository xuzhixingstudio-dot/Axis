using System.Text.Json;

namespace UniHub.Adapter.QmkVia.Tests;

public sealed class CodecTests
{
    private static readonly JsonElement Samples = JsonSerializer.Deserialize<JsonElement>(
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "UniHub.Adapter.QmkVia", "fixtures", "via.json")));

    private static byte[] Sample(string key)
    {
        var bytes = new byte[32];
        Convert.FromHexString(Samples.GetProperty(key).GetString()!).CopyTo(bytes, 0);
        return bytes;
    }

    [Theory]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    public void BigEndianVersionWithAndWithoutReportId(int version)
    {
        var payload = Sample("version12");
        payload[2] = (byte)version;
        var request = Codec.Version();
        Assert.Equal(version, Codec.Protocol(Codec.Decode(request, payload)));
        Assert.Equal(version, Codec.Protocol(Codec.Decode(request, [0, .. payload])));
        Assert.Equal(2, Codec.Decode(Codec.Layers(), Sample("layers"))[0]);
    }

    [Theory]
    [InlineData(0x06)]
    [InlineData(0x08)]
    [InlineData(0x09)]
    [InlineData(0x0A)]
    [InlineData(0x0B)]
    [InlineData(0x10)]
    [InlineData(0x13)]
    [InlineData(0xFF)]
    public void RejectResetJumpSavesBulkWriteAndBareLightingAtBothBoundaries(int opcode)
    {
        Assert.Throws<InvalidDataException>(() => Codec.Frame((byte)opcode));
        var forged = Codec.Version();
        forged[0] = (byte)opcode;
        Assert.Throws<InvalidDataException>(() => Codec.Report(forged, 12, LightingKind.RgbMatrix));
        Assert.Throws<InvalidDataException>(() => Codec.Report(forged, 9, LightingKind.RgbLight));
    }

    [Fact]
    public void OnlyTypedLightingQueryWithKnownSchemaCanUse08()
    {
        var get = Sample("matrixBrightness");
        Assert.Throws<InvalidDataException>(() => Codec.Frame(get));
        Assert.Throws<InvalidDataException>(() => Codec.Report(get, 12, LightingKind.None));
        Assert.Throws<InvalidDataException>(() => Codec.Report(get, 12, LightingKind.RgbLight));
        Assert.Throws<InvalidDataException>(() => Codec.Report(get, 13, LightingKind.RgbMatrix));
        get[3] = 1;
        Assert.Throws<InvalidDataException>(() => Codec.Report(get, 12, LightingKind.RgbMatrix));
        get[3] = 0;
        get[2] = 5;
        Assert.Throws<InvalidDataException>(() => Codec.Report(get, 12, LightingKind.RgbMatrix));
    }

    [Theory]
    [InlineData(0x5C00)]
    [InlineData(0x7C00)]
    [InlineData(0x7C03)]
    [InlineData(0xFFFF)]
    public void NoBindingSystemOrUnknownActions(int code)
    {
        Assert.Throws<InvalidDataException>(() => Codec.Bind(default, (ushort)code));
        Assert.False(Codec.CanBind((ushort)code));
    }

    [Fact]
    public void PositionOffsetAndWordsAreBigEndian()
    {
        Position position = new(1, 2, 3);
        Assert.Equal(Sample("getKey"), Codec.Key(position));
        Assert.Equal(Sample("setKey"), Codec.Bind(position, 4));
        Assert.Equal(0x5C00, Codec.Word(Codec.Decode(Codec.Key(position), Sample("getKeyReply"))));
        Assert.Equal(Sample("block"), Codec.Block(284, 4));
        var data = Codec.Decode(Codec.Block(284, 4), Sample("blockReply"));
        Assert.Equal("KC_A", Codec.KeyName(Codec.Word(data)));
        Assert.Equal("RSFT(KC_QUOT)", Codec.KeyName(Codec.Word(data.AsSpan(2))));
        Assert.Equal("0xFEFE", Codec.KeyName(0xFEFE));
        Assert.Equal("KC_F12", Codec.KeyName(69));
        Assert.Equal("KC_RGUI", Codec.KeyName(231));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 29)]
    [InlineData(0, 30)]
    [InlineData(1, 2)]
    [InlineData(65534, 4)]
    public void RejectMisalignedOrOversizedReads(int offset, int size) =>
        Assert.Throws<InvalidDataException>(() => Codec.Block(offset, size));

    [Fact]
    public void RejectWrongIdLengthCommandPositionOrAck()
    {
        var key = Sample("getKey");
        var reply = Sample("getKeyReply");
        Assert.Throws<InvalidDataException>(() => Codec.Decode(key, [1, .. reply]));
        Assert.Throws<InvalidDataException>(() => Codec.Decode(key, reply[..31]));
        Assert.Throws<InvalidDataException>(() => Codec.Decode(key, Sample("blockReply")));
        reply[2]++;
        Assert.Throws<InvalidDataException>(() => Codec.Decode(key, reply));
        Assert.Throws<InvalidDataException>(() => Codec.Decode(Sample("setKey"), Codec.Bind(new(1, 2, 3), 5)));
        Assert.Throws<InvalidDataException>(() => Codec.Decode(Sample("block"), Codec.Block(282, 4)));
    }

    [Fact]
    public void LightingMatchesIndependentVectors()
    {
        Lighting target = new(4, 50, new(0x11, 0x22, 128));
        Assert.Equal(Sample("legacyColor"), Codec.Light(9, LightingKind.RgbLight, Field.Color));
        Assert.Equal(Sample("legacyColorSet"), Codec.Light(10, LightingKind.RgbMatrix, Field.Color, target));
        Assert.Equal(Sample("matrixBrightness"), Codec.Light(11, LightingKind.RgbMatrix, Field.Brightness));
        Assert.Equal(Sample("matrixBrightnessSet"), Codec.Light(12, LightingKind.RgbMatrix, Field.Brightness, target));
        Assert.Equal(Sample("matrixColor"), Codec.Light(12, LightingKind.RgbMatrix, Field.Color));
        Assert.Equal(Sample("matrixColorSet"), Codec.Light(12, LightingKind.RgbMatrix, Field.Color, target));
        Assert.Equal(Sample("rgbLightSpeed"), Codec.Light(12, LightingKind.RgbLight, Field.Speed));
        Assert.Equal(50, target.Percent);
        for (int i = 0; i <= 100; i++)
            Assert.Equal(i, new Lighting(1, 0, new(0, 0, Codec.Brightness(i))).Percent);
        Assert.Throws<ArgumentOutOfRangeException>(() => Codec.Brightness(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Codec.Brightness(101));
    }
}
