using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.Adapter.PointerHid;

public enum ProtocolVerificationState
{
    LocalOnly, NeedsCapture, NotAdvertised, WebCodec, SynapseCapture, ReferenceRead, ReferenceRoundTrip
}

public enum ViperFeature
{
    Battery, Charging, MouseFirmware, ReceiverFirmware, ReceiverIdentity, WirelessLink, LinkQuality,
    DpiStages, Polling, Polling250, Rotation, SmartTracking, AsymmetricCutoff, DynamicSensitivity,
    FrameSync, SensitivityMatcher, Buttons, HyperShift, ProfileInventory, ProfileSwitch, Sleep,
    LowPowerThreshold, LowPowerRate, Indicators, SmartPolling, Pairing
}

public static class ViperSupport
{
    // Evidence for the protocol, not a write permission. Runtime access also requires a valid Pull.
    public static ProtocolVerificationState Evidence(ViperFeature feature) => feature switch
    {
        ViperFeature.Indicators => ProtocolVerificationState.ReferenceRoundTrip,
        ViperFeature.ReceiverFirmware or ViperFeature.ReceiverIdentity or ViperFeature.WirelessLink
            or ViperFeature.LinkQuality => ProtocolVerificationState.ReferenceRead,
        ViperFeature.Battery or ViperFeature.Charging or ViperFeature.MouseFirmware or ViperFeature.DpiStages
            or ViperFeature.Polling or ViperFeature.Sleep or ViperFeature.LowPowerThreshold or ViperFeature.Buttons
            or ViperFeature.ProfileInventory => ProtocolVerificationState.SynapseCapture,
        ViperFeature.Rotation or ViperFeature.DynamicSensitivity or ViperFeature.SmartTracking
            or ViperFeature.AsymmetricCutoff or ViperFeature.HyperShift => ProtocolVerificationState.WebCodec,
        ViperFeature.FrameSync or ViperFeature.LowPowerRate or ViperFeature.Pairing => ProtocolVerificationState.NeedsCapture,
        ViperFeature.ProfileSwitch or ViperFeature.Polling250 => ProtocolVerificationState.NotAdvertised,
        ViperFeature.SensitivityMatcher or ViperFeature.SmartPolling => ProtocolVerificationState.LocalOnly,
        _ => throw new ArgumentOutOfRangeException(nameof(feature))
    };
}

public enum ViperLink { Wired, Wireless }
public enum ConnectionQuality : byte { Red = 1, Orange, Yellow, Green }
public sealed record ReceiverStatus(Version? Firmware, bool? SerialAvailable, bool? Connected,
    ConnectionQuality? Quality, DongleIndicators? Indicators);
public readonly record struct MouseRotation(bool Enabled, int Degrees);
public readonly record struct Tracking(bool Enabled, bool Asymmetric, int Distance, int Lift, int Landing);
public enum SensitivityMode : byte { Classic, Natural, Jump, Custom }
public sealed record DynamicSensitivity(bool Enabled, SensitivityMode Mode, ImmutableArray<float> Samples);
public readonly record struct CurveNode(double Offset, double Speed);
public enum ViperButton : byte { Left = 1, Right, Middle, Back, Forward, WheelUp = 9, WheelDown, BottomDpi = 0x60 }
public enum ButtonLayer : byte { Standard, HyperShift }
public readonly record struct ButtonSlot(ViperButton Button, ButtonLayer Layer);
public enum BindingKind { Disabled, Mouse, Key, Media, DpiUp, DpiDown, DpiCycleUp, DpiCycleDown, DpiClutch, HyperShift }
public readonly record struct ButtonBinding(BindingKind Kind, int Code = 0, int Y = 0,
    KeyModifiers Modifiers = KeyModifiers.None);
public sealed record OnboardProfiles(int Maximum, ImmutableArray<byte> Ids, byte? Active);
public sealed record SynapseSettings(Version? Firmware, OnboardProfiles? Profiles, MouseRotation? Rotation,
    Tracking? Tracking, DynamicSensitivity? Sensitivity, ImmutableDictionary<ButtonSlot, ButtonBinding> Buttons);

public static class SensitivityMatcher
{
    // Same physical travel, same measurement units. Never silently clip an unreachable target.
    public static int Match(int currentDpi, decimal referenceTravel, decimal observedTravel)
        => UniHub.Shared.SensitivityMatch.Calculate(currentDpi, referenceTravel, observedTravel);
}
