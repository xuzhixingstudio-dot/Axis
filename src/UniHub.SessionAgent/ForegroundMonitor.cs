using System.ComponentModel;
using System.Runtime.InteropServices;
using UniHub.Ipc;

namespace UniHub.SessionAgent;

public interface IForegroundMonitor : IDisposable
{
    event Action<SessionReport>? Changed;
    SessionReport Current();
}

public static class FullScreenDetector
{
    public static FullScreenKind Classify(Rectangle window, Rectangle monitor, bool visible, bool minimized,
        bool shell, bool decorated, bool direct3DFullScreen)
    {
        if (!visible || minimized || shell || monitor.Width <= 0 || monitor.Height <= 0 ||
            window != monitor) return FullScreenKind.None;
        if (direct3DFullScreen) return FullScreenKind.Exclusive;
        return decorated ? FullScreenKind.None : FullScreenKind.Borderless;
    }
}

// Must be created and released on the thread pumping desktop messages.
public sealed class ForegroundMonitor : IForegroundMonitor
{
    private const uint EventSystemForeground = 3;
    private readonly WinEventDelegate callback;
    private nint hook;
    public event Action<SessionReport>? Changed;

    public ForegroundMonitor()
    {
        callback = (_, _, _, _, _, _, _) => Changed?.Invoke(Current());
        hook = SetWinEventHook(EventSystemForeground, EventSystemForeground, 0, callback, 0, 0, 0); // OUTOFCONTEXT
        if (hook == 0) throw new Win32Exception();
    }

    public SessionReport Current()
    {
        var window = GetForegroundWindow();
        if (window == 0 || !GetWindowRect(window, out var bounds)) return new(SessionEventKind.Foreground);
        GetWindowThreadProcessId(window, out uint pid);
        var screen = Screen.FromHandle(window).Bounds;
        var style = GetWindowLongW(window, -16);
        const int captionOrFrame = 0x00C00000 | 0x00040000;
        bool d3d = SHQueryUserNotificationState(out int state) == 0 && state == 3;
        var mode = FullScreenDetector.Classify(Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom),
            screen, IsWindowVisible(window), IsIconic(window),
            window == GetShellWindow() || window == GetDesktopWindow(), (style & captionOrFrame) != 0, d3d);
        return new(SessionEventKind.Foreground, pid, mode);
    }

    public void Dispose()
    {
        if (hook != 0) UnhookWinEvent(hook);
        hook = 0;
        GC.KeepAlive(callback);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { internal int Left, Top, Right, Bottom; }

    private delegate void WinEventDelegate(nint hook, uint kind, nint window, int obj, int child, uint thread, uint time);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetWinEventHook(uint min, uint max, nint module, WinEventDelegate callback,
        uint processId, uint threadId, uint flags);
    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern nint GetShellWindow();
    [DllImport("user32.dll")]
    private static extern nint GetDesktopWindow();
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetWindowLongW(nint window, int index);
    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);
}
