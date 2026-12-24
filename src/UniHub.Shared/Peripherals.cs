using System.Collections.Immutable;

namespace UniHub.Shared;

public readonly record struct RangeSpec(decimal Min, decimal Max, decimal Step)
{
    public bool Contains(decimal value) =>
        Step > 0 && value >= Min && value <= Max && (value - Min) % Step == 0;
}

public sealed record Battery(int Percent, bool Charging) : Capability(CapabilityId.Battery);
public sealed record FirmwareHealth(string Version, string Status) : Capability(CapabilityId.FirmwareHealth);
public sealed record Dpi(ImmutableArray<int> Stages, int ActiveIndex, RangeSpec Range) : Capability(CapabilityId.Dpi)
{
    public ImmutableArray<int> YStages { get; init; } = [];
    public int Y(int index) => YStages.IsEmpty ? Stages[index] : YStages[index];
}
public sealed record SetDpi(ImmutableArray<int> Stages, int ActiveIndex) : Patch(CapabilityId.Dpi);
public sealed record PollingRate(int Hz, ImmutableArray<int> Options, string Link) : Capability(CapabilityId.PollingRate);
public sealed record SetPollingRate(int Hz) : Patch(CapabilityId.PollingRate);
public sealed record SensorSettings(int LodMm, bool MotionSync, bool AngleSnap, decimal RotationDeg, bool DynamicSensitivity);
public sealed record MouseSensor(SensorSettings Settings) : Capability(CapabilityId.MouseSensor);
public sealed record SetSensor(SensorSettings Settings) : Patch(CapabilityId.MouseSensor);
public sealed record PowerManagement(int SleepMinutes, int LowPowerPercent) : Capability(CapabilityId.PowerManagement);
public sealed record SetPowerManagement(int SleepMinutes, int LowPowerPercent) : Patch(CapabilityId.PowerManagement);

public enum AncMode { Off, Ambient, NoiseCancel }
public sealed record Anc(AncMode Mode) : Capability(CapabilityId.Anc);
public sealed record SetAnc(AncMode Mode) : Patch(CapabilityId.Anc);
public sealed record AudioBalance(int GameChat, int Step = 1) : Capability(CapabilityId.AudioBalance);
public sealed record SetBalance(int GameChat) : Patch(CapabilityId.AudioBalance);
public sealed record EqBand(int Hz, decimal GainDb, decimal Q);
public sealed record Eq(ImmutableArray<EqBand> Bands, ImmutableDictionary<string, ImmutableArray<EqBand>> Presets)
    : Capability(CapabilityId.Eq);
public sealed record SetEq(ImmutableArray<EqBand> Bands) : Patch(CapabilityId.Eq);

public sealed record GamepadTuning(int LeftDeadZone, int RightDeadZone, int Vibration) : Capability(CapabilityId.GamepadTuning);
public sealed record SetGamepad(int LeftDeadZone, int RightDeadZone, int Vibration) : Patch(CapabilityId.GamepadTuning);
public enum TriggerMode { Off, Light, Firm }
public sealed record AdaptiveTrigger(TriggerMode Left, TriggerMode Right) : Capability(CapabilityId.AdaptiveTrigger);
public sealed record SetTriggers(TriggerMode Left, TriggerMode Right) : Patch(CapabilityId.AdaptiveTrigger);
