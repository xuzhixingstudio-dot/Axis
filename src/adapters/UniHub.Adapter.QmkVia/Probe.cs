// WindowsHidMetadata.cs is compiled locally in metadata-only mode. No Host assembly reference.
using UniHub.Host.Inventory;

namespace UniHub.Adapter.QmkVia;

public static class Probe
{
    public static bool Matches(ushort vid, ushort pid, ushort page, ushort usage, int input, int output) =>
        vid != 0 && !WindowsHid.Blocked(vid, pid) &&
        (vid, pid) is not ((0x1377, 0x8048) or (0x0FD9, 0x009B) or (0x0DB0, 0xE5C3)) &&
        page == 0xFF60 && usage == 0x0061 && input == Codec.ReportSize && output == Codec.ReportSize;

    // Keep the path out of logs and snapshots. A repeat scan must find the same collection.
    public static IReadOnlyList<Device> Enumerate()
    {
        List<Device> devices = [];
        WindowsHid.Scan((path, e) =>
        {
            if (Matches(e.Vid, e.Pid, e.Page, e.Usage, e.InputBytes, e.OutputBytes))
                devices.Add(new Device(e.Vid, e.Pid, path));
        });
        return devices;
    }
}

public sealed class Device
{
    private readonly string path;
    public ushort Vid { get; }
    public ushort Pid { get; }

    internal Device(ushort vid, ushort pid, string path) => (Vid, Pid, this.path) = (vid, pid, path);

    internal Channel Open()
    {
        if (!Probe.Enumerate().Any(d => d.Vid == Vid && d.Pid == Pid &&
            string.Equals(path, d.path, StringComparison.OrdinalIgnoreCase)))
            throw new IOException("所选键盘已断开，请重新探测。");
        return new HidChannel(path);
    }
}

internal abstract class Channel : IDisposable
{
    internal byte[] Exchange(byte[] request, ushort version, LightingKind kind)
    {
        var report = Codec.Report(request, version, kind);
        var response = Transfer(report);
        return Codec.Decode(request, response, version, kind);
    }

    protected abstract byte[] Transfer(byte[] report);
    public abstract void Dispose();
}

internal sealed class HidChannel(string path) : Channel
{
    private readonly FileStream stream = new(path, FileMode.Open, FileAccess.ReadWrite,
        FileShare.ReadWrite, 1, FileOptions.Asynchronous);

    protected override byte[] Transfer(byte[] report)
    {
        using var timeout = new CancellationTokenSource(750);
        stream.WriteAsync(report, timeout.Token).AsTask().GetAwaiter().GetResult();
        var response = new byte[Codec.ReportSize];
        int count = stream.ReadAsync(response, timeout.Token).AsTask().GetAwaiter().GetResult();
        if (count != response.Length) throw new IOException("Windows HID 报告不足 33 字节。");
        return response;
    }

    public override void Dispose() => stream.Dispose();
}
