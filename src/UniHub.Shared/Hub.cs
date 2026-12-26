using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace UniHub.Shared;

public enum DeviceCategory { Pointer, Audio, Display, Gpu, System, Keyboard, Controller, Deck, Session }
public enum HandleState { Acquired, Released, Maintenance }
public enum Access { Read, ReadWrite }
public enum Health { Healthy, Degraded }
public enum CapabilityId
{
    Battery, Dpi, PollingRate, MouseSensor, PowerManagement, FirmwareHealth, DeclarativeControls,
    Anc, AudioBalance, Eq, DisplayDdc, Telemetry, FanCurve, GpuPowerLimit, PowerPlan, PlatformNetwork,
    Rgb, RapidTrigger, OnboardRemap, OnboardProfile, SwitchDebounce, AudioRouting, DisplayTopology,
    GamepadTuning, AdaptiveTrigger, DisplayNetworkControl, Sidetone, LowBattery, ReceiverIndicators, StaticBrightness, MagneticControls,
    KeyboardMatrix, PointerPro, AmbientSound, GameAudio, DeckControls, HidSummary, OnboardMacros
}

public abstract record Capability(CapabilityId Id);
public sealed record Slot(Capability Value, Access Access, Health Health = Health.Healthy, int Tier = 1);
public sealed record Device(string Id, string VendorKey, DeviceCategory Category, string Label, string Model,
    ImmutableDictionary<CapabilityId, Slot> Capabilities, bool Connected = true, HandleState Handle = HandleState.Acquired)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FriendlyName { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PhysicalGroupKey { get; init; }

    // Snapshot hints only. An HID inventory entry alone is not a live capability.
    // The command handler still checks each operation, range and confirmation.
    [JsonIgnore] public bool CanReadNow => Available && Capabilities.Values.Any(Usable);
    [JsonIgnore] public bool CanControlNow => Available &&
        Capabilities.Values.Any(slot => Usable(slot) && slot.Access == Access.ReadWrite);
    private bool Available => Connected && Handle == HandleState.Acquired && HeadsetConnected != false;
    private static bool Usable(Slot slot) => slot.Health == Health.Healthy && slot.Value is not HidSummary;

    public ImmutableArray<string> Details { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public OnboardMacroBank? OnboardMacroBank { get; init; }
    public string? RawModel { get; init; }
    // Connected describes receiver presence. A null radio state means no verified link reading.
    public bool? HeadsetConnected { get; init; }
    // Finish of the physical product, for its photograph only. See Colorways.Resolve for the order of evidence.
    public string? Colorway { get; init; }
    public string? ColorwaySource { get; init; }
    public string? DetectedColorway { get; init; }
    public ImmutableArray<ColorwayOption> AvailableColorways { get; init; } = [];
    public T? Find<T>() where T : Capability => Capabilities.Values.Select(s => s.Value).OfType<T>().SingleOrDefault();
}

public sealed record Scene(string Id, string Name, ImmutableArray<Write> Changes, bool Competitive = false);
public sealed record GameRule(string ProcessName, string SceneId);
public sealed record EditGameRule(string ProcessName, string? SceneId) : HubCommand;
public sealed record Conflict(string Process, string VendorKey, string Warning);
public sealed record ProtocolPackStatus(string Id, bool User, int Rules, int Matches);
public sealed record ProtocolOverview(ImmutableArray<ProtocolPackStatus> Packs, ImmutableArray<string> Rejected,
    int Exact, int Family, int Unknown, bool InventoryIncomplete)
{
    // Keep ignored local data outside the strict V1 deserialization constructor.
    [JsonIgnore] public ImmutableArray<IgnoredDevice> Ignored { get; init; }
    [JsonIgnore] public bool IgnoreListUnavailable { get; init; }
    [JsonIgnore] public ImmutableArray<UnmatchedDevice> Unmatched { get; init; }
}
public sealed record ReloadProtocolPacks : HubCommand;
public sealed record ExportHardwareReport : HubCommand;

public enum DaemonServiceState { Unknown, NotInstalled, Stopped, Running }

public sealed record LiveStatus(ImmutableArray<string> Unavailable)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public ImmutableArray<GameRule> Rules { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore]
    public string? RuleError { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HardwareOwnershipState? Ownership { get; init; }
    public ProtocolOverview? Protocols { get; init; }
    public bool? FullscreenGame { get; init; }
    public DateTimeOffset? StaleSince { get; init; }
    [JsonIgnore] public DaemonServiceState ServiceState { get; init; }
    public bool DaemonConnected { get; init; }
    public bool Unified { get; init; }
    public bool ReadOnly { get; init; }
    public ImmutableArray<string> Diagnostics { get; init; } = [];
    public bool DisplayRollbackFailed { get; init; }
}
public sealed record HubSnapshot(ImmutableDictionary<string, Device> Devices, ImmutableArray<Scene> Scenes,
    ImmutableArray<Conflict> Conflicts, string? ActiveScene, DateTimeOffset? DisplayConfirmationDeadline,
    bool Competitive, bool GlobalMaintenance, ImmutableHashSet<string> MaintenanceVendors)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableDictionary<string, ExperimentalDeviceState>? ExperimentalDevices { get; init; }
    public string? SizePreviewDevice { get; init; }
    public LiveStatus? Live { get; init; }
    public bool ThermalWatchdogActive => Live is null;
    public int TelemetryIntervalMs => Competitive ? 2500 : 1100;
}

public enum Outcome
{
    Applied, Invalid, NotFound, Locked, Disconnected, Unapproved, RateLimited, ReadbackMismatch,
    ConfirmationRequired, PolicyDisabled, Partial
}
public sealed record Reply(Outcome Outcome, HubSnapshot State, ImmutableArray<Write> Skipped)
{
    public string? Message { get; init; }
    [JsonIgnore] public ImmutableArray<string> AddedIgnoredIds { get; init; }
    [JsonIgnore] public HardwareReportDraft? Report { get; init; }
    public MemoryLights? Memory { get; init; }
    public bool Success => Outcome == Outcome.Applied;
}

public abstract record HubCommand;
public sealed record Write(string DeviceId, Patch Change) : HubCommand;
public abstract record Patch(CapabilityId Id);
public sealed record SetMaintenance(bool Enabled, string? VendorKey = null) : HubCommand;
public sealed record SetReleased(string DeviceId, bool Released) : HubCommand;
public sealed record SetCompetitive(bool Enabled) : HubCommand;
public sealed record SetPolicyConfig(bool Enabled) : HubCommand;
public sealed record ApplyScene(string SceneId) : HubCommand;
public sealed record RevertScene : HubCommand;
public sealed record RestoreBaseline : HubCommand;
public sealed record ResolveDisplay(bool Confirm) : HubCommand;

public interface IHubIpcClient
{
    ValueTask<HubSnapshot> PullAsync(CancellationToken cancellationToken = default);
    ValueTask<Reply> ExecuteAsync(HubCommand command, CancellationToken cancellationToken = default);
}
