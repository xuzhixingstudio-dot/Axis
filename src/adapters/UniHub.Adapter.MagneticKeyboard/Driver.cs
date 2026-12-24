using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.Adapter.MagneticKeyboard;

public sealed partial class Driver
{
    public Match Device { get; }
    public Access Access => Access.Read;
    private readonly Lock gate = new();
    private volatile bool released;
    public Access StaticBrightnessAccess => Device.Lighting == LightingOwner.WindowsDynamicLighting ? Access.Read : SettingsAccess;
    public Access StaticColorAccess => StaticBrightnessAccess;
    public Access ActuationAccess => SettingsAccess;
    public Access RapidSensitivityAccess => SettingsAccess;
    public Access FnModeAccess => SettingsAccess;
    private Access SettingsAccess => !released && deviceControl ? Access.ReadWrite : Access.Read;
    private readonly bool deviceControl;

    // Explicit detail request only. The host's profile poll stays a single GET.
    public FalchionStatus? ReadLive()
    {
        lock (gate)
            return !released && Device.Kind == DeviceKind.WiredKeyboard
                ? FalchionSession.WithDevice(session => session.Pull()) : null;
    }

    /// <summary>Read-only product colour code, or null when the keyboard does not answer.</summary>
    public int? ReadColorId()
    {
        lock (gate)
            return !released && Device.Kind == DeviceKind.WiredKeyboard
                ? FalchionSession.WithDevice(session => session.ReadColorId()) : null;
    }

    public static string? Colorway(int? colorId) => FalchionAppearance.Colorway(colorId);

    public static bool SupportsStaticBrightness(FalchionStatus? status) => status is
        { Count: 6, Connection: 0, SoftwareMode: false, DynamicLighting: false, Effect: 0,
          Static: { Analog: false, Speed: 30, Brightness: >= 0 and <= 100, Color: <= 0xFFFFFF } };

    // 51/5A replaces the entire global RT block. Only the empty, shared configuration
    // was reversible on Reference. Never clear a key list or enable a dormant setting.
    public static bool SupportsRapidSensitivity(FalchionStatus? status) => status is
        { Count: 6, Connection: 0, SoftwareMode: false, GlobalRapid: { Enabled: false, Independent: false,
          Continuous: false, KeyPages: 0, KeyCount: 0, PressMm: >= .01m and <= 2.50m } rapid }
        && rapid.PressMm == rapid.ReleaseMm && rapid.PressMm % .01m == 0;

    public FalchionResult SetStaticBrightness(FalchionStatus baseline, int target, bool confirmed) =>
        Change(baseline, FalchionControl.Brightness, target, confirmed);

    public FalchionResult SetStaticColor(FalchionStatus baseline, int rgb, bool confirmed) =>
        Change(baseline, FalchionControl.Color, rgb, confirmed);

    /// <summary>Target and result use hundredths of a millimetre, as in the hardware report.</summary>
    public FalchionResult SetActuation(FalchionStatus baseline, int hundredthsMm, bool confirmed) =>
        Change(baseline, FalchionControl.Actuation, hundredthsMm, confirmed);

    /// <summary>Shared preset only. Target and result use hundredths of a millimetre.</summary>
    public FalchionResult SetRapidSensitivity(FalchionStatus baseline, int hundredthsMm, bool confirmed) =>
        Change(baseline, FalchionControl.RapidSensitivity, hundredthsMm, confirmed);

    public FalchionResult SetFnMode(FalchionStatus baseline, bool enabled, bool confirmed) =>
        Change(baseline, FalchionControl.FnMode, enabled ? 1 : 0, confirmed);

    private FalchionResult Change(FalchionStatus baseline, FalchionControl control, int target, bool confirmed)
    {
        lock (gate)
        {
            var access = control is FalchionControl.Color or FalchionControl.Brightness ? StaticBrightnessAccess : SettingsAccess;
            if (access != Access.ReadWrite) return new(Outcome.Locked, target, null);
            if (FalchionSession.Preflight(baseline, control, target, confirmed) is { } refusal) return refusal;
            return FalchionSession.WithDevice(session => session.Change(baseline, control, target, confirmed))
                ?? new FalchionResult(Outcome.Disconnected, target, null);
        }
    }

    // WithDevice disposes the stream after every operation. Drain any in-flight verification
    // and prevent this instance from opening another handle until explicitly reconnected.
    public void Release() { lock (gate) released = true; }
    public void Reconnect() { lock (gate) released = false; }

    public Driver(HidDescriptor device, bool? windowsDynamicLighting = null)
    {
        Device = Probe.Identify(device, windowsDynamicLighting) ?? throw new NotSupportedException();
        deviceControl = Device.Kind == DeviceKind.WiredKeyboard && device is { Interface: 1, UsagePage: 0xFF00, Usage: 1 };
    }

    public ImmutableArray<Slot> Read(ReadOnlySpan<byte> snapshot)
    {
        if (Device.Kind != DeviceKind.WiredKeyboard)
            throw new InvalidOperationException("Omni LampArray 仅观测灯光协调状态。");
        var (profile, socd) = Codec.DecodeSnapshot(snapshot);
        var bindings = profile.Bindings.ToImmutableDictionary(b => new LayerKey(b.Layer, b.From), b => b.To);
        return [
            new(new RapidTrigger(profile.Trigger, socd, "板载 SOCD 仅允许预览关闭"), Access.Read, Tier: 2),
            new(new OnboardRemap(bindings, profile.LockWin), Access.Read, Tier: 2),
            new(new Rgb(profile.Colors, profile.Brightness, [.. profile.Colors.Values.Distinct()],
                Device.Coordination), Access.Read, Tier: 2)
        ];
    }
}
