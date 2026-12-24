using System.ComponentModel;
using System.Runtime.InteropServices;
using UniHub.Shared;

namespace UniHub.Adapter.WindowsDisplay;

internal static partial class DisplayConfig
{
    private const uint AllPaths = 1, ActivePaths = 2;
    private const uint Supplied = 0x20, Validate = 0x40, ApplyNow = 0x80, AllowChanges = 0x400;

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct HdrState
    {
        public Header Header;
        public uint Enabled;
    }

    [DllImport("user32.dll")]
    private static extern int DisplayConfigSetDeviceInfo(in HdrState state);

    [DllImport("user32.dll")]
    private static extern int SetDisplayConfig(uint count, [In] Path[] paths, uint size, [In] Mode[]? modes, uint flags);

    private static void Check(int error)
    {
        if (error != 0) throw new Win32Exception(error);
    }

    internal static uint ConfigurationFlags(Array? modes) =>
        modes is null ? Supplied | AllowChanges : Supplied;

    private static void Set(Path[] paths, Mode[]? modes)
    {
        uint count = (uint)paths.Length, size = (uint)(modes?.Length ?? 0);
        uint flags = ConfigurationFlags(modes);
        Check(SetDisplayConfig(count, paths, size, modes, flags | Validate));
        Check(SetDisplayConfig(count, paths, size, modes, flags | ApplyNow));
    }

    public static Action CaptureRestore()
    {
        var (paths, modes) = Query(ActivePaths);
        var original = paths.Select(p => Describe(p, modes)).ToDictionary(o => o.Id);
        if (original.Count == 0 || original.Values.Any(o => o.Width <= 0 || o.Height <= 0 ||
            o.HdrSupported == null || o.HdrEnabled == null))
            throw new InvalidOperationException("无法确认显示器原始状态。");
        return () =>
        {
            Set(paths, modes);
            SetColors(original.ToDictionary(k => k.Key, k => k.Value.HdrEnabled == true));
            var restored = Read().Where(o => o.Active).ToDictionary(o => o.Id);
            if (restored.Count != original.Count || original.Values.Any(o =>
                !restored.TryGetValue(o.Id, out var r) || (r.X, r.Y, r.Width, r.Height, r.HdrEnabled) !=
                    (o.X, o.Y, o.Width, o.Height, o.HdrEnabled)))
                throw new IOException("原显示配置回读失败。");
        };
    }

    public static void Apply(Layout next)
    {
        var desired = next.Screens.Where(k => k.Value.Enabled).ToDictionary(k => k.Key, k => k.Value.Hdr);
        var (paths, modes) = Query(ActivePaths);
        var active = paths.Select(p => Describe(p, modes)).ToArray();
        if (!desired.Keys.ToHashSet().SetEquals(active.Select(o => o.Id)))
        {
            // Let Windows choose timings for newly enabled targets, then rebase the primary.
            Set(SelectPaths(desired.Keys.OrderByDescending(id => id == next.Primary)), null);
            (paths, modes) = Query(ActivePaths);
            active = paths.Select(p => Describe(p, modes)).ToArray();
        }
        var primary = active.Single(o => o.Id == next.Primary);
        if (!primary.Primary)
        {
            foreach (uint index in paths.Select(p => p.SourceMode).Distinct())
            {
                if (index >= modes.Length || modes[index].Type != 1) throw new InvalidDataException();
                modes[index].X -= primary.X;
                modes[index].Y -= primary.Y;
            }
            Set(paths, modes);
        }
        SetColors(desired);
        var actual = Read().Where(o => o.Active).ToDictionary(o => o.Id);
        if (actual.Count != desired.Count || desired.Any(kv =>
            !actual.TryGetValue(kv.Key, out var output) || output.HdrEnabled != kv.Value))
            throw new IOException("无法验证活动显示器的 HDR 状态。");
    }

    private static Path[] SelectPaths(IEnumerable<string> ids)
    {
        var (paths, modes) = Query(AllPaths);
        var candidates = paths.Where(p => p.Available != 0 || (p.Flags & 1) != 0).OrderByDescending(p => p.Flags & 1)
            .GroupBy(p => (p.TargetAdapter, p.TargetId)).ToDictionary(g => Describe(g.First(), modes).Id, g => g.ToArray());
        var used = new HashSet<(long, uint)>();
        var chosen = new List<Path>();
        foreach (string id in ids)
        {
            var path = candidates[id].First(p => used.Add((p.SourceAdapter, p.SourceId)));
            path.Flags = 1;
            path.SourceMode = path.TargetMode = uint.MaxValue;
            chosen.Add(path);
        }
        return [.. chosen];
    }

    private static void SetColors(Dictionary<string, bool> desired)
    {
        var (paths, modes) = Query(ActivePaths);
        foreach (var path in paths)
        {
            var output = Describe(path, modes);
            bool enabled = desired[output.Id];
            if (output.HdrEnabled == enabled) continue;
            if (output.HdrSupported != true || output.HdrEnabled == null)
                throw new InvalidOperationException("HDR 状态不可用。");
            // DISPLAYCONFIG_DEVICE_INFO_SET_HDR_STATE, not the combined advanced-color toggle.
            var state = new HdrState { Header = new(16, Marshal.SizeOf<HdrState>(), path.TargetAdapter, path.TargetId),
                Enabled = enabled ? 1u : 0u };
            Check(DisplayConfigSetDeviceInfo(state));
        }
    }
}
