namespace UniHub.Shared;

// LampArray can report ownership, not physical colors. No synthetic RGB baseline.
public sealed record Lighting(string Bridge, string Status, bool CanRestore, bool CanRelease)
    : Capability(CapabilityId.Rgb)
{
    public Health BoardHealth { get; init; }
    public Health MemoryHealth { get; init; }
    public System.Collections.Immutable.ImmutableArray<LightEffect> SupportedEffects { get; init; } = [];
    public MemoryLights? Memory { get; init; }
    public bool CanTakeOver { get; init; }
    public string Zones { get; init; } = "";
    public bool SupportsEffects { get; init; }
    public bool EffectsWritable { get; init; }
}
public enum MemoryAction { Read, Retry, Static, Breathing, Rainbow, Off, Restore, ColorCycle }
public sealed record MemoryRequest(MemoryAction Action, uint Color = 0, byte? Speed = null, int? Dimm = null) : HubCommand;
public sealed record SetMemoryLight(MemoryAction Action, uint Color = 0, byte? Speed = null, int? Dimm = null) : Patch(CapabilityId.Rgb);
public sealed record MemoryLights(int Count, bool Writable, bool CanRestore, string Mode, uint? Color,
    string? Notice = null, bool Degraded = false, bool SupportsEffects = true)
{
    public System.Collections.Immutable.ImmutableArray<DimmLight> Modules { get; init; } = [];
}
public enum LightEffect { Static, Breathing, Rainbow }
public sealed record SetLightEffect(LightEffect Effect, uint Color, string? Zone = null) : Patch(CapabilityId.Rgb);
public sealed record TakeOverLighting(bool Confirmed = false) : HubCommand;
public sealed record StaticColor(uint Color) : Patch(CapabilityId.Rgb);
public sealed record RestoreLighting() : Patch(CapabilityId.Rgb);
public sealed record ReleaseLighting() : Patch(CapabilityId.Rgb);

public sealed record DisplayNetworkControl(string Status, bool NeedsPairing, int? Input)
    : Capability(CapabilityId.DisplayNetworkControl)
{
    public int? Volume { get; init; }
    public bool? Muted { get; init; }
    public System.Collections.Immutable.ImmutableArray<ScreenInput> Inputs { get; init; } = [];
    public string? Ip { get; init; }
    public int Port { get; init; } = 3001;
    public string? Mac { get; init; }
}
public sealed record ConfigureScreen(string Ip, int Port, string? Mac) : HubCommand;
public enum ScreenAction { Pair, Off, On, Standby, Hdmi, Wake, Volume, Mute, SwitchInput, Launch, Toast, Refresh }
public sealed record ControlScreen(ScreenAction Action, int? Input = null, string? Text = null) : Patch(CapabilityId.DisplayNetworkControl);
