using System.Collections.Immutable;

namespace UniHub.Shared;

public sealed record Metric(string Key, string Label, decimal Value, string Unit, int Decimals, string? Status = null);
public sealed record Telemetry(string Source, ImmutableArray<Metric> Metrics, long Samples = 0)
    : Capability(CapabilityId.Telemetry);
public sealed record FanPoint(int Celsius, int DutyPercent);
public sealed record FanChannel(string Name, string Source, int MinimumDuty, ImmutableArray<FanPoint> Curve)
{
    public int? Rpm { get; init; }
    public string? Motion { get; init; }
    public FanTiming? Timing { get; init; }
    public bool FollowsTemperature { get; init; }
    public int? TargetPercent { get; init; }
    public bool ZeroForbidden { get; init; }
}
public sealed record FanCurve(ImmutableArray<FanChannel> Channels, ImmutableArray<string> RequiredGates,
    string Damping, int VerifiedGates = 0) : Capability(CapabilityId.FanCurve)
{
    public ImmutableArray<string> TemperatureSources { get; init; } = [];
    public RangeSpec? TemperatureRange { get; init; }
    public int? TemperatureTarget { get; init; }
    public string? Warning { get; init; }
}
public sealed record GpuPowerLimit(int Watts, RangeSpec Range) : Capability(CapabilityId.GpuPowerLimit)
{
    public int? DefaultWatts { get; init; }
}
public enum Plan { Balanced, Performance, Saver }
public sealed record PowerPlan(Plan Mode, bool UsbSelectiveSuspend, string Guidance) : Capability(CapabilityId.PowerPlan)
{
    public bool UsbStatusKnown { get; init; } = true;
}
public sealed record SetPowerPlan(Plan Mode, bool UsbSelectiveSuspend) : Patch(CapabilityId.PowerPlan);
public sealed record PlatformNetwork(int PrimaryMbps, int SecondaryMbps, bool Wifi, bool Bluetooth,
    string WakeTarget, int WakeRequests = 0) : Capability(CapabilityId.PlatformNetwork)
{
    public ImmutableArray<Metric> Links { get; init; } = [];
}
public sealed record WakeTv() : Patch(CapabilityId.PlatformNetwork);

public sealed record Vcp(byte Code, string Label, int Value, RangeSpec Range, Access Access,
    Health Health = Health.Healthy, ImmutableArray<int> Options = default);
public sealed record DisplayDdc(ImmutableDictionary<byte, Vcp> Items) : Capability(CapabilityId.DisplayDdc)
{
    public ImmutableArray<string> Diagnostics { get; init; } = [];
    public ImmutableDictionary<byte, ImmutableDictionary<int, string>> Choices { get; init; } =
        ImmutableDictionary<byte, ImmutableDictionary<int, string>>.Empty;
    public bool SupportsSizePreview { get; init; }
    public int? ReadError { get; init; }
}
public enum DisplayGroup { Picture, Color, Gaming, Display }
public sealed record RefreshDisplayDdc(DisplayGroup? Group = null) : Patch(CapabilityId.DisplayDdc);
public sealed record SetVcp(byte Code, int Value) : Patch(CapabilityId.DisplayDdc);

public sealed record Screen(string Id, string Model, int Width, int Height, int Hz, bool HdrSupported)
{
    public bool Virtual { get; init; }
}
public sealed record ScreenState(bool Enabled, bool Hdr);
public sealed record Layout(string Primary, ImmutableDictionary<string, ScreenState> Screens);
public sealed record DisplayTopology(ImmutableArray<Screen> Outputs, Layout Layout) : Capability(CapabilityId.DisplayTopology);
public sealed record SetLayout(Layout Layout) : Patch(CapabilityId.DisplayTopology);
public sealed record SetHdr(string Output, bool Enabled) : Patch(CapabilityId.DisplayTopology);

public sealed record Endpoint(string Id, string Label, int Volume, bool Muted, int? SoftLimit = null)
{
    public string? DefaultSwitchRestriction { get; init; }
    public bool ReadbackFailed { get; init; }
    public bool Capture { get; init; }
    public string? LinkedDevice { get; init; }
    public bool PrivateHidWritable => false;
}
public sealed record AudioRouting(ImmutableDictionary<string, Endpoint> Endpoints, string DefaultEndpoint,
    bool PolicyConfigEnabled) : Capability(CapabilityId.AudioRouting)
{
    public string? CommunicationsEndpoint { get; init; }
}
public sealed record PatchEndpoint(string EndpointId, int? Volume = null, bool? Muted = null,
    bool MakeDefault = false, bool ConfirmLoud = false) : Patch(CapabilityId.AudioRouting)
{
    public bool Communications { get; init; }
}
