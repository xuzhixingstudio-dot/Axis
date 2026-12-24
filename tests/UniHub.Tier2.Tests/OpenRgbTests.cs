using System.Net.Sockets;
using System.Text.Json;
using UniHub.Adapter.OpenRgbBridge;
using UniHub.Shared;

namespace UniHub.Tier2.Tests;

public sealed class OpenRgbTests
{
    private sealed class FragmentedStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, 2)], token);
    }

    [Fact]
    public void HeaderRoundTripsWithLittleEndianFields()
    {
        Header header = new(0x11223344, 1, 1024);
        var bytes = Codec.Encode(header);
        Assert.Equal("4F524742443322110100000000040000", Convert.ToHexString(bytes));
        Assert.Equal(header, Codec.Decode(bytes));
        Assert.Throws<InvalidDataException>(() => Codec.Decode(bytes[..15]));
        bytes[0] = 0;
        Assert.Throws<InvalidDataException>(() => Codec.Decode(bytes));
    }

    [Fact]
    public async Task OnlyCountQueryIsSentAndFragmentedReplyIsRead()
    {
        using var sample = JsonDocument.Parse(Samples.Load("OpenRgbBridge", "openrgb-sample.json"));
        var root = sample.RootElement;
        byte[] bytes = [.. new byte[16], .. Convert.FromHexString(root.GetProperty("responseHex").GetString()!)];
        var stream = new FragmentedStream(bytes);
        var observation = await Driver.ObserveAsync(_ => new(stream));
        Assert.True(observation.Online);
        Assert.Equal(root.GetProperty("controllerCount").GetUInt32(), observation.ControllerCount);
        Assert.Equal(root.GetProperty("requestHex").GetString(), Convert.ToHexString(bytes[..16]));
        Assert.False(stream.CanRead);
        Assert.Equal(Access.Read, observation.Access);
        Assert.Contains("断开 TCP 不会释放 OpenRGB 自身句柄", observation.Notice);
    }

    [Theory]
    [InlineData("4F5247420000000000000000FFFFFFFF")]
    [InlineData("4F524742000000000100000004000000")]
    [InlineData("4F52474200000000000000000400000001")]
    [InlineData("00000000000000000000000000000000")]
    public async Task MalformedOrTruncatedResponseIsOffline(string response)
    {
        var stream = new FragmentedStream([.. new byte[16], .. Convert.FromHexString(response)]);
        var observation = await Driver.ObserveAsync(_ => new(stream));
        Assert.False(observation.Online);
        Assert.NotNull(observation.Error);
    }

    [Fact]
    public async Task ConnectionFailureDegradesAndCallerCancellationPropagates()
    {
        var offline = await Driver.ObserveAsync(_ => throw new SocketException());
        Assert.False(offline.Online);
        Assert.NotNull(offline.Error);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Driver.ObserveAsync(token => ValueTask.FromCanceled<Stream>(token), new(true)));
    }
}
