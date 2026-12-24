using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;

namespace UniHub.Adapter.WebOsTv;

// Never log the pairing key. Only an explicit save may persist it.
public sealed class Settings(string address, int port, string? clientKey = null, string? certificateSha256 = null, string? mac = null)
{
    public bool Paired => Key != null;
    public string? Mac { get; } = ValidateMac(mac);
    public Settings WithMac(string? value) => new(Endpoint.Host, Endpoint.Port, Key, Pin == null ? null : Convert.ToHexString(Pin), value);

    private static string? ValidateMac(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (!System.Net.NetworkInformation.PhysicalAddress.TryParse(value, out var address) ||
            address.GetAddressBytes() is not { Length: 6 } bytes || (bytes[0] & 1) != 0 || bytes.All(b => b == 0))
            throw new ArgumentException("无效的单播 MAC 地址");
        return address.ToString();
    }
    public Settings(string address, string? clientKey = null, string? certificateSha256 = null)
        : this(address, 3001, clientKey, certificateSha256) { }

    public Uri Endpoint { get; } = Probe.Endpoint(address, port);
    internal string? Key { get; } = clientKey is null ? null : Codec.ValidateKey(clientKey);
    internal byte[]? Pin { get; } = certificateSha256 switch
    {
        null => null,
        { Length: 64 } => Convert.FromHexString(certificateSha256),
        _ => throw new ArgumentException("Expected the TV certificate SHA-256 fingerprint.")
    };
}

public static class Probe
{
    public static Uri Endpoint(string address) => Endpoint(address, 3001);

    public static Uri Endpoint(string address, int port)
    {
        if (port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(port));
        if (!IPAddress.TryParse(address, out var ip) || ip.ToString() != address ||
            ip.GetAddressBytes() is not ([10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _]) ||
            ip.GetAddressBytes()[3] is 0 or 255)
            throw new ArgumentException("请指定电视的私有局域网 IPv4 地址。", nameof(address));
        return new Uri($"wss://{ip}:{port}/");
    }

    internal static async Task<WebSocket> ConnectAsync(Settings settings, CancellationToken token)
    {
        using var handler = new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false };
        if (settings.Pin is { } pin)
            handler.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                certificate is not null && certificate.GetCertHash(HashAlgorithmName.SHA256).AsSpan().SequenceEqual(pin);
        using var invoker = new HttpMessageInvoker(handler, disposeHandler: false);
        var socket = new ClientWebSocket();
        try
        {
            await socket.ConnectAsync(settings.Endpoint, invoker, token).ConfigureAwait(false);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
