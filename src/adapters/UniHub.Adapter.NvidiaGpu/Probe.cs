using System.Runtime.InteropServices;
using System.Text;

namespace UniHub.Adapter.NvidiaGpu;

public static class Probe
{
    private const string Library = "nvml.dll";

    static Probe()
    {
        NativeLibrary.SetDllImportResolver(typeof(Probe).Assembly, (name, _, _) => name == Library ? LoadLibrary() : 0);
    }

    internal static nint LoadLibrary()
    {
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string[] paths = [
            Path.Combine(Environment.SystemDirectory, Library),
            Path.Combine(programFiles, "NVIDIA Corporation", "NVSMI", Library)
        ];
        foreach (var path in paths)
            if (Path.IsPathFullyQualified(path) && NativeLibrary.TryLoad(path, out var handle))
                return handle;
        // Do not fall back to the current directory or PATH.
        throw new DllNotFoundException(Library);
    }

    public static (uint Index, Sample Sample)[] CaptureAll()
    {
        if (!OperatingSystem.IsWindows()) return [];
        try
        {
            if (nvmlInit_v2() != 0) return [];
            try
            {
                if (nvmlDeviceGetCount_v2(out var count) != 0) return [];
                return Enumerate(count, index => nvmlDeviceGetHandleByIndex_v2(index, out var handle) == 0
                    ? ReadDevice(handle, true) : null);
            }
            finally { nvmlShutdown(); }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        { return []; }
    }

    internal static (uint Index, Sample Sample)[] Enumerate(uint count, Func<uint, Sample?> capture)
    {
        List<(uint, Sample)> devices = [];
        for (uint i = 0; i < count; i++)
            if (capture(i) is { Error: null } sample) devices.Add((i, sample));
        return [.. devices];
    }

    [DllImport(Library)] private static extern int nvmlDeviceGetCount_v2(out uint count);
    [DllImport(Library)] private static extern int nvmlDeviceGetNumFans(nint device, out uint count);
    private static uint? FanCount(nint device)
    {
        try { return nvmlDeviceGetNumFans(device, out var count) == 0 ? count : null; }
        catch (EntryPointNotFoundException) { return null; }
    }

    public static Sample Capture(uint index = 0) => Capture(index, true);

    internal static Sample Capture(uint index, bool includeVersion)
    {
        if (!OperatingSystem.IsWindows()) return new(Error: "WindowsRequired");
        try
        {
            int init = nvmlInit_v2();
            if (init != 0) return new(Error: $"NVML init ({init})");
            try
            {
                int status = nvmlDeviceGetHandleByIndex_v2(index, out var device);
                return status == 0 ? ReadDevice(device, includeVersion) : new(Error: $"NVML device ({status})");
            }
            finally { nvmlShutdown(); }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return new(Error: "NvmlUnavailable");
        }
    }

    private static Sample ReadDevice(nint device, bool includeVersion)
    {
        var name = new StringBuilder(128);
        var bios = new StringBuilder(96);
        bool memoryOk = nvmlDeviceGetMemoryInfo(device, out var memory) == 0;
        bool limitsOk = nvmlDeviceGetPowerManagementLimitConstraints(device, out var min, out var max) == 0;
        return new(
            Name: nvmlDeviceGetName(device, name, (uint)name.Capacity) == 0 ? name.ToString() : null,
            Vbios: includeVersion && nvmlDeviceGetVbiosVersion(device, bios, (uint)bios.Capacity) == 0 ? bios.ToString() : null,
            TemperatureC: nvmlDeviceGetTemperature(device, 0, out var temp) == 0 ? temp : null,
            InstantMilliwatts: InstantPower(device),
            LimitMilliwatts: nvmlDeviceGetPowerManagementLimit(device, out var limit) == 0 ? limit : null,
            DefaultMilliwatts: nvmlDeviceGetPowerManagementDefaultLimit(device, out var normal) == 0 ? normal : null,
            MinMilliwatts: limitsOk ? min : null, MaxMilliwatts: limitsOk ? max : null,
            GraphicsMHz: nvmlDeviceGetClockInfo(device, 0, out var clock) == 0 ? clock : null,
            Acoustic: Acoustic(device),
            MemoryMHz: nvmlDeviceGetClockInfo(device, 2, out var memClock) == 0 ? memClock : null,
            Policy1: Policy(device, 0), Policy2: Policy(device, 1), Policy3: Policy(device, 2),
            UsedBytes: memoryOk ? memory.Used : null, TotalBytes: memoryOk ? memory.Total : null,
            FanPercent: nvmlDeviceGetFanSpeed(device, out var percent) == 0 ? percent : null,
            FanRpm: FanRpm(device), Fan2: FanRpm(device, 1), Fan3: FanRpm(device, 2),
            Generation: nvmlDeviceGetCurrPcieLinkGeneration(device, out var gen) == 0 ? gen : null,
            Width: nvmlDeviceGetCurrPcieLinkWidth(device, out var width) == 0 ? width : null,
            MaxGeneration: nvmlDeviceGetMaxPcieLinkGeneration(device, out var maxGen) == 0 ? maxGen : null,
            MaxWidth: nvmlDeviceGetMaxPcieLinkWidth(device, out var maxWidth) == 0 ? maxWidth : null)
        { FanCount = FanCount(device) };
    }

    [DllImport(Library)] private static extern int nvmlDeviceGetTemperatureThreshold(nint device, uint type, out uint value);

    private static AcousticTarget? Acoustic(nint device)
    {
        try
        {
            if (nvmlDeviceGetTemperatureThreshold(device, 4, out var min) == 0 &&
                nvmlDeviceGetTemperatureThreshold(device, 5, out var current) == 0 &&
                nvmlDeviceGetTemperatureThreshold(device, 6, out var max) == 0 &&
                nvmlDeviceGetTemperatureThreshold(device, 3, out var limit) == 0 &&
                min > 0 && min <= current && current <= max && max <= limit)
                return new(min, current, max);
        }
        catch (EntryPointNotFoundException) { }
        return null;
    }

    private static FanPolicy? Policy(nint device, uint index)
    {
        try
        {
            return nvmlDeviceGetFanControlPolicy_v2(device, index, out var policy) == 0 && Enum.IsDefined(policy)
                ? policy : null;
        }
        catch (EntryPointNotFoundException) { return null; }
    }

    private static uint? InstantPower(nint device)
    {
        // NVML_FI_DEV_POWER_INSTANT, GPU scope. Do not label a 1 s average as instantaneous.
        var field = new FieldValue { Id = 186 };
        try
        {
            return nvmlDeviceGetFieldValues(device, 1, ref field) == 0 && field.Status == 0 && field.Type == 1
                ? (uint)field.Value : null;
        }
        catch (EntryPointNotFoundException) { return null; }
    }

    private static uint? FanRpm(nint device, uint index = 0)
    {
        var fan = new FanInfo { Version = (1u << 24) | (uint)Marshal.SizeOf<FanInfo>(), Index = index };
        try { return nvmlDeviceGetFanSpeedRPM(device, ref fan) == 0 ? fan.Speed : null; }
        catch (EntryPointNotFoundException) { return null; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryInfo { public ulong Total, Free, Used; }

    [StructLayout(LayoutKind.Sequential)]
    private struct FanInfo { public uint Version, Index, Speed; }

    [StructLayout(LayoutKind.Sequential)]
    private struct FieldValue
    {
        public uint Id, Scope;
        public long Timestamp, Latency;
        public int Type, Status;
        public ulong Value;
    }

    [DllImport(Library)] private static extern int nvmlInit_v2();
    [DllImport(Library)] private static extern int nvmlShutdown();
    [DllImport(Library)] private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out nint device);
    [DllImport(Library, ExactSpelling = true, CharSet = CharSet.Ansi)]
    private static extern int nvmlDeviceGetName(nint device, StringBuilder name, uint size);
    [DllImport(Library, ExactSpelling = true, CharSet = CharSet.Ansi)]
    private static extern int nvmlDeviceGetVbiosVersion(nint device, StringBuilder bios, uint size);
    [DllImport(Library)] private static extern int nvmlDeviceGetTemperature(nint device, uint sensor, out uint temp);
    [DllImport(Library)] private static extern int nvmlDeviceGetFieldValues(nint device, int count, ref FieldValue field);
    [DllImport(Library)] private static extern int nvmlDeviceGetPowerManagementDefaultLimit(nint device, out uint limit);
    [DllImport(Library)] private static extern int nvmlDeviceGetPowerManagementLimit(nint device, out uint limit);
    [DllImport(Library)]
    private static extern int nvmlDeviceGetPowerManagementLimitConstraints(nint device, out uint min, out uint max);
    [DllImport(Library)] private static extern int nvmlDeviceGetClockInfo(nint device, uint type, out uint clock);
    [DllImport(Library)] private static extern int nvmlDeviceGetMemoryInfo(nint device, out MemoryInfo memory);
    [DllImport(Library)] private static extern int nvmlDeviceGetFanControlPolicy_v2(nint device, uint index, out FanPolicy policy);
    [DllImport(Library)] private static extern int nvmlDeviceGetFanSpeed(nint device, out uint percent);
    [DllImport(Library)] private static extern int nvmlDeviceGetFanSpeedRPM(nint device, ref FanInfo fan);
    [DllImport(Library)] private static extern int nvmlDeviceGetCurrPcieLinkGeneration(nint device, out uint gen);
    [DllImport(Library)] private static extern int nvmlDeviceGetCurrPcieLinkWidth(nint device, out uint width);
    [DllImport(Library)] private static extern int nvmlDeviceGetMaxPcieLinkGeneration(nint device, out uint gen);
    [DllImport(Library)] private static extern int nvmlDeviceGetMaxPcieLinkWidth(nint device, out uint width);
}
