using System.Diagnostics;
using System.Runtime.InteropServices;

namespace UniHub.SessionAgent;

internal static class LocalSession
{
    internal static bool Unlocked()
    {
        using var process = Process.GetCurrentProcess();
        int id = process.SessionId;
        const int clientProtocolType = 16, sessionInfoEx = 25;
        if (WTSGetActiveConsoleSessionId() != id ||
            !WTSQuerySessionInformationW(0, id, clientProtocolType, out var protocol, out int size)) return false;
        try
        {
            if (size < sizeof(short) || Marshal.ReadInt16(protocol) != 0) return false;
        }
        finally { WTSFreeMemory(protocol); }
        if (!WTSQuerySessionInformationW(0, id, sessionInfoEx, out var data, out size)) return false;
        try
        {
            // WTSINFOEXW level 1, local session, WTSActive and unlocked.
            return size >= 20 && Marshal.ReadInt32(data) == 1 && Marshal.ReadInt32(data, 8) == id &&
                Marshal.ReadInt32(data, 12) == 0 && Marshal.ReadInt32(data, 16) == 1;
        }
        finally { WTSFreeMemory(data); }
    }

    [DllImport("kernel32.dll")]
    private static extern int WTSGetActiveConsoleSessionId();

    [DllImport("wtsapi32.dll", ExactSpelling = true)]
    private static extern bool WTSQuerySessionInformationW(nint server, int id, int infoClass, out nint data, out int size);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(nint data);
}
