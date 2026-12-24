using System.Text.Json;
using P = UniHub.Adapter.PointerHid;
using H = UniHub.Adapter.HeadsetHid;
using G = UniHub.Adapter.GamepadHid;

namespace UniHub.Adapter.Peripherals.Tests;

public sealed class CodecTests
{
    [Fact]
    public void ViperReportIdOffsetAndXor()
    {
        var frame = P.Codec.EncodePolling(8000);
        Assert.Equal(91, frame.Length);
        Assert.Equal(Convert.FromHexString("00001F0000000200400101"), frame[..11]);
        Assert.Equal(0x42, frame[89]);
        Assert.True(P.Codec.ValidFrame(frame));
        Assert.False(P.Codec.ValidFrame(frame[1..]));
        frame[0] = 1;
        Assert.False(P.Codec.ValidFrame(frame));
        frame[0] = 0;
        frame[88] ^= 1;
        Assert.Throws<InvalidDataException>(() => P.Codec.DecodePolling(frame));
    }

    [Theory]
    [InlineData(125, 0x40)]
    [InlineData(500, 0x10)]
    [InlineData(1000, 8)]
    [InlineData(2000, 4)]
    [InlineData(4000, 2)]
    [InlineData(8000, 1)]
    public void PollingReadback(int hz, byte code)
    {
        byte[] frame = P.Codec.EncodePolling(hz);
        Assert.Equal(code, frame[10]);
        Assert.Equal(hz, P.Codec.DecodePolling(frame));
        frame[1] = 2;
        frame[8] |= 0x80;
        frame[89] ^= 0x80;
        Assert.Equal(hz, P.Codec.DecodePolling(frame));
        frame[1] = 1; // busy
        Assert.Throws<InvalidDataException>(() => P.Codec.DecodePolling(frame));
        Assert.Throws<ArgumentOutOfRangeException>(() => P.Codec.EncodePolling(hz + 1));
    }

    [Fact]
    public void ViperDpiStagesUseIndependentBigEndianAxesAndSingleDpiSteps()
    {
        P.DpiTable table = new(1, [new(100, 50000), new(801, 802)]);
        byte[] frame = P.Codec.EncodeDpi(table);
        Assert.Equal(Convert.FromHexString("010202000064C350"), frame[9..17]);
        var decoded = P.Codec.DecodeDpi(frame);
        Assert.Equal(1, decoded.ActiveIndex);
        Assert.Equal(table.Stages.ToArray(), decoded.Stages.ToArray());
        Assert.Throws<ArgumentOutOfRangeException>(() => P.Codec.EncodeDpi(new(0, [new(99, 100)])));
        Assert.Throws<ArgumentOutOfRangeException>(() => P.Codec.EncodeDpi(new(0, [new(100, 50001)])));
        Assert.Throws<ArgumentOutOfRangeException>(() => P.Codec.EncodeDpi(table with { ActiveIndex = 2 }));
        frame[11] = 4;
        frame[89] ^= 6;
        Assert.Throws<InvalidDataException>(() => P.Codec.DecodeDpi(frame));
    }

    [Fact]
    public void CalibrationIsSeparateFromDeviceFrames()
    {
        var model = new P.Calibration(3, true, -12.25m);
        var bytes = P.Codec.EncodeCalibrationModel(model);
        Assert.False(P.Codec.ValidFrame(bytes));
        Assert.Equal(model, P.Codec.DecodeCalibrationModel(bytes));
        Assert.Throws<ArgumentOutOfRangeException>(() => P.Codec.EncodeCalibrationModel(new(0, false, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => P.Codec.EncodeCalibrationModel(new(1, true, 31)));
        bytes[1] = 2;
        Assert.Throws<InvalidDataException>(() => P.Codec.DecodeCalibrationModel(bytes));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(73, false)]
    [InlineData(100, true)]
    public void BatteryRoundTripAndRejectInvalidData(int percent, bool charging)
    {
        Battery battery = new(percent, charging);
        var (level, charge) = P.Codec.EncodeBatterySample(battery);
        Assert.Equal(battery, P.Codec.DecodeBattery(level, charge));
        Assert.Throws<InvalidDataException>(() => P.Codec.DecodeBattery(charge, level));
        var frame = H.Codec.EncodeBatterySample(battery, 0xFFFF);
        Assert.Equal(battery, H.Codec.DecodeBattery(frame));
        frame[14]++;
        Assert.Throws<InvalidDataException>(() => H.Codec.DecodeBattery(frame));
    }

    [Theory]
    [InlineData(AncMode.Off, 0)]
    [InlineData(AncMode.NoiseCancel, 1)]
    [InlineData(AncMode.Ambient, 2)]
    public void AncWireMappingAndChecksum(AncMode mode, int code)
    {
        var frame = H.Codec.EncodeAnc(mode, 0xFF);
        Assert.Equal(code, frame[13]);
        Assert.Equal((0xFF + code + 0xF0) & 255, frame[17]);
        Assert.Equal(mode, H.Codec.DecodeAnc(frame));
        frame[17] ^= 1;
        Assert.False(H.Codec.ValidFrame(frame));
    }

    [Fact]
    public void GameChatMatchesPublishedCommandAndReturn()
    {
        var command = H.Codec.EncodeBalance(30, 101);
        Assert.Equal(Convert.FromHexString("020D0100FC0996C341220265001E41"), command[..15]);
        Assert.Equal(30, H.Codec.DecodeBalance(command));
        var reply = new byte[64];
        Convert.FromHexString("020D04FF0A0096C3142210010032D2").CopyTo(reply, 0);
        Assert.Equal(50, H.Codec.DecodeBalance(reply));
        Assert.Throws<InvalidDataException>(() => H.Codec.DecodeBattery(reply));
        Assert.Throws<ArgumentOutOfRangeException>(() => H.Codec.EncodeBalance(101, 0));
        reply[1] = 63;
        Assert.False(H.Codec.ValidFrame(reply));
    }

    [Fact]
    public void EqEnforcesBandCountGainAndChecksum()
    {
        int[] gains = [-12, -1, 0, 1, 2, 3, 4, 5, 6, 12];
        var model = H.Codec.EncodeEqModel(gains);
        Assert.False(H.Codec.ValidFrame(model));
        Assert.Equal(gains, H.Codec.DecodeEqModel(model));
        model[4]++;
        Assert.Throws<InvalidDataException>(() => H.Codec.DecodeEqModel(model));
        Assert.Throws<ArgumentException>(() => H.Codec.EncodeEqModel(gains[..9]));
        gains[0] = -13;
        Assert.Throws<ArgumentOutOfRangeException>(() => H.Codec.EncodeEqModel(gains));
    }

    [Fact]
    public void IndependentUsbAndBluetoothVectors()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "fixtures", "dualsense-edge-sample.json");
        using var file = JsonDocument.Parse(File.ReadAllText(path));
        var sample = file.RootElement.GetProperty("syntheticInputHex");
        var usb = Convert.FromHexString(sample.GetProperty("usbFull").GetString()!);
        var bt = Convert.FromHexString(sample.GetProperty("bluetoothCharging").GetString()!);
        Assert.Equal(0xCBF43926u, G.Codec.Crc32("123456789"u8));
        Assert.Equal(new G.Power(100, G.ChargeState.Full), G.Codec.DecodeBattery(usb));
        Assert.Equal(new G.Power(75, G.ChargeState.Charging), G.Codec.DecodeBattery(bt));
        Assert.Equal(bt, G.Codec.EncodeBatterySample(7, G.ChargeState.Charging, true));
        bt[54] ^= 1;
        Assert.Throws<InvalidDataException>(() => G.Codec.DecodeBattery(bt));
        Assert.Throws<InvalidDataException>(() => G.Codec.DecodeBattery(usb[..10]));
        usb[53] = 0xF0;
        Assert.Null(G.Codec.DecodeBattery(usb).Percent);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TriggerModesUseOutputSchema(bool bluetooth)
    {
        var modes = new G.Triggers(G.Effect.Weapon, G.Effect.Feedback);
        var frame = G.Codec.EncodeTriggers(modes, new byte[10], new byte[10], bluetooth);
        Assert.Equal(0x21, frame[bluetooth ? 13 : 11]);
        Assert.Equal(0x25, frame[bluetooth ? 24 : 22]);
        Assert.Equal(modes, G.Codec.DecodeTriggers(frame));
        Assert.Throws<InvalidDataException>(() => G.Codec.DecodeBattery(frame));
        frame[bluetooth ? 77 : 1] = 0;
        if (bluetooth) frame[4] ^= 1;
        Assert.Throws<InvalidDataException>(() => G.Codec.DecodeTriggers(frame));
    }

    [Fact]
    public void ProfileBodyAndOrderedChunks()
    {
        var profile = new G.Profile(G.ProfileSlot.Cross, 5, 12, null, 0x05);
        var body = G.Codec.EncodeProfileSample(profile);
        Assert.Equal(profile, G.Codec.DecodeProfileBody(profile.Slot, body));
        byte[] Chunk(int index)
        {
            byte[] report = new byte[64];
            report[0] = (byte)((int)profile.Slot + index);
            report[1] = (byte)index;
            body.AsSpan(index * 58, 58).CopyTo(report.AsSpan(2));
            return report;
        }
        Assert.Equal(profile, G.Codec.DecodeProfileReports(Chunk(0), Chunk(1), Chunk(2)));
        Assert.Throws<InvalidDataException>(() => G.Codec.DecodeProfileReports(Chunk(0), Chunk(2), Chunk(1)));
        body[110] ^= 1;
        Assert.Throws<InvalidDataException>(() => G.Codec.DecodeProfileBody(profile.Slot, body));
        Assert.Throws<ArgumentOutOfRangeException>(() => G.Codec.EncodeProfileSample(profile with { RightPaddle = 15 }));
    }
}
