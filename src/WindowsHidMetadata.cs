using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

#if INVENTORY_HID
namespace UniHub.Host.Inventory;
#elif KEYBOARD_HID
namespace UniHub.Adapter.MagneticKeyboard;
#else
namespace UniHub.Adapter.PointerHid;
#endif

// Kept local so each optional plugin can be removed without breaking another.
#if INVENTORY_HID
internal
#else
public
#endif
readonly record struct Endpoint(ushort Vid, ushort Pid, int Interface, ushort Page,
    ushort Usage, int InputBytes, int OutputBytes, int FeatureBytes);

internal static class WindowsHid
{
    internal static bool Blocked(ushort vid, ushort pid) => (vid, pid) is
        (0x0451, 0xACE1) or (0x3679, 0x0001) or (0x18D1, 0xD002) or
        (0x1781, 0x0E3A) or (0x5E2A, 0x71B4);

    // Check IDs before opening any handle, including ancestors of virtual HID children.
    private static readonly Regex Identity = new(
        @"(?:^|[\\#&_])VID(?:_|&[0-9A-F]{4})([0-9A-F]{4})[&_]+PID[_&]([0-9A-F]{4})(?=$|[&#\\_])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static bool Forbidden(string id) =>
        id.Contains("ViGEm", StringComparison.OrdinalIgnoreCase) ||
        id.Contains("UUYCInput", StringComparison.OrdinalIgnoreCase) ||
        Identity.Matches(id).Any(m => Blocked(Hex(m, 1), Hex(m, 2)));

    private static ushort Hex(System.Text.RegularExpressions.Match m, int i) => Convert.ToUInt16(m.Groups[i].Value, 16);

    private static readonly Regex UsbCollection = new(
#if INVENTORY_HID
        @"\AVID_([0-9A-F]{4})&PID_([0-9A-F]{4})(?:&MI_([0-9A-F]{2}))?(?:&COL[0-9A-F]{2})?\z",
#else
        @"\AVID_([0-9A-F]{4})&PID_([0-9A-F]{4})&MI_([0-9A-F]{2})(?:&COL[0-9A-F]{2})?\z",
#endif
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static bool Candidate(string id, out ushort vid, out ushort pid, out int mi)
    {
        vid = pid = 0;
        mi = -1;
        // Match the hardware component only, never an ID embedded in an instance suffix.
        const string prefix = @"\\?\";
        var path = id.StartsWith(prefix, StringComparison.Ordinal) ? id[prefix.Length..] : id;
        if (!path.StartsWith("HID#", StringComparison.OrdinalIgnoreCase)) return false;
        int suffix = path.IndexOf('#', 4);
        string hardware = suffix < 0 ? path[4..] : path[4..suffix];
        var match = UsbCollection.Match(hardware);
        if (!match.Success || Forbidden(id)) return false;
        vid = Hex(match, 1);
        pid = Hex(match, 2);
        if (match.Groups[3].Success) mi = Hex(match, 3);
#if INVENTORY_HID
        // Metadata only. SafeTree still checks every ancestor before the zero-access open.
        return true;
#else
        return Probe.Allowed(vid, pid, mi);
#endif
    }

    // An interface (MI_xx) is not the physical parent. Never group by a shared upstream hub.
    internal static bool PhysicalParent(string id, ushort vid, ushort pid) =>
        id.StartsWith($@"USB\VID_{vid:X4}&PID_{pid:X4}\", StringComparison.OrdinalIgnoreCase);

    private static bool SafeTree(uint node, ushort vid, ushort pid, out (uint Node, string Id)? usb)
    {
        usb = null;
        for (int depth = 0; depth < 64; depth++)
        {
            var id = new StringBuilder(256);
            if (CM_Get_Device_IDW(node, id, id.Capacity, 0) != 0) return false;
            var instance = id.ToString();
            if (Forbidden(instance)) return false;
            if (usb == null && PhysicalParent(instance, vid, pid)) usb = (node, instance);
            if (instance.Equals(@"HTREE\ROOT\0", StringComparison.OrdinalIgnoreCase)) return true;
            if (CM_Get_Parent(out var parent, node, 0) != 0) return false;
            node = parent;
        }
        return false;
    }

    // Read the PnP manager's cached bus description, never a user-assigned device name
    // or a HID string/feature request. Missing optional properties must not abort discovery.
    [StructLayout(LayoutKind.Sequential)]
    private readonly struct PropertyKey(Guid format, uint id)
    {
        public readonly Guid Format = format;
        public readonly uint Id = id;
    }

    private static string? Product(uint node)
    {
        PropertyKey key = new(new("540B947E-8B40-45BC-A8A2-6A0B894CBDA2"), 4); // BusReportedDeviceDesc
        byte[] value = new byte[512];
        int length = value.Length;
        if (CM_Get_DevNode_PropertyW(node, in key, out uint type, value, ref length, 0) != 0 ||
            type != 0x12 || length < 4 || length > value.Length || length % 2 != 0) return null;
        return Encoding.Unicode.GetString(value, 0, length).TrimEnd('\0');
    }

    private static string? Container(uint node)
    {
        PropertyKey key = new(new("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), 2); // ContainerId
        byte[] value = new byte[16];
        int length = value.Length;
        if (CM_Get_DevNode_PropertyW(node, in key, out uint type, value, ref length, 0) != 0 ||
            type != 0x0D || length != value.Length) return null;
        var id = new Guid(value);
        // The system container is shared by unrelated integrated devices.
        return id == Guid.Empty || id == new Guid("00000000-0000-0000-FFFF-FFFFFFFFFFFF") ? null : id.ToString("D");
    }

    public static IReadOnlyList<Endpoint> Scan() => Scan(null);
    internal static IReadOnlyList<Endpoint> Scan(Action<string, Endpoint>? inspect,
        Action<Endpoint, string?, string?>? inventory = null)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        HidD_GetHidGuid(out var hid);
        var set = SetupDiGetClassDevsW(ref hid, null, 0, 0x12); // PRESENT | DEVICEINTERFACE
        if (set == -1) throw new Win32Exception();
        List<Endpoint> results = [];
        try
        {
            for (uint i = 0; ; i++)
            {
                var iface = new Info { Size = Marshal.SizeOf<Info>() };
                if (!SetupDiEnumDeviceInterfaces(set, 0, ref hid, i, ref iface))
                {
                    if (Marshal.GetLastWin32Error() == 259) break;
                    throw new Win32Exception();
                }

                var device = new Info { Size = Marshal.SizeOf<Info>() };
                SetupDiGetDeviceInterfaceDetailW(set, ref iface, 0, 0, out int size, ref device);
                if (size < 8) throw new Win32Exception();
                var detail = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetailW(set, ref iface, detail, size, out _, ref device))
                        throw new Win32Exception();
                    var path = Marshal.PtrToStringUni(detail + 4)!;
                    if (!Candidate(path, out var vid, out var pid, out int mi) || !SafeTree(device.Value, vid, pid, out var usb))
                        continue;

                    // Zero desired access. No input, output or feature report functions imported.
                    using var handle = CreateFileW(path, 0, 3, 0, 3, 0, 0);
                    if (handle.IsInvalid) continue;
                    var endpoint = ReadCaps(handle, vid, pid, mi);
                    results.Add(endpoint);
                    inspect?.Invoke(path, endpoint);
                    if (inventory != null)
                    {
                        uint node = usb?.Node ?? device.Value;
                        inventory(endpoint, usb?.Id ?? Container(node), Product(node));
                    }
                }
                finally { Marshal.FreeHGlobal(detail); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return results;
    }

    private static Endpoint ReadCaps(SafeFileHandle handle, ushort vid, ushort pid, int mi)
    {
        const int HidpStatusSuccess = 0x00110000;
        if (handle.IsInvalid || !HidD_GetPreparsedData(handle, out var data) || data == 0)
            throw new IOException("Cannot obtain HID metadata for an allowed interface.");
        try
        {
            if (HidP_GetCaps(data, out var caps) != HidpStatusSuccess)
                throw new IOException("Invalid HID capabilities.");
            // HIDP_CAPS byte lengths already include the report ID. Preserve absent reports as zero.
            return new(vid, pid, mi, caps.UsagePage, caps.Usage, caps.InputReportByteLength,
                caps.OutputReportByteLength, caps.FeatureReportByteLength);
        }
        finally { HidD_FreePreparsedData(data); }
    }

    // SP_DEVICE_INTERFACE_DATA and SP_DEVINFO_DATA share layout (Flags vs DevInst).
    [StructLayout(LayoutKind.Sequential)]
    private struct Info { public int Size; public Guid Kind; public uint Value; public nint Reserved; }

    [StructLayout(LayoutKind.Sequential, Size = 64)]
    private struct Caps
    {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
    }

    [DllImport("setupapi.dll", SetLastError = true, ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern nint SetupDiGetClassDevsW(ref Guid guid, string? enumerator, nint hwnd, uint flags);
    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(nint set, nint dev, ref Guid guid, uint i, ref Info iface);
    [DllImport("setupapi.dll", SetLastError = true, ExactSpelling = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(nint set, ref Info iface, nint detail,
        int size, out int required, ref Info dev);
    [DllImport("setupapi.dll")]
    private static extern bool SetupDiDestroyDeviceInfoList(nint set);
    [DllImport("cfgmgr32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_IDW(uint node, StringBuilder id, int length, int flags);
    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_Parent(out uint parent, uint child, int flags);
    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern int CM_Get_DevNode_PropertyW(uint node, in PropertyKey key, out uint type,
        [Out] byte[] value, ref int length, uint flags);
    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(string name, int access, int share, nint security,
        int disposition, int flags, nint template);
    [DllImport("hid.dll")]
    private static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out nint data);
    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(nint data, out Caps caps);
    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_FreePreparsedData(nint data);
}
