using System.Runtime.InteropServices;

namespace UniHub.Adapter.NvidiaGpu;

// Explicit one-shot diagnostic only. A raw response does not identify an RGB controller.
// OpenRGB i2c_smbus/Windows/i2c_smbus_nvapi.cpp uses non-DDC GPU port 1.
// The Fusion 2 detector also sends an identification packet. We omit that write.
internal static class AorusRgbProbe
{
    internal sealed record Reply(string Address, int Status, uint Length, string? Data);
    internal static bool Matches(uint device, uint subsystem) => device == 0x2B8710DE && subsystem == 0x41881458;
    internal static byte WireAddress(int address) => address is 0x47 or 0x62 or 0x63 or 0x71
        ? (byte)(address << 1) : throw new ArgumentOutOfRangeException(nameof(address));

    [StructLayout(LayoutKind.Sequential)]
    private struct I2cV3
    {
        public uint Version, DisplayMask;
        public byte Ddc, Address;
        public nint Register;
        public uint RegisterLength;
        public nint Data;
        public uint Length, Speed, SpeedKhz;
        public byte Port;
        public uint PortSet;
    }

    private delegate nint Query(uint id);
    private delegate int Lifecycle();
    private delegate int Enumerate([Out] nint[] handles, out int count);
    private delegate int Identify(nint handle, out uint device, out uint subsystem, out uint revision, out uint extended);
    private delegate int ReadEx(nint handle, ref I2cV3 info, ref uint reserved);

    internal static Reply[] Read()
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess || Marshal.SizeOf<I2cV3>() != 64)
            throw new PlatformNotSupportedException();
        var library = NativeLibrary.Load(Path.Combine(Environment.SystemDirectory, "nvapi64.dll"));
        try
        {
            var query = Marshal.GetDelegateForFunctionPointer<Query>(NativeLibrary.GetExport(library, "nvapi_QueryInterface"));
            T Bind<T>(uint id) where T : Delegate
            {
                var entry = query(id);
                return entry == 0 ? throw new EntryPointNotFoundException($"NVAPI {id:X8}") :
                    Marshal.GetDelegateForFunctionPointer<T>(entry);
            }
            var unload = Bind<Lifecycle>(0xD22BDD7E);
            if (Bind<Lifecycle>(0x0150E828)() != 0) throw new IOException("NVAPI initialization failed");
            try
            {
                nint[] handles = new nint[64];
                if (Bind<Enumerate>(0xE5AC921F)(handles, out int count) != 0 || count is < 1 or > 64)
                    throw new IOException("NVAPI enumeration failed");
                var identify = Bind<Identify>(0x2DDFB66E);
                var gpu = handles.Take(count).Single(h => identify(h, out var device, out var sub, out _, out _) == 0 &&
                    Matches(device, sub));
                var read = Bind<ReadEx>(0x4D7B0709);
                return [.. new[] { 0x47, 0x62, 0x63, 0x71 }.Select(a => ReadAddress(gpu, read, a))];
            }
            finally { unload(); }
        }
        finally { NativeLibrary.Free(library); }
    }

    private static Reply ReadAddress(nint gpu, ReadEx read, int address)
    {
        var bytes = GC.AllocateArray<byte>(4, pinned: true);
        var info = new I2cV3
        {
            Version = (3u << 16) | (uint)Marshal.SizeOf<I2cV3>(), Address = WireAddress(address),
            Port = 1, PortSet = 1, Speed = 0xFFFF, Data = Marshal.UnsafeAddrOfPinnedArrayElement(bytes, 0), Length = 4
        };
        uint reserved = 0;
        int status = read(gpu, ref info, ref reserved);
        return new($"0x{address:X2}", status, info.Length,
            status == 0 && info.Length <= bytes.Length ? Convert.ToHexString(bytes, 0, (int)info.Length) : null);
    }
}
