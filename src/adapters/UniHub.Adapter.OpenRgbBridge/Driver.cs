using System.Buffers.Binary;
using System.Net.Sockets;
using UniHub.Shared;

namespace UniHub.Adapter.OpenRgbBridge;

public sealed record Observation(uint? ControllerCount, string? Error)
{
    public bool Online => ControllerCount.HasValue;
    public string Notice => "断开 TCP 不会释放 OpenRGB 自身句柄";
    public Access Access => Access.Read;
}

public sealed class Driver
{
    public Task<Observation> ObserveAsync(CancellationToken cancellationToken = default) =>
        ObserveAsync(Probe.ConnectAsync, cancellationToken);

    internal static async Task<Observation> ObserveAsync(Func<CancellationToken, ValueTask<Stream>> connect,
        CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        var token = timeout.Token;
        try
        {
            await using var stream = await connect(token);
            await stream.WriteAsync(Codec.Encode(new(0, Codec.ControllerCount, 0)), token);
            var buffer = new byte[Codec.HeaderSize];
            await stream.ReadExactlyAsync(buffer, token);
            if (Codec.Decode(buffer) != new Header(0, Codec.ControllerCount, sizeof(uint)))
                return new(null, "OpenRGB 控制器计数响应不匹配");
            // Never allocate from a peer-supplied length.
            await stream.ReadExactlyAsync(buffer.AsMemory(0, sizeof(uint)), token);
            return new(BinaryPrimitives.ReadUInt32LittleEndian(buffer), null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(null, "OpenRGB SDK 超时");
        }
        catch (Exception e) when (e is SocketException or IOException or InvalidDataException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new(null, "OpenRGB SDK 离线或响应无效");
        }
    }
}
