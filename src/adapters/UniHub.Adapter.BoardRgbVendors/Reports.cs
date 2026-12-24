using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

namespace UniHub.Adapter.BoardRgbVendors;

internal abstract class Reports : IDisposable
{
    internal abstract byte[] Query(byte[] request);
    internal abstract void Send(byte[] report);
    public abstract void Dispose();
}

internal sealed class WindowsReports(string path, BoardFamily family) : Reports
{
    private readonly FileStream stream = new(path, FileMode.Open, FileAccess.ReadWrite,
        FileShare.ReadWrite, 1, FileOptions.Asynchronous);

    internal override byte[] Query(byte[] request)
    {
        var reply = new byte[request.Length];
        if (family == BoardFamily.Gigabyte)
        {
            if (!request.AsSpan().SequenceEqual(GigabyteRgbFusion2Codec.Query()))
                throw new InvalidDataException("未登记的 Feature 查询。");
            reply[0] = 0xCC;
            if (!HidD_SetFeature(stream.SafeFileHandle, request, request.Length) ||
                !HidD_GetFeature(stream.SafeFileHandle, reply, reply.Length))
                throw new IOException("读取 RGB Fusion 信息失败。");
        }
        else
        {
            if (!request.AsSpan().SequenceEqual(AsusAuraUsbCodec.FirmwareQuery()) &&
                !request.AsSpan().SequenceEqual(AsusAuraUsbCodec.ConfigQuery()))
                throw new InvalidDataException("未登记的 Aura 查询。");
            if (!HidD_FlushQueue(stream.SafeFileHandle)) throw new IOException("清空 Aura 旧应答失败。");
            using var timeout = new CancellationTokenSource(750);
            stream.WriteAsync(request, timeout.Token).AsTask().GetAwaiter().GetResult();
            if (stream.ReadAsync(reply, timeout.Token).AsTask().GetAwaiter().GetResult() != reply.Length)
                throw new IOException("Aura 应答长度不足。");
        }
        return reply;
    }

    internal static bool Allowed(BoardFamily family, ReadOnlySpan<byte> report) => family switch
    {
        BoardFamily.Gigabyte => report.Length == GigabyteRgbFusion2Codec.Size && report[0] == 0xCC &&
            report[1] is >= 0x20 and <= 0x28,
        BoardFamily.Asus => report.Length == AsusAuraUsbCodec.Size && report[0] == 0xEC &&
            report[1] is 0x35 or 0x36 or 0x40 && (report[1] == 0x40 || report[4] == 0),
        _ => false
    };

    internal override void Send(byte[] report)
    {
        if (!Allowed(family, report)) throw new InvalidDataException("未登记的灯效命令。");
        if (family == BoardFamily.Gigabyte)
        {
            if (!HidD_SetFeature(stream.SafeFileHandle, report, report.Length))
                throw new IOException("发送 RGB Fusion 灯效失败。");
            return;
        }
        using var timeout = new CancellationTokenSource(750);
        stream.WriteAsync(report, timeout.Token).AsTask().GetAwaiter().GetResult();
    }

    public override void Dispose() => stream.Dispose();

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_SetFeature(SafeFileHandle handle, byte[] report, int size);

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetFeature(SafeFileHandle handle, [Out] byte[] report, int size);

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_FlushQueue(SafeFileHandle handle);
}
