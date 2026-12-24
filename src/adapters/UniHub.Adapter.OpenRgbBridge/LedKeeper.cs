using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace UniHub.Adapter.OpenRgbBridge;

public static class LedKeeper
{
    internal static bool Present()
    {
        try { return WithTarget(stop: false); }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        { return false; }
    }

    public static bool StopConflict(int session, Func<bool> authorized)
    {
        try
        {
            if (!authorized()) return false;
            using var probe = new MsiMysticLight761Driver(() => new MsiFeature(), null,
                () => WithTarget(false, session));
            probe.Pull();
            return probe.CanTakeOver && WithTarget(true, session, authorized);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        { return false; }
    }

    [DllImport("kernel32.dll")]
    private static extern bool TerminateProcess(SafeProcessHandle handle, uint code);
    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(SafeProcessHandle handle, uint timeout);

    // Limit both detection and takeover to the installed, same-session MSI Center binary.
    // A limited query works even when MSI's scheduled task runs at high integrity.
    private static bool WithTarget(bool stop, int? console = null, Func<bool>? authorized = null)
    {
        if (!OperatingSystem.IsWindows()) return false;
        using var self = Process.GetCurrentProcess();
        int session = console ?? self.SessionId;
        if (session <= 0 || console != null && self.SessionId != 0) return false;
        var expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            "MSI", "MSI Center", "Mystic Light", "LEDKeeper2.exe");
        var candidates = Process.GetProcessesByName("LEDKeeper2");
        try
        {
            var matches = candidates.Where(p => p.SessionId == session).ToArray();
            if (matches.Length != 1) return false;
            var target = matches[0];
            using var handle = OpenProcess(stop ? 0x101001u : 0x1000u, false, target.Id); // PROCESS_QUERY_LIMITED_INFORMATION
            var path = new StringBuilder(512);
            int length = path.Capacity;
            if (handle.IsInvalid || !QueryFullProcessImageNameW(handle, 0, path, ref length) ||
                !string.Equals(path.ToString(), expected, StringComparison.OrdinalIgnoreCase))
                return false;
            if (!stop) return true;

            // Terminate only through the same handle used for image verification.
            return authorized?.Invoke() == true && TerminateProcess(handle, 0) && WaitForSingleObject(handle, 2000) == 0;
        }
        finally
        {
            foreach (var process in candidates) process.Dispose();
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, int flags,
        StringBuilder path, ref int size);
}
