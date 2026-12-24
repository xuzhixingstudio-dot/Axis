using System.Net;
using System.Net.Sockets;

namespace UniHub.Adapter.OpenRgbBridge;

internal static class Probe
{
    public static async ValueTask<Stream> ConnectAsync(CancellationToken token)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await socket.ConnectAsync(IPAddress.Loopback, 6742, token);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
