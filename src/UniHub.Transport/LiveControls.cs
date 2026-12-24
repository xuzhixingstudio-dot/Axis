using UniHub.Shared;

namespace UniHub.Transport;

// The controlled host binds these explicitly. Read-only sources never supply command handlers.
public sealed record LiveControls(
    Func<AudioRouting> ReadAudio, Func<PatchEndpoint, Outcome> ApplyAudio,
    Func<string, DisplayDdc> ReadDdc, Func<string, SetVcp, (Outcome Result, DisplayDdc Actual)> ApplyVcp,
    IDisplayPreview Display,
    Func<(string Name, PowerPlan? Plan)> ReadPower, Action<Plan> SetPower,
    Func<PlatformNetwork> ReadNetwork, Action Wake)
{
    public Func<GameAudio>? ReadGameAudio { get; init; }
    public Func<Patch, Outcome>? ApplyGameAudio { get; init; }
    public Func<string, ISizePreview>? SizePreview { get; init; }
    public Action<bool>? SetAudioPolicy { get; init; }
    public Func<string, (Outcome Result, DisplayDdc Actual)>? RestoreRgbDefaults { get; init; }
    public Func<string, DisplayGroup?, DisplayDdc>? RefreshDdc { get; init; }
    public Func<string, byte, DisplayDdc>? RecheckDdc { get; init; }
    public IReadOnlyList<LivePeripheral> Peripherals { get; init; } = [];
}

// Bind only at composition time. A peripheral may extend an existing read-only device.
public sealed record LivePeripheral(string Id, string Vendor, Func<Device?, Device> Read,
    Func<Patch, Outcome> Apply, Action Release, Action Dispose)
{
    // Optional, trusted per-device handlers. The writer must return independent hardware readback.
    public Func<OnboardMacroBank>? PullMacros { get; init; }
    public Func<WriteMacroSlot, (Outcome Result, OnboardMacroBank? Actual)>? WriteMacroSlot { get; init; }
    public Func<ApplyKeyBatch, CancellationToken, Outcome>? ApplyKeys { get; init; }
    public Func<ConfigureScreen, Outcome>? Configure { get; init; }
    public Func<CapabilityId, bool>? Recheck { get; init; }
}

public interface IDisplayPreview : IDisposable
{
    DisplayTopology Read();
    DateTimeOffset? Deadline { get; }
    bool RollbackFailed { get; }
    void Preview(Layout layout);
    bool Confirm();
    void Rollback();
}

public interface ISizePreview : IDisposable
{
    DateTimeOffset? Deadline { get; }
    Exception? RollbackError { get; }
    void PreviewCentered(bool enabled);
    bool Confirm();
    void Rollback();
}
