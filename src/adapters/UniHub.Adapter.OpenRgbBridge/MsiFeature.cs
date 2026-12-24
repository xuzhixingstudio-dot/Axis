using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace UniHub.Adapter.OpenRgbBridge;

internal interface IMsiFeature : IDisposable
{
    bool SharingViolation => false;
    byte[] Read();
    bool AcquireWriter();
    void Send(byte[] snapshot);
}

internal sealed class MsiFeature : IMsiFeature
{
    private readonly string path;
    private readonly SafeFileHandle reader;
    private SafeFileHandle? writer;

    internal static bool SupportsNativeBoard() => OperatingSystem.IsWindows() &&
        Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS",
            "BaseBoardProduct", null) as string == "MEG X870E GODLIKE (MS-7E48)";

    internal MsiFeature()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        if (!SupportsNativeBoard())
            throw new IOException("Unverified motherboard.");

        HidD_GetHidGuid(out Guid guid);
        if (CM_Get_Device_Interface_List_SizeW(out int size, ref guid, null, 0) != 0)
            throw new IOException("Cannot size HID list.");
        char[] list = new char[size];
        if (CM_Get_Device_Interface_ListW(ref guid, null, list, size, 0) != 0)
            throw new IOException("Cannot enumerate HID interfaces.");
        var paths = new string(list).Split('\0').Where(p =>
            p.StartsWith(@"\\?\hid#vid_0db0&pid_0076#", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (paths.Length != 1) throw new IOException("Missing or ambiguous MSI 0076 controller.");
        path = paths[0];
        reader = Open(false);
    }

    private SafeFileHandle Open(bool write)
    {
        // A shared reader can observe MSI Center. Never compete with another writer.
        var handle = CreateFileW(path, write ? 0xc0000000 : 0x80000000, write ? 1 : 3, 0, 3, 0, 0);
        try
        {
            if (handle.IsInvalid) throw new Win32Exception();
            if (!HidD_GetPreparsedData(handle, out var data)) throw new IOException("Missing HID descriptor.");
            try
            {
                const int success = 0x110000;
                ushort[] caps = new ushort[32];
                if (HidP_GetCaps(data, caps) != success || caps is not [1, 0xff00, 64, 64, 761, ..] ||
                    caps[30] != 14) throw new InvalidDataException("Unexpected MSI collection.");
                // HIDP_VALUE_CAPS for HidP_Feature. FeatureReportByteLength is a
                // maximum, not the size of report 50. Check ReportID, BitSize, ReportCount.
                ushort count = caps[30];
                var values = new byte[72 * count];
                if (HidP_GetValueCaps(2, values, ref count, data) != success ||
                    Enumerable.Range(0, count).Count(i => values[72 * i + 2] == 0x50 &&
                        BitConverter.ToUInt16(values, 72 * i + 18) == 8 &&
                        BitConverter.ToUInt16(values, 72 * i + 20) == 289) != 1)
                    throw new InvalidDataException("Missing MSI 0x50 configuration report.");
            }
            finally { HidD_FreePreparsedData(data); }
            return handle;
        }
        catch { handle.Dispose(); throw; }
    }

    public bool SharingViolation { get; private set; }
    public bool AcquireWriter()
    {
        try { SharingViolation = false; writer ??= Open(true); return true; }
        catch (Win32Exception e) when (e.NativeErrorCode is 5 or 32) { SharingViolation = e.NativeErrorCode == 32; return false; }
    }

    public byte[] Read()
    {
        var data = new byte[761];
        data[0] = 0x50;
        if (!HidD_GetFeature(writer ?? reader, data, data.Length)) throw new Win32Exception();
        return data;
    }

    public void Send(byte[] snapshot)
    {
        MsiConfig.Validate(snapshot);
        if (writer == null) throw new IOException("No exclusive writer.");
        if (!HidD_SetFeature(writer, snapshot, snapshot.Length)) throw new Win32Exception();
        // Reference returns the previous mode immediately after SetFeature (static → breathing).
        // Allow the controller to apply once before the first independent GET. Never resend.
        Thread.Sleep(150);
    }

    public void Dispose()
    {
        writer?.Dispose();
        reader.Dispose();
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_Interface_List_SizeW(out int size, ref Guid guid, string? id, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_Interface_ListW(ref Guid guid, string? id, [Out] char[] list, int size, int flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, int share, nint security,
        int disposition, int flags, nint template);
    [DllImport("hid.dll")]
    private static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out nint data);
    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_FreePreparsedData(nint data);
    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(nint data, [Out] ushort[] caps);
    [DllImport("hid.dll")]
    private static extern int HidP_GetValueCaps(int type, [Out] byte[] caps, ref ushort count, nint data);
    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetFeature(SafeFileHandle handle, [In, Out] byte[] buffer, int length);
    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_SetFeature(SafeFileHandle handle, byte[] buffer, int length);
}
