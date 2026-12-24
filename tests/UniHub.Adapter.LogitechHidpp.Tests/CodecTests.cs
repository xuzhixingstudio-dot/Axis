using System.Text.Json;

namespace UniHub.Adapter.LogitechHidpp.Tests;

public class CodecTests
{
    [Fact]
    public void PublishedFramesIncludeAnEmptyWriteAck()
    {
        using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures", "hidpp.json")));
        var decoded = json.RootElement.GetProperty("frames").EnumerateArray().Select(pair =>
        {
            var request = Convert.FromHexString(pair[0].GetString()!);
            var response = Convert.FromHexString(pair[1].GetString()!);
            Assert.Equal(request, Codec.Encode(request[1], request[2], (byte)(request[3] >> 4),
                (byte)(request[3] & 15), request.AsSpan(4, 3), true));
            return Assert.IsType<byte[]>(Codec.Decode(request, response));
        }).ToArray();
        Assert.Equal(new byte[] { 4, 2, 0x67 }, decoded[0][..3]);
        Assert.Equal(1, decoded[1][0]);
        Assert.Equal(new RangeSpec(100, 25600, 50), Assert.Single(Codec.DpiChoices(0, decoded[2])));
        Assert.All(decoded[3], b => Assert.Equal(0, b));
    }

    [Fact]
    public void ShortRequestRequiresSlotFeatureFunctionSoftwareAndPingEcho()
    {
        byte[] request = Codec.Encode(1, 0, 1, 9, [0, 0, 42], false);
        Assert.Equal(Convert.FromHexString("1001001900002A"), request);
        Assert.Equal(new byte[] { 2, 1, 42 }, Codec.Decode(request, [16, 1, 0, 25, 2, 1, 42]));
        foreach (int index in new[] { 1, 2, 3, 6 })
        {
            var other = request.ToArray();
            other[index]++;
            Assert.Null(Codec.Decode(request, other));
        }
        Assert.Null(Codec.Decode(request, [16, 1, 0, 16, 2, 1, 42]));
        Assert.Null(Codec.Decode(request, [16, 1, 143, 0, 24, 9, 0]));
    }

    [Theory]
    [InlineData(0x10, 20)]
    [InlineData(0x11, 7)]
    [InlineData(0x12, 20)]
    [InlineData(0x10, 6)]
    public void MalformedReportRejected(byte id, int size)
    {
        var bytes = new byte[size];
        bytes[0] = id;
        Assert.Throws<InvalidDataException>(() => Codec.Decode(new byte[7], bytes));
    }

    [Theory]
    [InlineData(0x8F, 3, Error.InvalidArgument)]
    [InlineData(0x8F, 4, Error.HostUnavailable)]
    [InlineData(0x8F, 8, Error.UnknownDevice)]
    [InlineData(0x8F, 9, Error.ResourceError)]
    [InlineData(0x8F, 10, Error.HostUnavailable)]
    [InlineData(0xFF, 2, Error.InvalidArgument)]
    [InlineData(0xFF, 9, Error.Unsupported)]
    public void ErrorFramesPreserveProtocolAndRawCode(byte format, byte code, Error expected)
    {
        var reply = new byte[format == 0x8F ? 7 : 20];
        new byte[] { (byte)(format == 0x8F ? 16 : 17), 1, format, 3, 0x38, code }.CopyTo(reply, 0);
        var ex = Assert.Throws<ProtocolException>(() => Codec.Decode([16, 1, 3, 0x38, 0, 0, 0], reply));
        Assert.Equal((format, code, expected), (ex.Format, ex.Code, ex.Error));
    }

    [Theory]
    [InlineData(0x1000, "502000", 80, null, Charge.Discharging)]
    [InlineData(0x1000, "000004", null, null, Charge.Slow)]
    [InlineData(0x1001, "0FA088", null, 4000, Charge.Charging)]
    [InlineData(0x1001, "100081", null, 4096, Charge.Full)]
    [InlineData(0x1001, "0E1082", null, 3600, Charge.NotCharging)]
    [InlineData(0x1004, "500401", 80, null, Charge.Charging)]
    [InlineData(0x1004, "000100", 0, null, Charge.Discharging)]
    [InlineData(0x1004, "FF0006", null, null, Charge.Fault)]
    public void PowerTelemetry(ushort feature, string payload, int? percent, int? mv, Charge state)
    {
        var value = Codec.Battery(feature, Convert.FromHexString(payload));
        Assert.Equal((percent, mv, state), (value.Percent, value.Millivolts, value.State));
        if (percent == null) Assert.Null(value.Battery);
    }

    [Fact]
    public void SparseDpiAndZeroMeansDefault()
    {
        var choices = Codec.DpiChoices(1, Convert.FromHexString("01019003200640000000000000000000"));
        var sensor = new Sensor(1, Codec.CurrentDpi(1, [1, 0, 0, 3, 32]), choices);
        Assert.Equal(800, sensor.Current);
        Assert.True(sensor.Supports(1600));
        Assert.False(sensor.Supports(1200));
        Assert.Throws<InvalidDataException>(() => Codec.CurrentDpi(1, [0, 3, 32]));
        Assert.Throws<InvalidDataException>(() => Codec.DpiChoices(0, [0, 3, 32]));
    }

    [Theory]
    [InlineData("00e0320640")]
    [InlineData("000190e0000640")]
    [InlineData("000190e0320641")]
    [InlineData("000190e0320064")]
    public void BadStepsNeverEnableWrites(string bytes) =>
        Assert.Throws<InvalidDataException>(() => Codec.DpiChoices(0, Convert.FromHexString(bytes.PadRight(32, '0'))));

    [Fact]
    public void RateFormatsHaveDifferentMasksAndCodes()
    {
        Assert.Equal<int>([125, 250, 500, 1000], Codec.RateOptions(0x8060, [0x8B]));
        Assert.Equal<int>([125, 250, 500, 1000, 2000, 4000, 8000], Codec.RateOptions(0x8061, [0, 127]));
        Assert.Equal<int>([1000, 8000], Codec.RateOptions(0x8061, [0, 0x48]));
        Assert.Equal(125, Codec.Hertz(0x8060, 8));
        Assert.Equal(125, Codec.Hertz(0x8061, 0));
        Assert.Equal(6, Codec.RateCode(0x8061, 8000));
        Assert.Throws<ArgumentOutOfRangeException>(() => Codec.RateCode(0x8060, 8000));
        Assert.Throws<InvalidDataException>(() => Codec.Hertz(0x8061, 7));
    }
}
