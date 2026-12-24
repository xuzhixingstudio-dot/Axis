using System.Runtime.InteropServices;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("UniHub.Adapter.GenericGpu.Tests")]

namespace UniHub.Adapter.GenericGpu;

public static class Probe
{
    public static bool Matches(uint vendorId, uint deviceId) =>
        vendorId is 0x1002 or 0x8086 && deviceId is > 0 and < 0xffff;
}

// Windows SDK d3dkmthk.h. LUID is two 32-bit words, aligned on a 4-byte boundary.
[StructLayout(LayoutKind.Sequential)]
internal struct AdapterInfo
{
    public uint Handle, Low, High, Sources, PreciseRegions;
    public readonly ulong Luid => ((ulong)High << 32) | Low;
}

[StructLayout(LayoutKind.Explicit, Size = 28)]
internal struct DeviceIds
{
    [FieldOffset(0)] public uint Index;
    [FieldOffset(4)] public uint Vendor;
    [FieldOffset(8)] public uint Device;
}

[StructLayout(LayoutKind.Explicit, Size = 64)]
internal struct PerfData
{
    [FieldOffset(0)] public uint Index;
    [FieldOffset(48)] public uint FanRpm;
    [FieldOffset(52)] public uint Power;
    [FieldOffset(56)] public uint Temperature;
}

internal interface IKmt
{
    int Enumerate(AdapterInfo[] adapters);
    uint Count(uint handle);
    DeviceIds Identity(uint handle, uint index);
    PerfData Performance(uint handle, uint index);
    int Close(uint handle);
}

internal sealed class Kmt : IKmt
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Enumeration
    {
        public uint Count;
        public nint Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct QueryInfo
    {
        public uint Handle, Type;
        public nint Data;
        public uint Size;
    }

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern int D3DKMTEnumAdapters2(ref Enumeration request);
    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern int D3DKMTQueryAdapterInfo(ref QueryInfo request);
    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern int D3DKMTCloseAdapter(ref uint handle);

    public int Enumerate(AdapterInfo[] adapters)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess) return 0;
        var buffer = GCHandle.Alloc(adapters, GCHandleType.Pinned);
        try
        {
            var request = new Enumeration { Count = (uint)adapters.Length, Data = buffer.AddrOfPinnedObject() };
            return D3DKMTEnumAdapters2(ref request) == 0 && request.Count <= adapters.Length ? (int)request.Count : 0;
        }
        finally { buffer.Free(); }
    }

    private static T Query<T>(uint handle, uint type, T input) where T : unmanaged
    {
        var buffer = GCHandle.Alloc(input, GCHandleType.Pinned);
        try
        {
            var query = new QueryInfo { Handle = handle, Type = type,
                Data = buffer.AddrOfPinnedObject(), Size = (uint)Marshal.SizeOf<T>() };
            return D3DKMTQueryAdapterInfo(ref query) == 0 ? (T)buffer.Target! : default;
        }
        finally { buffer.Free(); }
    }

    public uint Count(uint handle) => Query(handle, 30, 0u); // PHYSICALADAPTERCOUNT
    public DeviceIds Identity(uint handle, uint index) =>
        Query(handle, 31, new DeviceIds { Index = index }); // PHYSICALADAPTERDEVICEIDS
    public PerfData Performance(uint handle, uint index) =>
        Query(handle, 62, new PerfData { Index = index }); // ADAPTERPERFDATA
    public int Close(uint handle) => D3DKMTCloseAdapter(ref handle);
}
