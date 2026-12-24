using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace UniHub.Adapter.PointerHid;

public static class FeatureProbe
{
    public static (Presence Presence, Reading[] Readings) Read()
    {
        using var driver = new Driver();
        driver.Pull();
        return (driver.Presence, [.. driver.Readings]);
    }

    internal static (Endpoint[] Endpoints, ViperSession? Session) Open()
    {
        List<string> paths = [];
        var endpoints = WindowsHid.Scan((path, endpoint) =>
        {
            if (endpoint.Interface == 3 && Probe.Matches(endpoint)) paths.Add(path);
        }).Where(Probe.Matches).ToArray();
        // Never choose between multiple physical devices or talk to MI_04.
        if (paths.Count != 1) return (endpoints, null);
        var file = CreateFileW(paths[0], 0xC0000000, 3, 0, 3, 0, 0);
        if (file.IsInvalid)
        {
            file.Dispose();
            return (endpoints, null);
        }

        return (endpoints, new ViperSession(
            request => HidD_SetFeature(file, request, request.Length),
            reply => HidD_GetFeature(file, reply, reply.Length), Thread.Sleep, file.Dispose, useV4Reports: true)
            { ReceiverPath = paths[0] });
    }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, int share, nint security,
        int disposition, int flags, nint template);
    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_SetFeature(SafeFileHandle handle, byte[] report, int size);
    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetFeature(SafeFileHandle handle, [Out] byte[] report, int size);
}
