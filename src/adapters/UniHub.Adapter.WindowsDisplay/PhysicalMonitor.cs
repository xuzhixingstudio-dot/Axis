using System.Runtime.InteropServices;

namespace UniHub.Adapter.WindowsDisplay;

internal static class PhysicalMonitor
{
    private static readonly DdcBus Bus = new(Thread.Sleep);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size;
        public int Left, Top, Right, Bottom, WorkLeft, WorkTop, WorkRight, WorkBottom;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
    private struct Physical
    {
        public nint Handle;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
    }

    private delegate bool Callback(nint monitor, nint dc, nint rect, nint data);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(nint dc, nint clip, Callback callback, nint data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [DllImport("dxva2.dll")]
    private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(nint monitor, out uint count);

    [DllImport("dxva2.dll")]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(nint monitor, uint count, [Out] Physical[] monitors);

    [DllImport("dxva2.dll")]
    private static extern bool DestroyPhysicalMonitor(nint monitor);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetVCPFeatureAndVCPFeatureReply(nint monitor, byte code, out uint type,
        out uint current, out uint maximum);

    [DllImport("dxva2.dll")]
    private static extern bool SetVCPFeature(nint monitor, byte code, uint value);

    private static bool WithHandle(string source, Action<nint> action)
    {
        nint found = 0;
        EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(monitor, ref info) && info.Device == source) found = monitor;
            return found == 0;
        }, 0);
        // Never guess the physical device in a clone group.
        if (found == 0 || !GetNumberOfPhysicalMonitorsFromHMONITOR(found, out uint count) || count != 1)
            return false;
        var monitors = new Physical[1];
        if (!GetPhysicalMonitorsFromHMONITOR(found, count, monitors)) return false;
        try { action(monitors[0].Handle); }
        finally { DestroyPhysicalMonitor(monitors[0].Handle); }
        return true;
    }

    private static Reading Read(nint monitor, byte code) =>
        GetVCPFeatureAndVCPFeatureReply(monitor, code, out var type, out var current, out var max)
            ? new(code, (int)current, (int)max) { Parameter = type == 1 } : new(code, null, null) { Error = Marshal.GetLastPInvokeError() };

    public static Reading[] ReadAll(string source, bool m10s) =>
        ReadSelected(source, m10s ? M10sMenu.Codes : [0x10, 0x12]);

    internal static Reading[] ReadSelected(string source, IEnumerable<byte> codes)
    {
        Reading[] values = [];
        WithHandle(source, handle =>
            values = Bus.ReadBatch(source, codes, code => Read(handle, code)));
        return values;
    }

    private static Output SizeTarget(string id)
    {
        var outputs = DisplayConfig.Read();
        var target = outputs.SingleOrDefault(o => o.Id == id);
        if (target == null || !Codec.IsM10s(target) || !Codec.CanProbe(target, outputs))
            throw new IOException("无法重新识别原 M10S 输出。");
        return target;
    }

    internal static int ReadSize(string id)
    {
        var target = SizeTarget(id);
        // Transactional reads and rollback must never be skipped by polling backoff.
        Reading[] values = [];
        WithHandle(target.Source, handle => values =
            [Bus.Read(() => Read(handle, 0x51)), Bus.Read(() => Read(handle, 0xFF))]);
        if (values is not [{ Parameter: true, Value: 16, Maximum: 2 },
            { Parameter: true, Value: 0 or 1, Maximum: 3 }])
            throw new IOException("24.5 英寸模式或分辨率未确认。");
        return values[1].Value!.Value;
    }

    internal static void VerifySize(string id, int mode)
    {
        var output = SizeTarget(id);
        if (!M10sMenu.SizeMatches(output, mode))
            throw new IOException("24.5 英寸模式与 Windows 分辨率不一致。");
    }

    internal static void ChangeSize(string id, int mode)
    {
        if (mode is not (0 or 1)) throw new ArgumentOutOfRangeException(nameof(mode));
        // A SET can take effect even when DXVA2 loses the original handle. Do not replay it.
        // Close the handle before waiting, then let M10sSizePreview verify on a new handle.
        bool sent = false;
        Bus.ChangeTopology(() =>
        {
            var target = SizeTarget(id);
            if (!WithHandle(target.Source, h => sent = SetVCPFeature(h, 0xFF, (uint)mode)))
                throw new IOException("无法获取唯一显示器句柄。");
        });
        if (!sent) throw new IOException("24.5 英寸模式写入未确认。");
    }

    public static Reading? WriteAndRead(string id, byte code, int value)
    {
        var outputs = DisplayConfig.Read();
        var output = outputs.FirstOrDefault(o => o.Id == id);
        if (output is null || !Codec.CanProbe(output, outputs)) return null;
        if (Codec.IsM10s(output))
        {
            if (!M10sMenu.CanSet(code, value) || code == 0xE0 && output.HdrEnabled != false) return null;
        }
        else if (code is not (0x10 or 0x12)) return null;
        Reading? reply = null;
        WithHandle(output.Source, handle =>
        {
            reply = Bus.WriteAndVerify(() => SetVCPFeature(handle, code, (uint)value), () => Read(handle, code),
                code == 0xE0 ? 1200 : 250);
        });
        return reply;
    }
}
