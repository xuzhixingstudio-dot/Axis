using System.Runtime.Versioning;
using UniHub.Shared;
using UniHub.Transport;

namespace UniHub.Adapter.WindowsPlatform;

public sealed class Driver(Func<PlatformState> pull) : IReadOnlySource<PlatformNetwork>
{
    [SupportedOSPlatform("windows")]
    public Driver() : this(new Probe().Read) { }

    // Preserve custom schemes and the native GUID, which Shared.Plan cannot represent.
    public PlatformState Pull() => pull();
    public PlatformNetwork Read() => Codec.Network(Pull().Links);
}
