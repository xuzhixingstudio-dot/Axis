using System.ComponentModel;
using System.Runtime.InteropServices;

namespace UniHub.Adapter.PlatformSensors;

// A service has no interactive window. Use the native callback form (DEVICE_NOTIFY_CALLBACK).
internal sealed class NctPowerNotifications : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint Handler(nint context, uint type, nint setting);

    [StructLayout(LayoutKind.Sequential)]
    private struct Subscription { public nint Callback, Context; }

    private readonly Handler handler;
    private nint registration;

    internal NctPowerNotifications(Action<bool> notify)
    {
        handler = (_, type, _) =>
        {
            if (type is 4 or 7 or 18) notify(type == 4);
            return 0;
        };
        Subscription subscription = new() { Callback = Marshal.GetFunctionPointerForDelegate(handler) };
        uint error = PowerRegisterSuspendResumeNotification(2, in subscription, out registration);
        if (error != 0) throw new Win32Exception((int)error);
    }

    public void Dispose()
    {
        nint handle = Interlocked.Exchange(ref registration, 0);
        if (handle != 0 && PowerUnregisterSuspendResumeNotification(handle) != 0)
            GCHandle.Alloc(handler); // Never let Windows call a collected delegate on unregister failure.
        GC.KeepAlive(handler);
    }

    [DllImport("powrprof.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint PowerRegisterSuspendResumeNotification(uint flags, in Subscription recipient,
        out nint registrationHandle);

    [DllImport("powrprof.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint PowerUnregisterSuspendResumeNotification(nint registrationHandle);
}
