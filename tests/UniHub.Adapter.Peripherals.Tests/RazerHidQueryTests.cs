using System.Text.Json;
using UniHub.Adapter.PointerHid;

namespace UniHub.Adapter.Peripherals.Tests;

public sealed class RazerHidQueryTests
{
    [Fact]
    public void OnlySixReadCommandsAndViperTransaction()
    {
        var queries = Enum.GetValues<Query>();
        Assert.Equal(6, queries.Length);
        int[] codes = [0x0081, 0x0780, 0x0784, 0x0485, 0x0085, 0x00C0];
        foreach (var q in queries)
        {
            var frame = RazerHidQuery.Encode(q, 0x1F);
            Assert.Equal(91, frame.Length);
            Assert.Equal(0, frame[0]);
            Assert.Equal(31, frame[2]);
            Assert.Equal(codes[(int)q], frame[7] * 256 + frame[8]);
            Assert.Equal(0, frame[9]);
            Assert.All(frame[10..89], b => Assert.Equal(0, b));
            Assert.Equal(0, frame[3..90].Aggregate(0, (x, y) => x ^ y));
            Assert.Throws<ArgumentOutOfRangeException>(() => RazerHidQuery.Encode(q, 63));
            Assert.Throws<ArgumentOutOfRangeException>(() => RazerHidQuery.Encode(q, 0xff));
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => RazerHidQuery.Encode((Query)6, 31));
    }

    [Theory]
    [InlineData(Query.GetFirmwareVersion, "0102", 1, 2)]
    [InlineData(Query.GetBatteryLevel, "0080", 50, null)]
    [InlineData(Query.GetChargingStatus, "0001", 1, null)]
    [InlineData(Query.GetDpiXY, "0106400320", 1600, 800)]
    [InlineData(Query.GetPollRate, "02", 500, null)]
    [InlineData(Query.GetPollRate2, "0001", 8000, null)]
    public void DecodeOnlyCorrelatedSuccessfulReplies(Query q, string hex, int value, int? second)
    {
        var frame = RazerHidQuery.Encode(q, 31);
        frame[1] = 2;
        if (q == Query.GetPollRate2) frame[6] = 2;
        Convert.FromHexString(hex).CopyTo(frame, 9);
        frame[89] = (byte)frame[3..89].Aggregate(0, (a, b) => a ^ b);
        Assert.Equal(new Reading(q, 31, 2, value, second), RazerHidQuery.Decode(q, 31, frame));
        frame[2] = 63;
        Assert.Null(RazerHidQuery.Decode(q, 31, frame).Value);
        frame[2] = 31;
        Assert.Null(RazerHidQuery.Decode(q, 31, frame[..90]).Value);
        frame[1] = 4;
        Assert.Null(RazerHidQuery.Decode(q, 31, frame).Value);
        frame[1] = 2;
        frame[89] ^= 1;
        Assert.Null(RazerHidQuery.Decode(q, 31, frame).Value);
    }

    [Fact]
    public void ReferenceTimeoutsMatchEachRequestByteForByte()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "viper-reference-timeout.json");
        using var sample = JsonDocument.Parse(File.ReadAllBytes(path));
        var reports = sample.RootElement.GetProperty("reports").EnumerateArray().ToArray();
        Assert.Equal(Enum.GetValues<Query>().Length, reports.Length);
        foreach (var item in reports)
        {
            var q = Enum.Parse<Query>(item.GetProperty("query").GetString()!);
            var response = Convert.FromHexString(item.GetProperty("response").GetString()!);
            Assert.Equal(item.GetProperty("request").GetString(), Convert.ToHexString(RazerHidQuery.Encode(q, 31)));
            Assert.Equal(new Reading(q, 31, 4), RazerHidQuery.Decode(q, 31, response));
        }
    }

    [Fact]
    public void ReceiverWithoutSuccessfulGetHasNoReadings()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "reference-mouse.json");
        var sample = JsonSerializer.Deserialize<Reading[]>(File.ReadAllBytes(path))!;
        Assert.Equal(Enum.GetValues<Query>(), sample.Select(r => r.Query));
        Assert.All(sample, r => { Assert.Equal((byte)4, r.Status); Assert.Null(r.Value); });
    }
}
