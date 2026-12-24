using UniHub.Host.Inventory;

namespace UniHub.Adapter.BoardRgbVendors;

public enum BoardFamily { Unknown, Unverified, Gigabyte, Asus }

public static class Probe
{
    public static BoardFamily Identify(ushort vid, ushort pid) => (vid, pid) switch
    {
        (0x048D, 0x5702 or 0x8297) => BoardFamily.Gigabyte,
        (0x0B05, 0x18F3 or 0x1939 or 0x19AF or 0x1AA6 or 0x1BED) => BoardFamily.Asus,
        (0x048D, 0x5701) or (0x0B05, 0x1A52 or 0x1B11 or 0x1B8C) => BoardFamily.Unverified,
        _ => BoardFamily.Unknown
    };

    public static bool Matches(ushort vid, ushort pid, ushort page, ushort usage,
        int inputBytes, int outputBytes, int featureBytes) => Identify(vid, pid) switch
    {
        BoardFamily.Gigabyte => page == 0xFF89 && usage == 0xCC && featureBytes == GigabyteRgbFusion2Codec.Size,
        BoardFamily.Asus => page >= 0xFF00 && inputBytes == AsusAuraUsbCodec.Size &&
            outputBytes == AsusAuraUsbCodec.Size && (pid != 0x19AF || (page == 0xFF72 && usage == 0xA1)),
        _ => false
    };

    public static IReadOnlyList<BoardDevice> Enumerate()
    {
        List<BoardDevice> devices = [];
        WindowsHid.Scan((path, e) =>
        {
            if (Matches(e.Vid, e.Pid, e.Page, e.Usage, e.InputBytes, e.OutputBytes, e.FeatureBytes))
                devices.Add(new BoardDevice(path, e));
        });
        return devices;
    }
}

public sealed class BoardDevice
{
    private readonly string path;
    private readonly Endpoint endpoint;

    internal BoardDevice(string path, Endpoint endpoint) => (this.path, this.endpoint) = (path, endpoint);
    public ushort Vid => endpoint.Vid;
    public ushort Pid => endpoint.Pid;
    public ushort Page => endpoint.Page;
    public ushort Usage => endpoint.Usage;
    public int Interface => endpoint.Interface;
    public BoardFamily Family => Probe.Identify(Vid, Pid);

    public GigabyteRgbFusion2Driver OpenFusion(WritePolicy<FusionInfo>? policy = null) =>
        new(Open(BoardFamily.Gigabyte), policy);

    public AsusAuraUsbDriver OpenAura(WritePolicy<AuraInfo>? policy = null) =>
        new(Open(BoardFamily.Asus), policy);

    private Reports Open(BoardFamily family)
    {
        if (Family != family) throw new InvalidOperationException("设备与协议不符。");
        if (!Probe.Enumerate().Any(d => d.endpoint == endpoint &&
                string.Equals(d.path, path, StringComparison.OrdinalIgnoreCase)))
            throw new IOException("设备已断开或集合已改变，请重新探测。");
        return new WindowsReports(path, family);
    }
}
