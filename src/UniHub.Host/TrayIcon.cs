using System.Runtime.InteropServices;
using UniHub.UI;

namespace UniHub.Host;

// Create and dispose on the thread owning the WinUI main window.
internal sealed class TrayIcon : IDisposable
{
    private const uint Callback = 0x8000 + 0x315, IconId = 1;
    private const uint Add = 0, Modify = 1, Delete = 2, NcDestroy = 0x82;
    private const uint SettingChange = 0x001A, DpiChanged = 0x02E0;
    private const uint LeftUp = 0x202, LeftDoubleClick = 0x203, RightUp = 0x205;
    private static readonly SubclassProc Procedure = WindowProc;
    private readonly uint taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
    private readonly Action open, toggleHud;
    private readonly int ownerThread = Environment.CurrentManagedThreadId;
    private IconData data;
    private GCHandle root;
    private bool disposed;

    public TrayIcon(nint hwnd, Action open, Action toggleHud)
    {
        if (hwnd == 0) throw new InvalidOperationException("Tray window unavailable.");
        this.open = open;
        this.toggleHud = toggleHud;
        data = new()
        {
            Size = (uint)Marshal.SizeOf<IconData>(),
            Window = hwnd,
            Id = IconId,
            Flags = 1 | 2 | 4, // NIF_MESSAGE | NIF_ICON | NIF_TIP
            Message = Callback,
            Icon = LoadTrayIcon(),
            Tip = TrayLabels.Tip
        };
        if (data.Icon == 0) throw new InvalidOperationException("Tray icon unavailable.");
        root = GCHandle.Alloc(this);
        if (!SetWindowSubclass(hwnd, Procedure, IconId, GCHandle.ToIntPtr(root)))
        {
            DestroyIcon(data.Icon);
            root.Free();
            throw new InvalidOperationException("Cannot subclass the tray owner.");
        }
        if (!Shell_NotifyIconW(Add, ref data))
        {
            Dispose();
            throw new InvalidOperationException($"Cannot add {data.Tip} to the notification area.");
        }
    }

    private static nint LoadTrayIcon()
    {
        // Explorer's taskbar can be light while the application is dark, and vice versa.
        const string key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        const uint imageIcon = 1, loadFromFile = 0x10;
        var size = GetSystemMetrics(49); // SM_CXSMICON
        nint Load(string file) => LoadImageW(0, Path.Combine(AppContext.BaseDirectory, "assets", "brand", file),
            imageIcon, size, size, loadFromFile);
        try
        {
            if (Microsoft.Win32.Registry.GetValue(key, "SystemUsesLightTheme", null) is int light)
            {
                var icon = Load(light == 0 ? "axis-tray-dark.ico" : "axis-tray-light.ico");
                if (icon != 0) return icon;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            System.Diagnostics.Trace.TraceWarning("Taskbar theme unavailable: {0}", ex.Message);
        }
        var app = Load("axis.ico");
        if (app == 0 && Environment.ProcessPath is { } exe)
            ExtractIconExW(exe, 0, 0, out app, 1);
        return app;
    }

    private void RefreshIcon(uint operation)
    {
        var previous = data.Icon;
        var next = LoadTrayIcon();
        if (next != 0) data.Icon = next;
        if (Shell_NotifyIconW(operation, ref data))
        {
            if (next != 0) DestroyIcon(previous);
        }
        else
        {
            data.Icon = previous;
            if (next != 0) DestroyIcon(next);
        }
    }

    private static nint WindowProc(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nint reference)
    {
        var tray = (TrayIcon)GCHandle.FromIntPtr(reference).Target!;
        try
        {
            if (message == NcDestroy) tray.Dispose();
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
                tray.RefreshIcon(Add);
            else if (!tray.disposed && message is SettingChange or DpiChanged)
                tray.RefreshIcon(Modify);
        }
        catch (Exception ex)
        {
            // Do not unwind a managed callback through comctl32.
            System.Diagnostics.Trace.TraceError("Tray callback failed: {0}", ex);
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    public void RefreshLanguage()
    {
        if (disposed) return;
        data.Tip = TrayLabels.Tip;
        if (!Shell_NotifyIconW(Modify, ref data))
            System.Diagnostics.Trace.TraceError("Cannot update tray tooltip.");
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
            // WM_CLOSE uses the same cancellable rollback path as the title bar.
            case 3: PostMessageW(data.Window, 0x0010, 0, 0); break;
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        if (Environment.CurrentManagedThreadId != ownerThread)
            throw new InvalidOperationException("Dispose on the window thread.");
        disposed = true;
        Shell_NotifyIconW(Delete, ref data);
        DestroyIcon(data.Icon);
        if (RemoveWindowSubclass(data.Window, Procedure, IconId)) root.Free();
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

    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nuint id, nint reference);
    [DllImport("comctl32.dll")]
    private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc proc, nuint id);
    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(nint hwnd, uint msg, nuint w, nint l);
    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern bool Shell_NotifyIconW(uint operation, ref IconData data);
    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconExW(string file, int index, nint large, out nint small, uint count);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern nint LoadImageW(nint instance, string name, uint type, int width, int height, uint flags);
    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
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
