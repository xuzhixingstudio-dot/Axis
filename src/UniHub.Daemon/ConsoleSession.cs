using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace UniHub.Daemon;

internal static class ConsoleSession
{
    [DllImport("kernel32.dll", EntryPoint = "WTSGetActiveConsoleSessionId")]
    internal static extern int ActiveId();

    internal static WindowsIdentity? OpenUnlocked(int id)
    {
        if (id <= 0 || !IsUnlocked(id) || !WTSQueryUserToken(id, out var token)) return null;
        using (token) return new WindowsIdentity(token.DangerousGetHandle());
    }

    internal static WindowsIdentity LinkedUser(WindowsIdentity admin)
    {
        // UAC split tokens can have different logon SIDs. Use the interactive half for the ACL.
        const int tokenLinkedToken = 19;
        if (!GetTokenInformation(admin.AccessToken, tokenLinkedToken, out var handle, IntPtr.Size, out _))
            throw new System.ComponentModel.Win32Exception();
        using var token = new SafeAccessTokenHandle(handle);
        return new WindowsIdentity(handle);
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int kind,
        out nint handle, int size, out int length);

    internal static bool IsUnlocked(int id)
    {
        const int sessionInfoEx = 25;
        if (!WTSQuerySessionInformationW(0, id, sessionInfoEx, out var data, out int size)) return false;
        try
        {
            // WTSINFOEXW has a DWORD level and an 8-byte aligned WTSINFOEX_LEVEL1_W union.
            return size >= 20 && Marshal.ReadInt32(data) == 1 && Marshal.ReadInt32(data, 8) == id &&
                Marshal.ReadInt32(data, 12) == 0 && Marshal.ReadInt32(data, 16) == 1;
        }
        finally { WTSFreeMemory(data); }
    }

    [DllImport("wtsapi32.dll")]
    private static extern bool WTSQueryUserToken(int id, out SafeAccessTokenHandle token);

    [DllImport("wtsapi32.dll", ExactSpelling = true)]
    private static extern bool WTSQuerySessionInformationW(nint server, int id, int infoClass, out nint data, out int size);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(nint data);
}
