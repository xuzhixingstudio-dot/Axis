namespace UniHub.Shared;

public sealed record Sidetone(int Level) : Capability(CapabilityId.Sidetone);
public sealed record SetSidetone(int Level) : Patch(CapabilityId.Sidetone);
public sealed record PointerPower(int? SleepMinutes, int? Threshold) : Capability(CapabilityId.PowerManagement);
public sealed record AutoPowerOff(int Minutes) : Capability(CapabilityId.PowerManagement);
public sealed record SetAutoPowerOff(int Minutes) : Patch(CapabilityId.PowerManagement);
public sealed record SetDpiAxes(int Index, int X, int Y) : Patch(CapabilityId.Dpi);
public sealed record LowBattery(int Percent) : Capability(CapabilityId.LowBattery);
public sealed record SetLowBattery(int Percent) : Patch(CapabilityId.LowBattery);
public enum IndicatorMode { Off, Battery, Connection, Polling, Stage }
public sealed record ReceiverIndicators(IndicatorMode Left, IndicatorMode Middle, IndicatorMode Right)
    : Capability(CapabilityId.ReceiverIndicators);
public sealed record SetIndicators(IndicatorMode Left, IndicatorMode Middle, IndicatorMode Right)
    : Patch(CapabilityId.ReceiverIndicators)
{
    public bool Confirmed { get; init; }
}
public sealed record RestoreRgbGains() : Patch(CapabilityId.DisplayDdc);
public sealed record SetSleep(int Minutes) : Patch(CapabilityId.PowerManagement);
public sealed record SelectStage(int Index) : Patch(CapabilityId.Dpi);
public sealed record ProfileSlot(int Current, int Count) : Capability(CapabilityId.OnboardProfile)
{
    public bool? FnMode { get; init; }
    public string? BodyLighting { get; init; }
    public string Label => $"板载配置 {Current} / {Count}";
}

public sealed record RetryRead(string DeviceId, CapabilityId Capability, byte? Code = null) : HubCommand;
public sealed record SetPowerLimit(int Watts) : Patch(CapabilityId.GpuPowerLimit);
public sealed record SetDuty(int Index, int Percent, bool PumpConfirmed = false) : Patch(CapabilityId.FanCurve);
public sealed record FanTiming(int StepUpMs = 0, int StepDownMs = 8000, int RiseC = 1, int FallC = 3)
{
    public bool Valid => StepUpMs is >= 0 and <= 2000 && StepDownMs is >= 0 and <= 30000 &&
        RiseC is >= 1 and <= 5 && FallC is >= 1 and <= 10;
}
public sealed record SetTemperatureTarget(int Celsius) : Patch(CapabilityId.FanCurve);
public sealed record FollowTemperature(int Index, string Source = "GPU", bool PumpConfirmed = false) : Patch(CapabilityId.FanCurve)
{
    public FanTiming? Timing { get; init; }
    public System.Collections.Immutable.ImmutableArray<FanPoint>? Points { get; init; }
    public System.Collections.Immutable.ImmutableArray<FanPoint> Nodes => Points ?? [new(35, 30), new(65, 65), new(80, 100)];

    public bool ValidFor(int minimum)
    {
        var points = Nodes;
        if (Timing?.Valid == false || points.IsDefault || points.Length is < 3 or > 4) return false;
        FanPoint? previous = null;
        foreach (var point in points)
        {
            if (point == null || point.Celsius is < 0 or > 110 || point.DutyPercent < minimum ||
                point.DutyPercent > 100 || point.Celsius <= previous?.Celsius || point.DutyPercent < previous?.DutyPercent)
                return false;
            previous = point;
        }
        return true;
    }
}
public sealed record RestoreAuto(int? Index = null) : Patch(CapabilityId.FanCurve);
public sealed record ThermalRequest(Guid Owner, Write? Operation) : HubCommand;
