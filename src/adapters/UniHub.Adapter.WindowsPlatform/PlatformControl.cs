using System.ComponentModel;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using UniHub.Shared;

namespace UniHub.Adapter.WindowsPlatform;

public sealed class PlatformControl
{
    private readonly Func<PowerScheme> read;
    private readonly Action<Guid> set;
    private readonly Func<Link[]> links;
    private readonly Action<byte[]> send;
    private readonly byte[]? packet;
    private readonly string target = "";

    [SupportedOSPlatform("windows")]
    public PlatformControl(string? mac) : this(mac, new Probe().ReadPower, Activate, new Probe().ReadLinks, Broadcast) { }

    public PlatformControl(string? mac, Func<PowerScheme> read, Action<Guid> set, Func<Link[]> links, Action<byte[]> send)
    {
        this.read = read;
        this.set = set;
        this.links = links;
        this.send = send;
        if (string.IsNullOrWhiteSpace(mac) || !PhysicalAddress.TryParse(mac, out var address)) return;
        try { packet = Codec.MagicPacket(address.GetAddressBytes()); }
        catch (ArgumentException) { return; }
        target = address.ToString();
    }

    public (string Name, PowerPlan? Plan) ReadPower()
    {
        var scheme = read();
        return (scheme.Name, scheme.Mode is Plan mode ? new(mode, scheme.UsbSelectiveSuspend == true, scheme.Guidance)
            { UsbStatusKnown = scheme.UsbSelectiveSuspend.HasValue } : null);
    }

    public void SetPower(Plan mode) => set(mode switch
    {
        Plan.Balanced => new("381b4222-f694-41f0-9685-ff5bb260df2e"),
        Plan.Performance => new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"),
        Plan.Saver => new("a1841308-3541-4fab-bc81-f71556f20b4a"),
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    });

    public PlatformNetwork ReadNetwork() => Codec.Network(links()) with { WakeTarget = target };
    public void Wake() => send(packet ?? throw new InvalidOperationException("未配置有效的单播 MAC 地址。"));

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveScheme(nint root, in Guid scheme);

    private static void Activate(Guid scheme)
    {
        uint error = PowerSetActiveScheme(0, scheme);
        if (error != 0) throw new Win32Exception((int)error);
    }

    private static void Broadcast(byte[] bytes)
    {
        using var udp = new UdpClient { EnableBroadcast = true };
        if (udp.Send(bytes, bytes.Length, new IPEndPoint(IPAddress.Broadcast, 9)) != bytes.Length)
            throw new IOException("WoL 数据包未完整发送。");
    }
}
