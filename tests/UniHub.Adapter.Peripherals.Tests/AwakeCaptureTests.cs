using System.Text.Json;
using P = UniHub.Adapter.PointerHid;
using H = UniHub.Adapter.HeadsetHid;

namespace UniHub.Adapter.Peripherals.Tests;

public sealed class AwakeCaptureTests
{
    private static JsonElement Load(string name) => JsonSerializer.Deserialize<JsonElement>(
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures", name + "-awake-live.json")));

    private static byte[] Bytes(JsonElement data, string key) =>
        Convert.FromHexString(data.GetProperty(key).GetString()!);

    [Fact]
    public void MouseReportsTwoStagesAndDoesNotConfirmSecondLayer()
    {
        var data = Load("viper-v4").GetProperty("baseline");
        var table = P.Codec.DecodeDpi(P.Codec.Frame(4, 0x86, Bytes(data, "P0486"), 2));
        Assert.Equal(1, table.ActiveIndex);
        Assert.Equal([new P.DpiStage(800, 800), new P.DpiStage(2000, 2000)], table.Stages.ToArray());
        Assert.Equal(new P.MouseRotation(false, 0), P.SynapseCodec.DecodeRotation(Bytes(data, "P0B94")));
        Assert.Equal(new P.Tracking(false, false, 2, 2, 1), P.SynapseCodec.DecodeTracking(
            Bytes(data, "P0B83"), Bytes(data, "P0B8B"), Bytes(data, "P0B85")));
        foreach (var button in Enum.GetValues<P.ViperButton>())
        {
            string key = $"P028C-{(byte)button:X2}-";
            Assert.NotNull(P.ButtonCodec.Decode(new(button, P.ButtonLayer.Standard), Bytes(data, key + "0")));
            Assert.Null(P.ButtonCodec.Decode(new(button, (P.ButtonLayer)1), Bytes(data, key + "1")));
        }
    }

    [Theory]
    [InlineData("viper-v4", 5)]
    [InlineData("h9-ii", 4)]
    public void EachSettingHasAnIndependentTargetAndByteExactRestoration(string name, int count)
    {
        var capture = Load(name);
        var rows = capture.GetProperty("roundTrips");
        Assert.Equal(count, rows.GetArrayLength());
        foreach (var row in rows.EnumerateArray())
        {
            string key = row.GetProperty("query").GetString()!;
            var original = Bytes(capture.GetProperty("baseline"), key);
            Assert.Equal(original, Bytes(row, "before"));
            Assert.Equal(original, Bytes(row, "restored"));
            var target = Bytes(row, "targetRead");
            Assert.NotEqual(original, target);
            byte[] expected = key switch
            {
                "H41" => H.Codec.EncodeAnc(AncMode.NoiseCancel, 2)[13..17],
                "H23" => H.Codec.EncodeSidetone(3, 2)[13..15],
                "H22" => H.Codec.EncodeBalance(50, 2)[13..14],
                "H08" => [.. original[..5], .. H.Codec.EncodeAutoPowerOff(30, 2)[13..15], .. original[7..]],
                "P0486" => [.. original[..11], 7, 209, 7, 209, .. original[15..]],
                "P00C0" => P.Codec.EncodePolling(2000)[9..11],
                "P0B94" => P.SynapseCodec.EncodeRotation(new(true, 1))[9..12],
                "P0783" => P.Codec.EncodeSleep(360)[9..11],
                "P0781" => P.Codec.EncodeThreshold(35)[9..10],
                _ => throw new InvalidDataException()
            };
            Assert.Equal(expected, target);
        }
    }
}
