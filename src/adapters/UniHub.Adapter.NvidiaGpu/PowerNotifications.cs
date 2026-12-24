using System.Runtime.InteropServices;

namespace UniHub.Adapter.NvidiaGpu;

// Works without a window/message pump in Session 0.
internal sealed class PowerNotifications : IDisposable
{
    private const uint DeviceNotifyCallback = 2;
    private const uint Suspend = 4, ResumeSuspend = 7, ResumeAutomatic = 18;

    [StructLayout(LayoutKind.Sequential)]
    private struct Subscription { public nint Callback, Context; }

    private delegate uint Notify(nint context, uint type, nint setting);
    private delegate uint Register(uint flags, ref Subscription recipient, out nint registration);
    private delegate uint Unregister(nint registration);

    private readonly Notify callback;
    private readonly nint registration;
    private static readonly nint Library = NativeLibrary.Load(Path.Combine(Environment.SystemDirectory, "powrprof.dll"));

    private static T Bind<T>(string name) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(Library, name));

    private readonly Unregister unregister = Bind<Unregister>("PowerUnregisterSuspendResumeNotification");

    internal PowerNotifications(Action suspend, Action resume)
    {
        callback = (_, type, _) =>
        {
            if (type == Suspend) suspend();
            if (type is ResumeAutomatic or ResumeSuspend) resume();
            return 0;
        };
        var subscription = new Subscription { Callback = Marshal.GetFunctionPointerForDelegate(callback) };
        var register = Bind<Register>("PowerRegisterSuspendResumeNotification");
        var status = register(DeviceNotifyCallback, ref subscription, out registration);
        if (status != 0)
            throw new NvmlFailure(ControlStatus.DriverError, $"系统休眠通知注册失败 ({status})，拒绝接管。");
    }

    public void Dispose()
    {
        // Unregister outside the control lock. Windows may be waiting on an in-flight callback.
        if (unregister(registration) != 0)
            GCHandle.Alloc(callback); // Windows may still hold the function pointer until process exit.
        GC.KeepAlive(callback);
    }
}
