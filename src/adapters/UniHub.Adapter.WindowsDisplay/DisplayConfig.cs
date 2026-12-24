using System.ComponentModel;
using System.Runtime.InteropServices;

namespace UniHub.Adapter.WindowsDisplay;

internal static partial class DisplayConfig
{
    // LUID has DWORD alignment even on x64. The mode union reserves 48 bytes for target timing.
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct Path
    {
        public long SourceAdapter;
        public uint SourceId, SourceMode, SourceStatus;
        public long TargetAdapter;
        public uint TargetId, TargetMode, Technology, Rotation, Scaling, Numerator, Denominator;
        public uint ScanLine, Available, TargetStatus, Flags;
    }

    [StructLayout(LayoutKind.Explicit, Size = 64)]
    private struct Mode
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(16)] public int Width;
        [FieldOffset(20)] public int Height;
        [FieldOffset(28)] public int X;
        [FieldOffset(32)] public int Y;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct Header(uint type, int size, long adapter, uint id)
    {
        public uint Type = type;
        public int Size = size;
        public long Adapter = adapter;
        public uint Id = id;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Target
    {
        public Header Header;
        public uint Flags, Technology;
        public ushort Manufacturer, Product;
        public uint Connector;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DevicePath;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Source
    {
        public Header Header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Color
    {
        public Header Header;
        public uint Flags, Encoding, BitsPerChannel, ActiveMode;
    }

    [DllImport("user32.dll")]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);

    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(uint flags, ref uint paths, [Out] Path[] pathBuffer,
        ref uint modes, [Out] Mode[] modeBuffer, nint topology);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(ref Target info);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(ref Source info);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(ref Color info);

    private static (bool? Supported, bool? Enabled) Hdr(Path path)
    {
        var info = new Color { Header = new(15, Marshal.SizeOf<Color>(), path.TargetAdapter, path.TargetId) };
        if (DisplayConfigGetDeviceInfo(ref info) == 0)
            return ((info.Flags & 16) != 0, (info.Flags & 32) != 0);

        // Pre-24H2 advanced color v1 does not have the final activeColorMode field.
        info = new() { Header = new(9, Marshal.SizeOf<Color>() - 4, path.TargetAdapter, path.TargetId) };
        if (DisplayConfigGetDeviceInfo(ref info) != 0) return (null, null);
        return ((info.Flags & 1) != 0, (info.Flags & 2) != 0);
    }

    private static (Path[] Paths, Mode[] Modes) Query(uint flags)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            int error = GetDisplayConfigBufferSizes(flags, out var count, out var size);
            if (error != 0) throw new Win32Exception(error);
            var paths = new Path[count];
            var modes = new Mode[size];
            error = QueryDisplayConfig(flags, ref count, paths, ref size, modes, 0);
            if (error == 122) continue; // ERROR_INSUFFICIENT_BUFFER after a topology change.
            if (error != 0) throw new Win32Exception(error);
            return (paths[..(int)count], modes[..(int)size]);
        }
        throw new Win32Exception(122);
    }

    public static Output[] Read()
    {
        var (paths, modes) = Query(1); // QDC_ALL_PATHS
        return paths.Where(p => p.Available != 0 || (p.Flags & 1) != 0)
            .OrderByDescending(p => p.Flags & 1).DistinctBy(p => (p.TargetAdapter, p.TargetId))
            .Select(p => Describe(p, modes)).ToArray();
    }

    private static Output Describe(Path path, Mode[] modes)
    {
        bool active = (path.Flags & 1) != 0;
        var target = new Target { Header = new(2, Marshal.SizeOf<Target>(), path.TargetAdapter, path.TargetId) };
        var source = new Source { Header = new(1, Marshal.SizeOf<Source>(), path.SourceAdapter, path.SourceId) };
        bool named = DisplayConfigGetDeviceInfo(ref target) == 0;
        string name = named && target.Name.Length > 0 ? target.Name : "Unknown";
        string device = active && DisplayConfigGetDeviceInfo(ref source) == 0 ? source.Name : "";
        var mode = active && path.SourceMode < modes.Length && modes[path.SourceMode].Type == 1
            ? modes[path.SourceMode] : default;
        var hdr = Hdr(path);
        bool isVirtual = Codec.IsVirtual(name, path.Technology);
        string id = named && target.DevicePath.Length > 0 ? target.DevicePath : $"{path.TargetAdapter}:{path.TargetId}";
        double hz = !active || path.Denominator == 0 ? 0 : (double)path.Numerator / path.Denominator;
        return new(id, name, device, active, isVirtual, mode.Width, mode.Height, mode.X, mode.Y, hz,
            hdr.Supported, hdr.Enabled);
    }
}
