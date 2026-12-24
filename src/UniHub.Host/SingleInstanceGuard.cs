using System.Diagnostics;
using System.Runtime.InteropServices;
using UniHub.Shared;

namespace UniHub.Host;

// The event carries no payload or command, only a request to show our own window.
// Create it before election so a second click during startup cannot be lost.
internal sealed class SingleInstanceGuard : IDisposable
{
    private static readonly NamedWaitHandleOptions Scope = new() { CurrentSessionOnly = true, CurrentUserOnly = true };
    private readonly EventWaitHandle wake = new(false, EventResetMode.AutoReset, @"Local\UniHub.Show.v1", Scope);
    private readonly Mutex instance;
    private readonly RegisteredWaitHandle? listener;

    public bool Primary { get; }

    public SingleInstanceGuard(Action restore)
    {
        instance = new(false, @"Local\UniHub.Window.v1", Scope, out bool created);
        Primary = created;
        if (created)
            listener = ThreadPool.RegisterWaitForSingleObject(wake, (_, _) => restore(), null, Timeout.Infinite, false);
        else
        {
            GrantForeground();
            wake.Set();
        }
    }

    // The new process launched by Explorer can pass its foreground permission
    // to the existing copy. Never grant it to an arbitrary event sender.
    private static void GrantForeground()
    {
        using var current = Process.GetCurrentProcess();
        if (Environment.ProcessPath is not { } path) return;
        foreach (var peer in Process.GetProcessesByName(current.ProcessName))
        {
            using (peer)
            {
                try
                {
                    if (peer.Id != current.Id && peer.SessionId == current.SessionId &&
                        string.Equals(peer.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase))
                        AllowSetForegroundWindow(peer.Id);
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
                { /* The window may be closing. Always signal the event. */ }
            }
        }
    }

    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int processId);

    public void Dispose()
    {
        listener?.Unregister(null);
        wake.Dispose();
        instance.Dispose();
    }
}

// Keep the creating handle alive instead of owning a thread-affine mutex across awaits.
// A losing process (including a different user denied access) must never construct adapters.
internal sealed class HardwareLease : IDisposable
{
    private Mutex? machine;
    private nint window;
    private readonly SessionProc callback;
    private readonly Action<bool> changed;
    private readonly int session;

    public HardwareLease(Action<bool> changed)
    {
        this.changed = changed;
        callback = OnMessage;
        using var process = Process.GetCurrentProcess();
        session = process.SessionId;
    }

    public HardwareOwnershipState Acquire(nint hwnd)
    {
        if (!SetWindowSubclass(hwnd, callback, 2, 0)) return new(false, false, true, false);
        window = hwnd;
        if (!WTSRegisterSessionNotification(hwnd, 0)) return new(false, false, true, false);
        if (!Active()) return new(false, false, true, false, "inactive");
        try
        {
            var handle = new Mutex(false, @"Global\UniHub.Hardware.v1", out bool created);
            if (created)
            {
                machine = handle;
                return new(true, false, false, false);
            }
            handle.Dispose();
        }
        catch (UnauthorizedAccessException) { /* Another user's default DACL. */ }
        catch (Exception e) when (e is IOException or WaitHandleCannotBeOpenedException)
        {
            return new(false, false, true, false);
        }
        return new(false, true, false, false);
    }

    // WTSINFOEXW level 1. Require our session to be active and unlocked even when
    // the process started after the disconnect notification.
    private bool Active()
    {
        if (!WTSQuerySessionInformationW(0, session, 25, out var data, out var size)) return false;
        try
        {
            return size >= 20 && Marshal.ReadInt32(data) == 1 && Marshal.ReadInt32(data, 8) == session &&
                Marshal.ReadInt32(data, 12) == 0 && Marshal.ReadInt32(data, 16) == 1;
        }
        finally { WTSFreeMemory(data); }
    }

    private nint OnMessage(nint hwnd, uint msg, nuint reason, nint id, nuint subclass, nint context)
    {
        const uint sessionChange = 0x02B1;
        if (msg == sessionChange && id == session)
        {
            try
            {
                // Console/remote disconnect, logoff, lock. Recheck WTS on connect or unlock.
                if (reason is 2 or 4 or 6 or 7) changed(false);
                else if (reason is 1 or 3 or 5 or 8 && Active()) changed(true);
            }
            catch (Exception e) { System.Diagnostics.Trace.TraceError("Session change: {0}", e.Message); }
        }
        return DefSubclassProc(hwnd, msg, reason, id);
    }

    public void Release()
    {
        machine?.Dispose();
        machine = null;
    }

    public void Dispose()
    {
        if (window != 0)
        {
            WTSUnRegisterSessionNotification(window);
            RemoveWindowSubclass(window, callback, 2);
            window = 0;
        }
        Release();
    }

    private delegate nint SessionProc(nint window, uint msg, nuint reason, nint id, nuint subclass, nint context);
    [DllImport("comctl32.dll")] static extern bool SetWindowSubclass(nint hwnd, SessionProc proc, nuint id, nint data);
    [DllImport("comctl32.dll")] static extern bool RemoveWindowSubclass(nint hwnd, SessionProc proc, nuint id);
    [DllImport("comctl32.dll")] static extern nint DefSubclassProc(nint hwnd, uint msg, nuint w, nint l);
    [DllImport("wtsapi32.dll")] static extern bool WTSRegisterSessionNotification(nint window, int flags);
    [DllImport("wtsapi32.dll")] static extern bool WTSUnRegisterSessionNotification(nint window);
    [DllImport("wtsapi32.dll", ExactSpelling = true)]
    static extern bool WTSQuerySessionInformationW(nint server, int session, int kind, out nint data, out int size);
    [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(nint data);
}
