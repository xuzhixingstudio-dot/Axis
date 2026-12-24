using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

[assembly: InternalsVisibleTo("UniHub.Adapter.Telemetry.Tests")]

namespace UniHub.Adapter.NvidiaGpu;

public enum FanPolicy : uint { Automatic = 0, Manual = 1 }
public sealed record NvmlFan(uint Percent, FanPolicy Policy);
public sealed record AcousticTarget(uint Min, uint Current, uint Max);
public sealed record NvmlPower(uint Milliwatts, uint Min, uint Max, uint Default);

internal interface INvmlDevice : IDisposable
{
    uint FanCount { get; }
    uint MaxTemperature { get; }
    uint Temperature();
    AcousticTarget? Acoustic() => null;
    void SetAcoustic(uint value) => throw new NvmlFailure(ControlStatus.ReadOnly, "温度目标不可用。");
    NvmlPower Power();
    NvmlFan Fan(uint index);
    uint Target(uint index);
    void SetPower(uint milliwatts);
    void SetSpeed(uint index, uint percent);
    void DefaultFan(uint index);
    void AutomaticPolicy(uint index);
}

internal sealed class NvmlFailure(ControlStatus status, string message) : Exception(message)
{
    internal ControlResult Result => new(status, Message);
    internal static void Check(int code, [CallerArgumentExpression(nameof(code))] string? operation = null)
    {
        if (code == 4)
            throw new NvmlFailure(ControlStatus.ElevationRequired, "NVML 权限不足，请由提权的 UniHub.Daemon 执行。");
        if (code != 0)
            throw new NvmlFailure(ControlStatus.DriverError, $"NVML {operation} ({code})");
    }
}

// The ordinary telemetry driver never opens a control session. Resolve the entire optional
// control ABI (including the recovery functions) before permitting even the first write.
internal sealed class NvmlDevice : INvmlDevice
{
    private delegate int Lifecycle();
    private delegate int Handle(uint index, out nint device);
    private delegate int Query(nint device, out uint value);
    private delegate int Indexed(nint device, uint index, out uint value);
    private delegate int SetThreshold(nint device, uint kind, ref int celsius);
    private delegate int Bounds(nint device, out uint min, out uint max);
    private delegate int Set(nint device, uint value);
    private delegate int SetFan(nint device, uint index, uint value);

    private readonly nint library = Probe.LoadLibrary();
    private readonly nint gpu;
    private readonly Lifecycle shutdown;
    private readonly Query limit, defaultLimit;
    private readonly Bounds constraints;
    private readonly Indexed speed, policy, target, temperature, threshold;
    private readonly SetThreshold? setThreshold;
    private readonly Set setLimit, defaultFan;
    private readonly SetFan setSpeed, setPolicy;

    public uint FanCount { get; }
    public uint MaxTemperature { get; }

    internal NvmlDevice(uint index)
    {
        T Bind<T>(string symbol) where T : Delegate =>
            Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, symbol));

        try
        {
            var init = Bind<Lifecycle>("nvmlInit_v2");
            shutdown = Bind<Lifecycle>("nvmlShutdown");
            var handle = Bind<Handle>("nvmlDeviceGetHandleByIndex_v2");
            constraints = Bind<Bounds>("nvmlDeviceGetPowerManagementLimitConstraints");
            limit = Bind<Query>("nvmlDeviceGetPowerManagementLimit");
            defaultLimit = Bind<Query>("nvmlDeviceGetPowerManagementDefaultLimit");
            setLimit = Bind<Set>("nvmlDeviceSetPowerManagementLimit");
            var count = Bind<Query>("nvmlDeviceGetNumFans");
            speed = Bind<Indexed>("nvmlDeviceGetFanSpeed_v2");
            target = Bind<Indexed>("nvmlDeviceGetTargetFanSpeed");
            policy = Bind<Indexed>("nvmlDeviceGetFanControlPolicy_v2");
            setSpeed = Bind<SetFan>("nvmlDeviceSetFanSpeed_v2");
            setPolicy = Bind<SetFan>("nvmlDeviceSetFanControlPolicy");
            defaultFan = Bind<Set>("nvmlDeviceSetDefaultFanSpeed_v2");
            temperature = Bind<Indexed>("nvmlDeviceGetTemperature");
            threshold = Bind<Indexed>("nvmlDeviceGetTemperatureThreshold");
            if (NativeLibrary.TryGetExport(library, "nvmlDeviceSetTemperatureThreshold", out var setter))
                setThreshold = Marshal.GetDelegateForFunctionPointer<SetThreshold>(setter);
            NvmlFailure.Check(init());
            try
            {
                NvmlFailure.Check(handle(index, out gpu));
                NvmlFailure.Check(count(gpu, out var fans));
                FanCount = fans;
                NvmlFailure.Check(threshold(gpu, 3, out var max)); // NVML_TEMPERATURE_THRESHOLD_GPU_MAX
                MaxTemperature = max;
            }
            catch { shutdown(); throw; }
        }
        catch { NativeLibrary.Free(library); throw; }
    }

    public NvmlPower Power()
    {
        NvmlFailure.Check(constraints(gpu, out var min, out var max));
        NvmlFailure.Check(limit(gpu, out var current));
        NvmlFailure.Check(defaultLimit(gpu, out var baseline));
        return new(current, min, max, baseline);
    }

    public NvmlFan Fan(uint index)
    {
        NvmlFailure.Check(policy(gpu, index, out var mode));
        NvmlFailure.Check(speed(gpu, index, out var percent));
        return new(percent, (FanPolicy)mode);
    }

    public uint Target(uint index)
    {
        NvmlFailure.Check(target(gpu, index, out var value));
        return value;
    }

    public uint Temperature()
    {
        NvmlFailure.Check(temperature(gpu, 0, out var value));
        return value;
    }

    public AcousticTarget? Acoustic()
    {
        // NVML_TEMPERATURE_THRESHOLD_ACOUSTIC_{MIN,CURR,MAX}. Never substitute GPU_MAX.
        if (setThreshold == null || threshold(gpu, 4, out var min) != 0 ||
            threshold(gpu, 5, out var current) != 0 || threshold(gpu, 6, out var max) != 0)
            return null;
        return new(min, current, max);
    }

    public void SetAcoustic(uint value)
    {
        int temp = checked((int)value);
        NvmlFailure.Check(setThreshold!(gpu, 5, ref temp));
    }

    public void SetPower(uint milliwatts) => NvmlFailure.Check(setLimit(gpu, milliwatts));
    public void SetSpeed(uint index, uint percent) => NvmlFailure.Check(setSpeed(gpu, index, percent));
    public void DefaultFan(uint index) => NvmlFailure.Check(defaultFan(gpu, index));
    public void AutomaticPolicy(uint index) => NvmlFailure.Check(setPolicy(gpu, index, (uint)FanPolicy.Automatic));

    public void Dispose()
    {
        shutdown();
        NativeLibrary.Free(library);
    }
}
