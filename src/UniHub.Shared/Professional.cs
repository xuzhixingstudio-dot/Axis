using System.Collections.Immutable;

namespace UniHub.Shared;

public sealed record MatrixKey(ushort KeyId, string Label, int Row, int Column, decimal WidthUnits,
    decimal ActuationMm, decimal TopDeadzoneMm, decimal BottomDeadzoneMm, decimal RapidPressMm,
    decimal RapidReleaseMm, bool RapidEnabled, bool ContinuousRt, ushort? NormalKey, ushort? FnKey,
    bool FnAssignable, decimal XUnits, bool Independent);
public enum KeyboardEffect { Static, Breathing, ColorCycle, Reactive, Rainbow, Ripple, StarryNight, Quicksand, Current, RainDrop }
public sealed record EffectBank(KeyboardEffect Effect, byte Speed, byte Direction, bool? AnalogLight,
    uint? Color, byte Brightness, ImmutableArray<byte> Speeds);
public enum Swipe { Forward, Backward, DoubleTap }
public sealed record TouchBar(int Mode, int EnabledMask, ImmutableDictionary<Swipe, int> SwipeBindings);
public sealed record SideLever(int Mode, int EnabledMask);
public sealed record KeyboardMatrix(ImmutableArray<MatrixKey> Keys, KeyboardEffect CurrentEffect,
    ImmutableArray<EffectBank> Effects, TouchBar TouchBar, SideLever SideLever, int Profile)
    : Capability(CapabilityId.KeyboardMatrix)
{
    public decimal? GlobalTopMm { get; init; }
    public decimal? GlobalBottomMm { get; init; }
    public bool? DynamicLighting { get; init; }
    public bool? SpeedTap { get; init; }
}
public sealed record SetGlobalDeadzone(decimal TopMm, decimal BottomMm, bool Confirmed = false) : MatrixEdit(Confirmed);
public sealed record DeviceDynamicLighting(bool Enabled, bool Confirmed = false) : MatrixEdit(Confirmed);
public sealed record DisableSpeedTap(bool Confirmed = false) : MatrixEdit(Confirmed);
public abstract record MatrixEdit(bool Confirmed) : Patch(CapabilityId.KeyboardMatrix);
public sealed record ApplyKeyBatch(int Profile, ImmutableArray<MatrixEdit> Edits) : Patch(CapabilityId.KeyboardMatrix);
public sealed record RefreshKeyboardMatrix() : Patch(CapabilityId.KeyboardMatrix);
public sealed record SetKeyActuation(ushort KeyId, decimal Mm, bool Confirmed = false) : MatrixEdit(Confirmed);
public sealed record SetKeyDeadzone(ushort KeyId, decimal TopMm, decimal BottomMm, bool Confirmed = false) : MatrixEdit(Confirmed)
{
    public static decimal Step(decimal mm) => decimal.Round(mm, 1, MidpointRounding.AwayFromZero);
}
public sealed record SetKeyRapidTrigger(ushort KeyId, bool Enabled, bool Continuous, bool Independent,
    decimal PressMm, decimal ReleaseMm, bool Confirmed = false) : MatrixEdit(Confirmed);
public sealed record SetKeyBinding(ushort KeyId, bool Fn, ushort Target, bool Confirmed = false) : MatrixEdit(Confirmed);
public sealed record SetKeyboardEffect(KeyboardEffect Effect, byte? Speed = null, byte? Direction = null,
    uint? Color = null, byte? Brightness = null, bool? AnalogLight = null, bool Confirmed = false) : MatrixEdit(Confirmed);
// Each command changes a single panel setting. Enabled=null selects a mode.
public sealed record SetTouchBar(byte Mode, bool? Enabled = null, Swipe? Gesture = null, ushort? Target = null,
    bool Confirmed = false) : MatrixEdit(Confirmed);
public sealed record SetSideLever(byte Mode, bool? Enabled = null, bool Confirmed = false) : MatrixEdit(Confirmed);

public enum PicturePreset { Standard, FpsPro, Cinema, Game, MobaRts = 5, FpsProPlus = 8, Srgb = 10, Custom }
public enum DisplayTuning : byte
{
    LowLatency = 0x4D, BrightnessStability, AntiFlicker,
    Red = 0x59, Magenta, Green, Cyan, Blue, Yellow, Volume = 0x62, HeadphoneVolume = 0x64,
    Gamma = 0x72, Saturation = 0x8A, Sharpness = 0x8C, Hue = 0x90, BlackEqualizer = 0x92,
    Crosshair = 0xE2, GameTimer, RefreshCounter, ScreenSaver = 0xFB, PixelShift = 0xFD
}
public sealed record SetDisplayPicturePreset(PicturePreset Preset) : Patch(CapabilityId.DisplayDdc);
public sealed record SetDisplayTuning(DisplayTuning Field, int Value) : Patch(CapabilityId.DisplayDdc);
public sealed record SetDisplaySizeMode(bool Centered) : Patch(CapabilityId.DisplayDdc);
public sealed record ConfirmDisplaySizeMode : HubCommand;
public sealed record RevertDisplaySizeMode : HubCommand;

public enum PointerButton : byte { Left = 1, Right, Middle, Back, Forward, WheelUp = 9, WheelDown, BottomDpi = 96 }
public enum ButtonAction { Disabled, Mouse, Key, Media, DpiUp, DpiDown, DpiCycleUp, DpiCycleDown, DpiClutch, HyperShift }
public enum SensitivityStyle { Classic, Natural, Jump, Custom }
[Flags]
public enum KeyModifiers : byte
{
    None = 0,
    LeftCtrl = 0x01, LeftShift = 0x02, LeftAlt = 0x04, LeftWin = 0x08,
    RightCtrl = 0x10, RightShift = 0x20, RightAlt = 0x40, RightWin = 0x80
}
public sealed record PointerBinding(PointerButton Button, bool Shift, ButtonAction Action, int Code = 0, int Y = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    KeyModifiers Modifiers = KeyModifiers.None)
{
    // Keyboard usages 1–3 report errors, never assign them as physical keys.
    public bool ValidKeyFields() => Action == ButtonAction.Key
        ? Code is >= 4 and <= byte.MaxValue && Y == 0 : Modifiers == KeyModifiers.None;

    public bool RemovesLastClick(PointerPro pro) => !Shift && !(Action == ButtonAction.Mouse && Code == 1) &&
        pro.Buttons.Any(b => b.Button == Button && !b.Shift && b.Action == ButtonAction.Mouse && b.Code == 1) &&
        !pro.Buttons.Any(b => b.Button != Button && !b.Shift && b.Action == ButtonAction.Mouse && b.Code == 1);
}
public sealed record SensorRotation(bool Enabled, int Degrees);
public sealed record SensorTracking(bool Enabled, bool Asymmetric, int Distance, int Lift, int Landing);
public readonly record struct SensitivityNode(double Offset, double Speed);
public sealed record SensitivityCurve(bool Enabled, SensitivityStyle Mode, ImmutableArray<float> Samples)
{
    public ImmutableArray<SensitivityNode> Nodes { get; init; } = [];
}
public sealed record PollingSettings(bool Enabled, int DesktopHz, int GameHz);
public sealed record PointerPro(string? ReceiverFirmware, bool? WirelessConnected, string? Quality,
    SensorRotation? Rotation, SensorTracking? Tracking, SensitivityCurve? Sensitivity,
    ImmutableArray<PointerBinding> Buttons, PollingSettings Polling, ImmutableDictionary<string,string> Evidence,
    bool Editable, string? Warning = null) : Capability(CapabilityId.PointerPro)
{
    public bool ReceiverOnline { get; init; }
    public bool MouseSleeping { get; init; }
}
public static class SensitivityMatch
{
    // Same physical travel, same measurement units. Never silently clip an unreachable target.
    public static int Calculate(int currentDpi, decimal referenceTravel, decimal observedTravel)
    {
        if (currentDpi is < 100 or > 50000 || referenceTravel <= 0 || observedTravel <= 0)
            throw new ArgumentOutOfRangeException(nameof(currentDpi));
        decimal dpi = decimal.Round(currentDpi * (referenceTravel / observedTravel), 0, MidpointRounding.AwayFromZero);
        return dpi is >= 100 and <= 50000 ? (int)dpi : throw new ArgumentOutOfRangeException(nameof(referenceTravel));
    }
}
public sealed record RefreshPointerPro() : Patch(CapabilityId.PointerPro);
public sealed record SetPointerRotation(SensorRotation Value) : Patch(CapabilityId.PointerPro);
public sealed record SetPointerTracking(SensorTracking Value) : Patch(CapabilityId.PointerPro);
public sealed record SetPointerSensitivity(SensitivityCurve Value) : Patch(CapabilityId.PointerPro);
public sealed record SetPointerButton(PointerBinding Value) : Patch(CapabilityId.PointerPro);
public sealed record SetSmartPolling(PollingSettings Value) : Patch(CapabilityId.PointerPro);
public sealed record SelectDpiStage(int Index) : Patch(CapabilityId.Dpi);

public sealed record AmbientSound(int Level, bool VoiceFocus) : Capability(CapabilityId.AmbientSound);
public sealed record SetAmbientSound(int Level, bool VoiceFocus) : Patch(CapabilityId.AmbientSound);
public enum EqPreset { Flat, Fps1, Fps2, BassBoost, Custom }
public enum CompressionLevel { Off, Low, High }
public sealed record EqProfile(string Name, EqPreset Preset, ImmutableArray<int> Gains,
    CompressionLevel Compression = CompressionLevel.Off, bool Surround = false);
public sealed record GameProfile(string ProcessName, PicturePreset? Picture, AncMode? Anc, int? GameChat, EqProfile? Profile);
public sealed record GameAudio(string? MicrophoneId, int? Gain, bool? Muted, bool? StreamApo, bool? EndpointApo,
    string? SpatialFormat, ImmutableArray<decimal> Frequencies, ImmutableArray<EqProfile> Presets,
    EqProfile Selected, ImmutableArray<GameProfile> Rules, string? ExportJson = null)
    : Capability(CapabilityId.GameAudio);
public sealed record SetInzoneMicrophone(string EndpointId, int? Gain, bool? Muted) : Patch(CapabilityId.GameAudio);
public sealed record SetEqProfile(EqProfile Profile) : Patch(CapabilityId.GameAudio);
public sealed record ExportEqProfile() : Patch(CapabilityId.GameAudio);
public sealed record ImportEqProfile(string Json) : Patch(CapabilityId.GameAudio);
public sealed record SaveInzoneGameRule(GameProfile Rule, bool Remove = false) : Patch(CapabilityId.GameAudio);

public sealed record HidCollection(int Interface, ushort Page, ushort Usage, int InputBytes, int OutputBytes, int FeatureBytes);
public sealed record HidSummary(ImmutableArray<HidCollection> Collections) : Capability(CapabilityId.HidSummary);
public enum DeckOperation { SwitchScene, DarkRoom, SwitchDefaultAudio, RestoreAutoCooling }
public sealed record DeckBinding(byte Index, DeckOperation Operation, string? Target = null);
public sealed record DeckControls(string Connection, ImmutableArray<DeckBinding> Bindings, int KeyCount)
    : Capability(CapabilityId.DeckControls);
public sealed record SetDeckBinding(DeckBinding Binding, bool Remove = false) : Patch(CapabilityId.DeckControls);
public sealed record ScreenInput(string Id, string Label, string? AppId);
public sealed record DimmLight(int Dimm, string Mode, uint? Color, byte Speed);
