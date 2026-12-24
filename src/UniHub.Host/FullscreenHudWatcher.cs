using System.Runtime.InteropServices;
using System.Text;
using Microsoft.UI.Dispatching;
using UniHub.Core;

namespace UniHub.Host;

// One watcher per HUD lifetime. Its owner hides/shows the existing AppWindow on the UI thread.
internal sealed class FullscreenHudWatcher : IDisposable
{
    private readonly DispatcherQueueTimer timer;
    private readonly Action<bool> onFullscreenChanged;
    public bool IsFullscreen { get; private set; }

    public FullscreenHudWatcher(Action<bool> onFullscreenChanged)
    {
        this.onFullscreenChanged = onFullscreenChanged;
        timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(250);
        timer.IsRepeating = true;
        timer.Tick += Check;
        timer.Start();
    }

    private void Check(DispatcherQueueTimer sender, object args)
    {
        var covered = ForegroundCoversMonitor();
        if (covered == IsFullscreen) return;
        IsFullscreen = covered;
        onFullscreenChanged(covered);
    }

    internal static bool ForegroundCoversMonitor()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == 0 || GetWindowThreadProcessId(hwnd, out var pid) == 0 || IsIconic(hwnd)) return false;
        var name = new StringBuilder(256);
        if (GetClassNameW(hwnd, name, name.Capacity) == 0 || !GetWindowRect(hwnd, out var bounds)) return false;
        var monitor = MonitorFromWindow(hwnd, 0); // MONITOR_DEFAULTTONULL
        var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        return monitor != 0 && GetMonitorInfoW(monitor, ref info) &&
            HudGeometry.IsFullscreenCoverage(bounds.Bounds, info.Monitor.Bounds, name.ToString(), pid == Environment.ProcessId);
    }

    public void Dispose()
    {
        timer.Stop();
        timer.Tick -= Check;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
        public readonly ScreenBounds Bounds => new(Left, Top, Right, Bottom);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public uint Size;
        public Rect Monitor, Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetClassNameW(nint hwnd, StringBuilder buffer, int length);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
}
