using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using UniHub.Shared;

namespace UniHub.Ipc.Tests;

public sealed class FrameTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(Frames.MaxBytes + 1)]
    public async Task InvalidLengthRejectedBeforeBodyRead(int size)
    {
        using var stream = new MemoryStream(BitConverter.GetBytes(size));
        await Assert.ThrowsAsync<InvalidDataException>(async () => await Frames.ReadAsync<UiRequest>(stream));
    }

    [Fact]
    public async Task TruncatedBodyRequiresExactReads()
    {
        using var stream = new MemoryStream([4, 0, 0, 0, 1]);
        await Assert.ThrowsAsync<EndOfStreamException>(async () => await Frames.ReadAsync<UiRequest>(stream));
    }

    [Theory]
    [InlineData("""{"$type":"Unknown"}""")]
    [InlineData("""{"$type":"SetCompetitive","Enabled":true,"Enabled":false}""")]
    [InlineData("""{"$type":"Write","DeviceId":"x","Change":{"$type":"WakeTv","Id":1}}""")]
    [InlineData("""{"$type":"Write","DeviceId":"x","Change":{"$type":"SetLayout","Layout":{"Primary":"x","Screens":{"x":null}}}}""")]
    public async Task InvalidCommandCannotOverrideContract(string json)
    {
        using var stream = new MemoryStream();
        byte[] body = Encoding.UTF8.GetBytes(json);
        stream.Write(BitConverter.GetBytes(body.Length));
        stream.Write(body);
        stream.Position = 0;
        await Assert.ThrowsAsync<JsonException>(async () => await Frames.ReadAsync<HubCommand>(stream));
    }

    [Fact]
    public async Task LayerKeyAndNestedControlRoundTripAcrossConsecutiveFrames()
    {
        using var stream = new MemoryStream();
        LayerKey key = new(1, Key.Space);
        var map = ImmutableDictionary<LayerKey, Key>.Empty.Add(key, Key.Enter);
        await Frames.WriteAsync<HubCommand>(stream, new Write("k", new SetRemap(map, false)));
        await Frames.WriteAsync<HubCommand>(stream, new Write("k", new SetControl("light", new NumberValue(7))));
        stream.Position = 0;
        var write = Assert.IsType<Write>(await Frames.ReadAsync<HubCommand>(stream));
        Assert.Equal(Key.Enter, Assert.IsType<SetRemap>(write.Change).Bindings[key]);
        var control = Assert.IsType<Write>(await Frames.ReadAsync<HubCommand>(stream));
        Assert.Equal(new SetControl("light", new NumberValue(7)), control.Change);
    }
}
