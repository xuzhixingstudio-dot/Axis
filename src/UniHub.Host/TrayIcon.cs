using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using UniHub.Core;
using UniHub.UI;

namespace UniHub.Host;

// Create and dispose on the thread owning the WinUI main window.
internal sealed class TrayIcon : IDisposable
{
    private const uint Callback = 0x8000 + 0x315, IconId = 1;
    private enum ShellOperation : uint { NIM_ADD, NIM_MODIFY, NIM_DELETE }
    private const uint NcDestroy = 0x82;
    private const uint SettingChange = 0x001A, DpiChanged = 0x02E0;
    private const uint LeftUp = 0x202, LeftDoubleClick = 0x203, RightUp = 0x205;
    private static readonly SubclassProc Procedure = WindowProc;
    private readonly uint taskbarCreated;
    private readonly TrayRegistrationState registration;
    private readonly DispatcherQueue dispatcher;
    private bool sharedIcon;
    private readonly Action open, toggleHud, exit;
    private readonly int ownerThread = Environment.CurrentManagedThreadId;
    private IconData data;
    private GCHandle root;
    private bool disposed;

    public bool IsRegistered => registration.IsRegistered;
    public TrayRegistrationDiagnostics Diagnostics => registration.Diagnostics;
    public void OnWake() => registration.OnWake();

    public TrayIcon(nint hwnd, Action open, Action toggleHud, Action exit)
    {
        Trace.TraceInformation($"Tray stage=init hwnd=0x{hwnd:X} id={IconId}");
        if (hwnd == 0) throw new InvalidOperationException("Tray window unavailable.");
        this.open = open;
        this.toggleHud = toggleHud;
        this.exit = exit;
        dispatcher = DispatcherQueue.GetForCurrentThread();
        registration = new(TryAdd, ScheduleRetry);
        taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
        if (taskbarCreated == 0)
            Trace.TraceWarning($"Tray stage=TaskbarCreated error={Marshal.GetLastPInvokeError()}");
        data = new()
        {
            Size = (uint)Marshal.SizeOf<IconData>(),
            Window = hwnd,
            Id = IconId,
            Flags = 1 | 2 | 4, // NIF_MESSAGE | NIF_ICON | NIF_TIP
            Message = Callback,
            Tip = TrayLabels.Tip
        };
        root = GCHandle.Alloc(this);
        if (!SetWindowSubclass(hwnd, Procedure, IconId, GCHandle.ToIntPtr(root)))
        {
            var error = Marshal.GetLastPInvokeError();
            root.Free();
            throw new InvalidOperationException($"Tray stage=subclass hwnd=0x{hwnd:X} success=false errorHint={error}");
        }
        Trace.TraceInformation($"Tray stage=subclass hwnd=0x{hwnd:X} success=true");
        registration.Start();
    }

    private (bool Success, int ErrorHint) TryAdd()
    {
        // Even if the system resource is temporarily unavailable, keep the hook and retry.
        if (data.Icon == 0) (data.Icon, sharedIcon) = LoadTrayIcon();
        return data.Icon == 0 ? (false, 0) : Notify(ShellOperation.NIM_ADD);
    }

    private Action ScheduleRetry(TimeSpan interval, Action retry)
    {
        var timer = dispatcher.CreateTimer();
        timer.IsRepeating = false;
        timer.Interval = interval;
        void Tick(DispatcherQueueTimer sender, object args)
        {
            sender.Tick -= Tick;
            retry();
        }
        timer.Tick += Tick;
        timer.Start();
        return () =>
        {
            timer.Stop();
            timer.Tick -= Tick;
        };
    }

    private (bool Success, int ErrorHint) Notify(ShellOperation operation)
    {
        var attempt = Diagnostics;
        var success = Shell_NotifyIconW(operation, ref data);
        // Shell does not guarantee a meaningful last error. Only its BOOL decides registration.
        var hint = success ? 0 : Marshal.GetLastPInvokeError();
        var summary = $"Tray stage=shell hwnd=0x{data.Window:X} operation={operation} trigger={attempt.Trigger} attempt={attempt.Attempt} success={success}";
        if (success) Trace.TraceInformation(summary);
        else Trace.TraceWarning($"{summary} errorHint={hint}");
        return (success, hint);
    }

    private static (nint Handle, bool Shared) LoadTrayIcon()
    {
        // Explorer's taskbar can be light while the application is dark, and vice versa.
        const string key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        const uint imageIcon = 1, loadFromFile = 0x10;
        var size = GetSystemMetrics(49); // SM_CXSMICON
        // Log known resource names only, never the installation directory or process path.
        static nint Loaded(nint icon, string source)
        {
            var error = icon == 0 ? Marshal.GetLastPInvokeError() : 0;
            if (icon == 0) Trace.TraceWarning($"Tray stage=icon source={source} success=false errorHint={error}");
            else Trace.TraceInformation($"Tray stage=icon source={source} success=true");
            return icon;
        }
        nint Load(string file)
        {
            var source = $"assets/brand/{file}";
            var icon = LoadImageW(0, Path.Combine(AppContext.BaseDirectory, "assets", "brand", file),
                imageIcon, size, size, loadFromFile);
            return Loaded(icon, source);
        }
        try
        {
            if (Microsoft.Win32.Registry.GetValue(key, "SystemUsesLightTheme", null) is int light)
            {
                var icon = Load(light == 0 ? "axis-tray-dark.ico" : "axis-tray-light.ico");
                if (icon != 0) return (icon, false);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Trace.TraceWarning("Tray stage=theme unavailable={0}", ex.GetType().Name);
        }
        var app = Load("axis.ico");
        if (app != 0) return (app, false);
        if (Environment.ProcessPath is { } exe)
        {
            var count = ExtractIconExW(exe, 0, 0, out app, 1);
            if (Loaded(count == 1 ? app : 0, "embedded") != 0) return (app, false);
        }
        const int idiApplication = 32512;
        return (Loaded(LoadIconW(0, idiApplication), "IDI_APPLICATION"), true);
    }

    private void ReleaseIcon()
    {
        // LoadIconW returns a shared system resource. Only file/executable icons are owned.
        if (!sharedIcon && data.Icon != 0 && !DestroyIcon(data.Icon))
            Trace.TraceWarning($"Tray stage=DestroyIcon error={Marshal.GetLastPInvokeError()}");
    }

    private void RefreshIcon(bool rebuilding)
    {
        var (icon, shared) = LoadTrayIcon();
        if (icon != 0)
        {
            ReleaseIcon();
            data.Icon = icon;
            sharedIcon = shared;
        }
        if (rebuilding) registration.OnTaskbarCreated();
        else if (IsRegistered) Notify(ShellOperation.NIM_MODIFY);
    }

    private static nint WindowProc(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nint reference)
    {
        var tray = (TrayIcon)GCHandle.FromIntPtr(reference).Target!;
        try
        {
            if (message == NcDestroy)
            {
                tray.Dispose();
                // If removal failed earlier, the destroyed HWND can no longer invoke this hook.
                if (tray.root.IsAllocated) tray.root.Free();
            }
            else if (!tray.disposed && message == Callback && wParam == IconId)
            {
                switch ((uint)lParam)
                {
                    case LeftUp:
                    case LeftDoubleClick: tray.open(); break;
                    case RightUp: tray.ShowMenu(); break;
                }
                return 0;
            }
            else if (!tray.disposed && message == tray.taskbarCreated && message != 0)
                tray.RefreshIcon(rebuilding: true);
            else if (!tray.disposed && message is SettingChange or DpiChanged)
                tray.RefreshIcon(rebuilding: false);
        }
        catch (Exception ex)
        {
            // Do not unwind a managed callback through comctl32.
            Trace.TraceError("Tray callback failed: {0}", ex.GetType().Name);
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    public void RefreshLanguage()
    {
        if (disposed) return;
        data.Tip = TrayLabels.Tip;
        if (IsRegistered) Notify(ShellOperation.NIM_MODIFY);
    }

    private void ShowMenu()
    {
        if (!GetCursorPos(out var cursor)) return;
        var menu = CreatePopupMenu();
        if (menu == 0) return;
        uint choice;
        try
        {
            if (!AppendMenuW(menu, 0, 1, TrayLabels.Open) || !AppendMenuW(menu, 0, 2, TrayLabels.Battery) ||
                !AppendMenuW(menu, 0x800, 0, null) || !AppendMenuW(menu, 0, 3, TrayLabels.Exit)) return;
            SetForegroundWindow(data.Window);
            // TPM_RETURNCMD | TPM_NONOTIFY | TPM_RIGHTBUTTON
            choice = TrackPopupMenu(menu, 0x182, cursor.X, cursor.Y, 0, data.Window, 0);
            if (!disposed) PostMessageW(data.Window, 0, 0, 0);
        }
        finally { DestroyMenu(menu); }

        if (disposed) return; // TrackPopupMenu runs a nested message loop.
        switch (choice)
        {
            case 1: open(); break;
            case 2: toggleHud(); break;
            case 3: exit(); break;
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        if (Environment.CurrentManagedThreadId != ownerThread)
            throw new InvalidOperationException("Dispose on the window thread.");
        disposed = true;
        var registered = IsRegistered;
        registration.Dispose();
        if (registered) Notify(ShellOperation.NIM_DELETE);
        ReleaseIcon();
        if (RemoveWindowSubclass(data.Window, Procedure, IconId)) root.Free();
        else Trace.TraceWarning($"Tray stage=RemoveWindowSubclass errorHint={Marshal.GetLastPInvokeError()}");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct IconData
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, Message;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string? Info;
        public uint TimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string? InfoTitle;
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }

    private delegate nint SubclassProc(nint hwnd, uint msg, nuint w, nint l, nuint id, nint reference);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nuint id, nint reference);
    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc proc, nuint id);
    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(nint hwnd, uint msg, nuint w, nint l);
    [DllImport("shell32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool Shell_NotifyIconW(ShellOperation operation, ref IconData data);
    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint ExtractIconExW(string file, int index, nint large, out nint small, uint count);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint LoadImageW(nint instance, string name, uint type, int width, int height, uint flags);
    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern nint LoadIconW(nint instance, nint name);
    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll")]
    private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(nint menu, uint flags, nuint id, string? text);
    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")]
    private static extern uint TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint hwnd, nint rect);
    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool PostMessageW(nint hwnd, uint msg, nuint w, nint l);
}
