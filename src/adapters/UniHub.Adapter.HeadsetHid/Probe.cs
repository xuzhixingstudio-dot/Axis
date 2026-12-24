namespace UniHub.Adapter.HeadsetHid;

public static class Probe
{
    internal static bool Allowed(ushort vid, ushort pid, int mi) =>
        !WindowsHid.Blocked(vid, pid) && vid == 0x054C && pid == 0x0FA8 && mi == 5;
    // MI_00 and MI_03 remain exclusively with INZONEHeadset.sys.

    public static bool Matches(Endpoint e) => Allowed(e.Vid, e.Pid, e.Interface) &&
        e is { Page: 0xFF04, Usage: 1, InputBytes: 64, OutputBytes: 64, FeatureBytes: 0 };

    public static bool ReferenceOnly(Endpoint e) => Allowed(e.Vid, e.Pid, e.Interface) &&
        e is { Page: 0xFF13, Usage: 1, InputBytes: 62, OutputBytes: 62, FeatureBytes: 0 };

    public static Endpoint[] Inventory() => [.. WindowsHid.Scan().Where(e => Matches(e) || ReferenceOnly(e))];
    public static IReadOnlyList<Endpoint> Enumerate() => WindowsHid.Scan().Where(Matches).ToArray();
}
