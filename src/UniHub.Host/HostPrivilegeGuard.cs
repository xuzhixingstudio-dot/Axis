using System.Runtime.InteropServices;
using System.Security.Principal;
using UniHub.UI;

namespace UniHub.Host;

internal static class HostPrivilegeGuard
{
    public static bool CanStart()
    {
        bool verified = false;
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            const int tokenElevation = 20;
            verified = GetTokenInformation(identity.Token, tokenElevation, out int elevated, sizeof(int), out var size)
                && size == sizeof(int);
            if (verified && elevated == 0 && !new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
                return true;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            verified = false;
        }
        var message = StartupLabels.PrivilegeWarning(!verified);
        MessageBoxW(0, message, TrayLabels.Tip, 0x30);
        return false;
    }

    [DllImport("advapi32.dll")]
    static extern bool GetTokenInformation(nint token, int infoClass, out int value, int length, out int returned);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    static extern int MessageBoxW(nint owner, string message, string title, uint flags);
}
