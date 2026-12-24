namespace UniHub.Adapter.PointerHid;

public static class Probe
{
    internal static bool Allowed(ushort vid, ushort pid, int mi) =>
        !WindowsHid.Blocked(vid, pid) && vid == 0x1532 && pid is 0x00E5 or 0x00E6 && mi is 3 or 4;

    public static bool Matches(Endpoint e) => Allowed(e.Vid, e.Pid, e.Interface) &&
        (e is { Interface: 3, Page: 0x000C, Usage: 1, InputBytes: 0, OutputBytes: 0, FeatureBytes: 91 } or
            { Interface: 4, Page: 0xFF13, Usage: 1, InputBytes: 62, OutputBytes: 62, FeatureBytes: 62 });

    public static IReadOnlyList<Endpoint> Enumerate() => WindowsHid.Scan().Where(Matches).ToArray();

    // A receiver alone doesn't say whether the mouse is awake, asleep or out of range.
    public static Presence Classify(IEnumerable<Endpoint> endpoints, WirelessState evidence = WirelessState.Unknown)
    {
        var devices = endpoints.Where(Matches).ToArray();
        bool receiver = devices.Any(e => e.Pid == 0x00E6);
        return new(receiver, devices.Any(e => e.Pid == 0x00E5), receiver ? evidence : WirelessState.Unknown);
    }
}

public enum WirelessState { Unknown, Awake, Sleeping }
public readonly record struct Presence(bool ReceiverOnline, bool WiredOnline, WirelessState Wireless);
