namespace UniHub.Adapter.GamepadHid;

public static class Probe
{
    internal static bool Allowed(ushort vid, ushort pid, int mi) =>
        !WindowsHid.Blocked(vid, pid) && vid == 0x054C && pid == 0x0DF2;

    public static bool Matches(Endpoint e) => Allowed(e.Vid, e.Pid, e.Interface) &&
        e is { Page: 1, Usage: 5, InputBytes: 64 or 78 };

    public static IReadOnlyList<Endpoint> Enumerate() => WindowsHid.Scan().Where(Matches).ToArray();
}
