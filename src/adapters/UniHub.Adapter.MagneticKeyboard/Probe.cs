namespace UniHub.Adapter.MagneticKeyboard;

public enum DeviceKind { WiredKeyboard, OmniLampArray }
public enum LightingOwner { Unknown, WindowsDynamicLighting, Unclaimed }

public readonly record struct HidDescriptor(ushort Vendor, ushort Product, byte Interface, ushort UsagePage, ushort Usage);

public sealed record Match(DeviceKind Kind, LightingOwner Lighting)
{
    public string Coordination => Lighting switch
    {
        LightingOwner.WindowsDynamicLighting => "Windows Dynamic Lighting 管理中，保持只读",
        LightingOwner.Unclaimed => "未发现 Windows Dynamic Lighting 占用，保持只读",
        _ => "Windows Dynamic Lighting 状态未知，保持只读"
    };
}

public static class Probe
{
    internal static bool Allowed(ushort vid, ushort pid, int mi) =>
        vid == 0x0B05 && (pid == 0x1C7D && mi is >= 0 and <= 3 || pid == 0x1ACE && mi is >= 0 and <= 4);

    public static (int Count, int Current)? ReadProfile() =>
        FalchionSession.WithDevice(session => session.ReadProfile());

    public static Endpoint[] Enumerate() => [.. WindowsHid.Scan()];
    public static bool ControlCandidate(Endpoint e) => e is
        { Vid: 0x0B05, Pid: 0x1C7D, Interface: 1, Page: 0xFF00, Usage: 1, InputBytes: 65, OutputBytes: 65, FeatureBytes: 0 };
    public static bool LampCandidate(Endpoint e) => e is
        { Vid: 0x0B05, Pid: 0x1ACE, Interface: 4, Page: 0x59, Usage: 1, FeatureBytes: 51 };

    // Input is a read-only enumeration snapshot supplied by the host. No device handle is acquired.
    public static Match? Identify(HidDescriptor device, bool? windowsDynamicLighting = null)
    {
        LightingOwner owner = windowsDynamicLighting switch
        {
            true => LightingOwner.WindowsDynamicLighting,
            false => LightingOwner.Unclaimed,
            null => LightingOwner.Unknown
        };
        return device switch
        {
            (0x0B05, 0x1C7D, _, _, _) => new(DeviceKind.WiredKeyboard, owner),
            (0x0B05, 0x1ACE, 4, 0x0059, 1) => new(DeviceKind.OmniLampArray, owner),
            _ => null
        };
    }
}
