using System.Buffers.Binary;
using Fusion = UniHub.Adapter.BoardRgbVendors.GigabyteRgbFusion2Codec;
using Aura = UniHub.Adapter.BoardRgbVendors.AsusAuraUsbCodec;

namespace UniHub.Adapter.BoardRgbVendors.Tests;

public sealed class CodecTests
{
    private static AuraInfo Info => Aura.Decode(Fixture.Get("auraFirmware"), Fixture.Get("auraConfig"));

    [Fact]
    public void FusionInformationHasLittleEndianChipAndThreeIndependentOrders()
    {
        var info = Fusion.Decode(Fixture.Get("fusionInfo"));
        Assert.Equal(new FusionInfo(1, 2, "ITE TEST", new Version(1, 2, 3, 4), 0x12345678,
            "GRB", "RGB", "BGR"), info);
    }

    [Fact]
    public void FusionPulseMatchesCompleteFeatureReport()
    {
        Assert.Equal(Fixture.Get("fusionPulse"), Fusion.Effect(5, new(LightingMode.Pulse, 0x12, 0x34, 0x56, 255, 7)));
        Assert.Equal(Fixture.Get("fusionApply"), Fusion.Apply(0x20));
    }

    [Theory]
    [InlineData(0, 0x20, 1)]
    [InlineData(5, 0x25, 32)]
    [InlineData(6, 0x26, 64)]
    [InlineData(7, 0x27, 128)]
    public void FusionStaticUsesExactZoneAndBgr(byte zone, byte header, byte bit)
    {
        var data = Fusion.Effect(zone, new(LightingMode.Static, 1, 2, 3, 500));
        Assert.Equal(header, data[1]);
        Assert.Equal(bit, BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(2)));
        Assert.Equal(new byte[] { 1, 255, 0, 3, 2, 1, 0 }, data[11..18]);
        Assert.True(WindowsReports.Allowed(BoardFamily.Gigabyte, data));
    }

    [Theory]
    [InlineData(LightingMode.Pulse, -1, 2, 400, 400, 200)]
    [InlineData(LightingMode.Pulse, 6, 2, 1000, 1000, 200)]
    [InlineData(LightingMode.Pulse, 10, 2, 1600, 1600, 200)]
    [InlineData(LightingMode.Blink, 0, 3, 100, 100, 700)]
    [InlineData(LightingMode.Blink, 9, 3, 100, 100, 2500)]
    [InlineData(LightingMode.Cycle, 8, 4, 1100, 900, 0)]
    [InlineData(LightingMode.Cycle, 9, 4, 2500, 2300, 0)]
    public void TimingMatchesSource(LightingMode mode, int speed, byte code, int rise, int fall, int hold)
    {
        var data = Fusion.Effect(0, new(mode, Speed: speed, Brightness: -1));
        Assert.Equal(code, data[11]);
        Assert.Equal(0, data[12]);
        Assert.Equal(rise, BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(22)));
        Assert.Equal(fall, BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(24)));
        Assert.Equal(hold, BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(26)));
        Assert.Equal(mode == LightingMode.Cycle ? 7 : 0, data[30]);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(4, 0)]
    [InlineData(12, 1)]
    public void RejectMalformedFusionInformation(int index, byte value)
    {
        var data = Fixture.Get("fusionInfo");
        if (index == 4) Array.Clear(data, 4, 4);
        else data[index] = value;
        Assert.Throws<InvalidDataException>(() => Fusion.Decode(data));
        Assert.Throws<InvalidDataException>(() => Fusion.Decode(data[..63]));
    }

    [Fact]
    public void FusionGuardsZonesAndEffects()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Fusion.Apply(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Fusion.Effect(8, new(LightingMode.Static)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Fusion.Effect(1, new(LightingMode.Rainbow)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Fusion.Effect(1, new((LightingMode)255)));
    }

    [Fact]
    public void AuraConfigDecodesFixedAndAddressableSeparately()
    {
        Assert.Equal(new AuraInfo("AULA3-AR32-TEST", 3, 1, 2), Info);
        Assert.Equal(3, Info.ChannelCount);
        Assert.Equal(1, Info.FixedChannels);
        Assert.Equal(2, Aura.EffectChannel(Info, 0));
        Assert.Equal(0, Aura.EffectChannel(Info, 1));
        Assert.Equal(1, Aura.EffectChannel(Info, 2));
        Assert.Equal(0, Aura.EffectChannel(Info with { Firmware = "AURA" }, 0));
    }

    [Theory]
    [InlineData("auraFirmware", 0, 0)]
    [InlineData("auraFirmware", 1, 0x82)]
    [InlineData("auraFirmware", 2, 0)]
    [InlineData("auraConfig", 0, 0)]
    [InlineData("auraConfig", 1, 0xB0)]
    [InlineData("auraConfig", 6, 16)]
    [InlineData("auraConfig", 33, 4)]
    public void RejectInvalidAuraResponses(string which, int index, byte value)
    {
        var firmware = Fixture.Get("auraFirmware");
        var config = Fixture.Get("auraConfig");
        (which == "auraConfig" ? config : firmware)[index] = value;
        Assert.Throws<InvalidDataException>(() => Aura.Decode(firmware, config));
    }

    [Fact]
    public void RejectTruncatedAuraResponses()
    {
        Assert.Throws<InvalidDataException>(() => Aura.Decode(Fixture.Get("auraFirmware")[..64], Fixture.Get("auraConfig")));
        Assert.Throws<InvalidDataException>(() => Aura.Decode(Fixture.Get("auraFirmware"), Fixture.Get("auraConfig")[..64]));
    }

    [Theory]
    [InlineData(LightingMode.Off, 0)]
    [InlineData(LightingMode.Static, 1)]
    [InlineData(LightingMode.Pulse, 2)]
    [InlineData(LightingMode.Cycle, 4)]
    [InlineData(LightingMode.Rainbow, 5)]
    public void AuraEffectsUseHighMaskByteAndAbsoluteLedPosition(LightingMode mode, byte code)
    {
        var packets = Aura.Effect(Info with { FixedLeds = 8 }, 2, new(mode, 1, 2, 3)).ToArray();
        Assert.Equal(2, packets.Length);
        Assert.Equal(code, packets[0][5]);
        Assert.Equal(new byte[] { 0xEC, 0x36, 2, 0, 0 }, packets[1][..5]);
        Assert.All(packets[1][5..32], x => Assert.Equal(0, x));
        Assert.Equal(mode is LightingMode.Static or LightingMode.Pulse ? new byte[] { 1, 2, 3 } : new byte[3], packets[1][32..35]);
    }

    [Theory]
    [InlineData(1, 1, 0, 1)]
    [InlineData(20, 1, 0, 20)]
    [InlineData(21, 2, 20, 1)]
    [InlineData(255, 13, 240, 15)]
    public void AuraDirectAppliesOnlyOnFinalPacket(int count, int chunks, int offset, int lastCount)
    {
        var packets = Aura.Effect(Info, 2, new(LightingMode.DirectStatic, 255, 128, 0, 128, LedCount: count)).ToArray();
        Assert.Equal(1 + chunks, packets.Length);
        Assert.Equal(0xFF, packets[0][5]);
        Assert.All(packets[1..^1], x => Assert.Equal(1, x[2]));
        Assert.Equal(new byte[] { 0xEC, 0x40, 0x81, (byte)offset, (byte)lastCount, 128, 64, 0 }, packets[^1][..8]);
    }

    [Fact]
    public void AuraDirectFixedUsesChannelFour()
    {
        var data = Aura.Effect(Info, 0, new(LightingMode.DirectStatic, LedCount: 3)).Last();
        Assert.Equal(0x84, data[2]);
    }

    [Fact]
    public void AuraRejectsInvalidMaskModeChannelOrLength()
    {
        Assert.Throws<InvalidDataException>(() => Aura.Effect(Info with { FixedLeds = 16 }, 1, new(LightingMode.Static)).ToArray());
        Assert.Throws<ArgumentOutOfRangeException>(() => Aura.Effect(Info, 3, new(LightingMode.Static)).ToArray());
        Assert.Throws<ArgumentOutOfRangeException>(() => Aura.Normalize(new(LightingMode.Blink)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Aura.Normalize(new(LightingMode.DirectStatic, LedCount: 256)));
        Assert.Throws<InvalidDataException>(() => Aura.Effect(Info, 0, new(LightingMode.DirectStatic, LedCount: 2)).ToArray());
    }
}
