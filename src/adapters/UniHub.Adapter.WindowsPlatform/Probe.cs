using System.ComponentModel;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace UniHub.Adapter.WindowsPlatform;

[SupportedOSPlatform("windows")]
public sealed class Probe
{
    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(nint root, out nint scheme);

    [DllImport("powrprof.dll")]
    private static extern uint PowerReadFriendlyName(nint root, in Guid scheme, nint subgroup, nint setting,
        [Out] byte[]? buffer, ref uint size);

    [DllImport("kernel32.dll")]
    private static extern nint LocalFree(nint memory);

    [DllImport("powrprof.dll")]
    private static extern uint PowerReadACValueIndex(nint root, in Guid scheme, in Guid subgroup, in Guid setting, out uint value);

    public PowerScheme ReadPower()
    {
        uint error = PowerGetActiveScheme(0, out var pointer);
        if (error != 0) throw new Win32Exception((int)error);
        Guid id;
        try { id = Marshal.PtrToStructure<Guid>(pointer); }
        finally { LocalFree(pointer); }

        uint size = 0;
        error = PowerReadFriendlyName(0, id, 0, 0, null, ref size);
        if (error is not (0 or 234)) throw new Win32Exception((int)error);
        byte[] buffer = new byte[size];
        error = PowerReadFriendlyName(0, id, 0, 0, buffer, ref size);
        if (error != 0) throw new Win32Exception((int)error);
        Guid usb = new("2a737441-1930-4402-8d77-b2bebba308a3");
        Guid suspend = new("48e6b7a6-50f5-4782-a5d4-53bb8f07e226");
        bool? enabled = PowerReadACValueIndex(0, id, usb, suspend, out uint value) == 0 && value <= 1 ? value == 1 : null;
        return Codec.Scheme(id, Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0'),
            Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0",
                "ProcessorNameString", null) as string)
            with { UsbSelectiveSuspend = enabled };
    }

    public Link[] ReadLinks() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.OperationalStatus != OperationalStatus.Unknown)
        // Windows can expose WFP and QoS filters as separate "up" interfaces at the parent NIC's speed.
        .Where(n => n.Supports(NetworkInterfaceComponent.IPv4) || n.Supports(NetworkInterfaceComponent.IPv6))
        .Select(n => Codec.Describe(n.Name, n.Description, n.NetworkInterfaceType, n.OperationalStatus, n.Speed))
        .ToArray();

    public PlatformState Read() => new(ReadPower(), ReadLinks());
}
