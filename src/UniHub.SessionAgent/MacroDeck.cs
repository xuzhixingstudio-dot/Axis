using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace UniHub.SessionAgent;

public enum ActionOrigin { ManualButton, Scene }

public sealed class MacroDeck
{
    private readonly Func<bool> allowed;
    private readonly Action<ProcessStartInfo> start;

    public MacroDeck() : this(IsInteractiveStandardUser, info => Process.Start(info)?.Dispose()) { }

    internal MacroDeck(Func<bool> allowed, Action<ProcessStartInfo> start)
    {
        this.allowed = allowed;
        this.start = start;
    }

    public bool Execute(string actionId, ActionOrigin origin)
    {
        if (origin != ActionOrigin.ManualButton || !allowed()) return false;
        var executable = actionId switch
        {
            "macroDeck.calculator" => "calc.exe",
            "macroDeck.notepad" => "notepad.exe",
            _ => null
        };
        if (executable == null) return false;
        start(new(Path.Combine(Environment.SystemDirectory, executable))
        {
            WorkingDirectory = Environment.SystemDirectory,
            UseShellExecute = false
        });
        return true;
    }

    internal static bool IsInteractiveStandardUser()
    {
        using var process = Process.GetCurrentProcess();
        using var identity = WindowsIdentity.GetCurrent();
        const int tokenElevation = 20;
        return Environment.UserInteractive && process.SessionId > 0 && !identity.IsSystem &&
            GetTokenInformation(identity.AccessToken, tokenElevation, out int elevated, sizeof(int), out _) &&
            elevated == 0;
    }

    [DllImport("advapi32.dll")]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int kind, out int elevation,
        int length, out int required);
}
