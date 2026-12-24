using UniHub.Adapter.PointerHid;

namespace UniHub.Adapter.Peripherals.Tests;

public sealed class ViperCodecTests
{
    private static void AssertFrame(byte[] frame, string prefix)
    {
        var header = Convert.FromHexString(prefix);
        Assert.Equal(91, frame.Length);
        Assert.Equal(header, frame[..header.Length]);
        Assert.All(frame[header.Length..89], b => Assert.Equal(0, b));
        Assert.Equal(frame[3..89].Aggregate(0, (a, b) => a ^ b), frame[89]);
        Assert.Equal(0, frame[90]);
    }

    [Fact]
    public void BigEndianDpiAndPollingAreTheOnlySettings()
    {
        AssertFrame(RazerHidCodec.SetDpiXY(801, 50000), "00001F000000070405010321C3500000");
        AssertFrame(RazerHidCodec.SetPollRate(125), "00001F00000001000508");
        AssertFrame(RazerHidCodec.SetPollRate(500), "00001F00000001000502");
        AssertFrame(RazerHidCodec.SetPollRate(1000), "00001F00000001000501");
        foreach (int hz in Codec.Rates)
            AssertFrame(RazerHidCodec.SetPollRate2(hz), $"00001F00000002004001{8000 / hz:X2}");
        Assert.Throws<ArgumentOutOfRangeException>(() => RazerHidCodec.SetDpiXY(99, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => RazerHidCodec.SetDpiXY(100, 50001));
        Assert.Throws<ArgumentOutOfRangeException>(() => RazerHidCodec.SetPollRate(8000));
        Assert.Throws<ArgumentOutOfRangeException>(() => RazerHidCodec.SetPollRate2(250));
    }

    [Fact]
    public void NoRawReportOrFirmwareSetterAndInvalidOperationsNeverReachTransport()
    {
        var methods = typeof(RazerHidCodec).GetMethods().Where(m => m.IsStatic && m.IsPublic);
        Assert.Equal(["SetDpiXY", "SetPollRate", "SetPollRate2"], methods.Select(m => m.Name).Order());
        Assert.All(methods.SelectMany(m => m.GetParameters()), p => Assert.Equal(typeof(int), p.ParameterType));
        Assert.DoesNotContain(typeof(Driver).GetMethods(), m =>
            m.GetParameters().Any(p => p.ParameterType == typeof(byte[]) || p.ParameterType == typeof(Query)));
        using var session = new ViperSession(_ => throw new Exception(), _ => throw new Exception(), _ => { }, () => { });
        foreach (var q in new[] { Query.GetFirmwareVersion, Query.GetBatteryLevel, Query.GetChargingStatus,
            Query.GetPollRate, (Query)int.MinValue, (Query)int.MaxValue })
            Assert.Throws<ArgumentOutOfRangeException>(() => session.Apply(new(q, 31, 2), new(".", "unused"), 1000, null));
    }

    [Theory]
    [InlineData(Query.GetDpiXY, "01006303200000")]
    [InlineData(Query.GetDpiXY, "010320C3510000")]
    [InlineData(Query.GetPollRate2, "0100")]
    [InlineData(Query.GetPollRate2, "0120")]
    [InlineData(Query.GetPollRate2, "FF01")]
    [InlineData(Query.GetPollRate2, "01")]
    public void StatusAloneAndUndeclaredPaddingAreNeverEvidence(Query query, string payload)
    {
        var frame = RazerHidQuery.Encode(query, 31);
        frame[1] = 2;
        frame[6] = (byte)(payload.Length / 2);
        frame[10] = 1;
        Convert.FromHexString(payload).CopyTo(frame, 9);
        frame[89] = Codec.Xor(frame);
        Assert.Null(RazerHidQuery.Decode(query, 31, frame).Value);
    }
}
