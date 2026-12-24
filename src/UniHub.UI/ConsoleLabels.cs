using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.UI;

// Wording for the professional contracts. Pure text keyed by capability enums, never by product.
internal static class ConsoleLabels
{
    public static string Effect(KeyboardEffect e) => e switch
    {
        KeyboardEffect.Static => Loc.Static.Text, KeyboardEffect.Breathing => Loc.Breathing.Text, KeyboardEffect.ColorCycle => Loc.ColorCycle.Text,
        KeyboardEffect.Reactive => Loc.Reactive.Text, KeyboardEffect.Rainbow => Loc.Rainbow.Text, KeyboardEffect.Ripple => Loc.Ripple.Text,
        KeyboardEffect.StarryNight => Loc.StarrySky.Text, KeyboardEffect.Quicksand => Loc.Quicksand.Text, KeyboardEffect.Current => Loc.ConsoleLabelsCurrent.Text, _ => Loc.Raindrops.Text
    };

    /// <summary>Gear order used by the picker: the everyday ones first, in the order users know them.</summary>
    public static ImmutableArray<KeyboardEffect> Effects { get; } =
        [KeyboardEffect.Static, KeyboardEffect.Breathing, KeyboardEffect.ColorCycle, KeyboardEffect.Rainbow, KeyboardEffect.Reactive,
            KeyboardEffect.Ripple, KeyboardEffect.StarryNight, KeyboardEffect.Quicksand, KeyboardEffect.Current, KeyboardEffect.RainDrop];

    public static string Direction(byte code) => code switch
    {
        0 => Loc.Right.Text, 1 => Loc.DownRight.Text, 2 => Loc.Down.Text, 3 => Loc.DownLeft.Text, 4 => Loc.Left.Text, 5 => Loc.UpLeft.Text, 6 => Loc.Up.Text, 7 => Loc.UpRight.Text,
        8 or 10 or 11 => Loc.Outward.Text, >= 12 and <= 15 => Loc.Inward.Text, _ => Loc.Direction.Format(code)
    };

    public static string Gesture(Swipe s) => s switch { Swipe.Forward => Loc.SwipeForward.Text, Swipe.Backward => Loc.SwipeBack.Text, _ => Loc.DoubleTapCenter.Text };

    public static string Edit(MatrixEdit edit, KeyboardMatrix? matrix)
    {
        string Key(ushort id) => matrix?.Keys.FirstOrDefault(k => k.KeyId == id) is { } k ? KeyMatrix.Name(matrix, k) : Loc.Key.Format(id);
        string Target(ushort id) => matrix == null ? $"{id}" : KeyMatrix.TargetName(matrix, id);
        return edit switch
        {
            SetKeyActuation a => Loc.ActuationMm.Format(Key(a.KeyId), $"{a.Mm:F2}"),
            SetKeyDeadzone z => Loc.TopDeadZoneMmBottomMm.Format(Key(z.KeyId), $"{z.TopMm:F2}", $"{z.BottomMm:F2}"),
            SetKeyRapidTrigger r => Loc.RapidTrigger.Format(Key(r.KeyId), (r.Enabled ? Loc.OnPressMmReleaseMm.Format($"{r.PressMm:F2}", $"{r.ReleaseMm:F2}") : Loc.Off.Text)),
            SetKeyBinding b => Loc.ChangeBinding.Format(Key(b.KeyId), (b.Fn ? Loc.FnLayer.Text : Loc.BaseLayer.Text), Target(b.Target)),
            SetKeyboardEffect { AnalogLight: bool on } => Loc.AnalogLighting.Format((on ? Loc.On.Text : Loc.Off.Text)),
            SetKeyboardEffect e => Effect(e.Effect) + (e.Color is uint c ? Loc.Color.Format($"{c:X6}") : "") + (e.Brightness is byte b ? Loc.Brightness.Format(b) : "") +
                (e.Speed != null ? Loc.AdjustSpeed.Text : "") + (e.Direction is byte d ? "  " + Direction(d) : ""),
            SetTouchBar { Gesture: Swipe g, Target: ushort t } => Loc.TouchStrip.Format(Gesture(g), Target(t)),
            SetTouchBar { Enabled: bool on } t => Loc.TouchStripMode.Format(t.Mode + 1, (on ? Loc.Enable.Text : Loc.Disable.Text)),
            SetTouchBar t => Loc.SwitchTouchStripToMode.Format(t.Mode + 1),
            SetSideLever { Enabled: bool on } l => Loc.SideLeverMode.Format(l.Mode + 1, (on ? Loc.Enable.Text : Loc.Disable.Text)),
            SetSideLever l => Loc.SwitchSideLeverToMode.Format(l.Mode + 1),
            _ => Loc.OnboardKeyboardProfile.Text
        };
    }

    public static string Preset(PicturePreset p) => p switch
    {
        PicturePreset.Standard => Loc.Standard.Text, PicturePreset.FpsPro => "FPS Pro", PicturePreset.FpsProPlus => "FPS Pro+", PicturePreset.Cinema => Loc.Cinema.Text,
        PicturePreset.Game => Loc.Game.Text, PicturePreset.MobaRts => "MOBA/RTS", PicturePreset.Srgb => "sRGB", _ => Loc.Custom.Text
    };
    public static ImmutableArray<PicturePreset> Presets { get; } =
        [PicturePreset.Standard, PicturePreset.FpsPro, PicturePreset.FpsProPlus, PicturePreset.Cinema,
            PicturePreset.Game, PicturePreset.MobaRts, PicturePreset.Srgb, PicturePreset.Custom];

    public static string Eq(EqPreset p) => p switch
    { EqPreset.Flat => Loc.Flat.Text, EqPreset.Fps1 => "FPS-1", EqPreset.Fps2 => "FPS-2", EqPreset.BassBoost => Loc.BassBoost.Text, _ => Loc.Custom.Text };
    public static string Compression(CompressionLevel c) => c switch { CompressionLevel.Off => Loc.Off.Text, CompressionLevel.Low => Loc.Low.Text, _ => Loc.High.Text };
    public static string Frequency(decimal hz) => hz >= 1000 ? $"{hz / 1000:0.#}k" : $"{hz:0.#}";

    public static string Memory(MemoryAction a) => a switch
    {
        MemoryAction.Static => Loc.Static.Text, MemoryAction.Breathing => Loc.Breathing.Text, MemoryAction.Rainbow => Loc.Rainbow.Text, MemoryAction.ColorCycle => Loc.ColorCycle.Text,
        MemoryAction.Off => Loc.LightsOff.Text, MemoryAction.Restore => Loc.RestoreBaseline.Text, _ => Loc.ReadAgain.Text
    };

    public static string Deck(DeckOperation o) => o switch
    {
        DeckOperation.SwitchScene => Loc.SwitchScene.Text, DeckOperation.DarkRoom => Loc.Blackout.Text,
        DeckOperation.SwitchDefaultAudio => Loc.SwitchDefaultAudio.Text, _ => Loc.RestoreAutoCooling.Text
    };

    public static string Button(PointerButton b) => b switch
    {
        PointerButton.Left => Loc.LeftClick.Text, PointerButton.Right => Loc.RightClick.Text, PointerButton.Middle => Loc.WheelClick.Text, PointerButton.WheelUp => Loc.ScrollUp.Text,
        PointerButton.WheelDown => Loc.ScrollDown.Text, PointerButton.Forward => Loc.FrontSideButton.Text, PointerButton.Back => Loc.RearSideButton.Text, _ => Loc.BottomDPIButton.Text
    };
    public static ImmutableArray<PointerButton> Buttons { get; } =
        [PointerButton.Left, PointerButton.Right, PointerButton.Middle, PointerButton.WheelUp, PointerButton.WheelDown,
            PointerButton.Forward, PointerButton.Back, PointerButton.BottomDpi];

    public static string Action(ButtonAction a) => a switch
    {
        ButtonAction.Disabled => Loc.Disabled.Text, ButtonAction.Mouse => Loc.MouseButton.Text, ButtonAction.Key => Loc.KeyboardKey.Text, ButtonAction.Media => Loc.MediaControls.Text,
        ButtonAction.DpiUp => Loc.DPIUp.Text, ButtonAction.DpiDown => Loc.DPIDown.Text, ButtonAction.DpiCycleUp => Loc.CycleDPIUp.Text,
        ButtonAction.DpiCycleDown => Loc.CycleDPIDown.Text, ButtonAction.DpiClutch => Loc.DPIClutch.Text, _ => Loc.HyperShiftKey.Text
    };

    // The evidence string names how far a protocol has been proven, not whether a write is allowed.
    public static (string Text, bool Usable) Evidence(string? state) => state switch
    {
        null => (Loc.NoEvidence.Text, false),
        "NeedsCapture" => (Loc.PendingProtocolCapture.Text, false),
        "NotAdvertised" => (Loc.SupportNotReported.Text, false),
        "LocalOnly" => (Loc.LocalCalculationOnly.Text, true),
        "WebCodec" => (Loc.ProtocolParsedVerifyTheFirstWrite.Text, true),
        "Mock" => (Loc.SimulatedData.Text, true),
        _ when state.EndsWith("RoundTrip", StringComparison.Ordinal) => (Loc.HardwareWriteVerified.Text, true),
        _ when state.EndsWith("Read", StringComparison.Ordinal) => (Loc.HardwareReadVerified.Text, true),
        _ => (Loc.ProtocolCaptured.Text, true)
    };

    public static string Quality(string? quality) => quality switch
    { "Green" => Loc.Excellent.Text, "Yellow" => Loc.Good.Text, "Orange" => Loc.Fair.Text, "Red" => Loc.Weak.Text, null => Loc.Pending.Text, _ => quality };

    public static string TvState(string status)
    {
        var head = status.Split('·', 2, StringSplitOptions.TrimEntries)[0];
        var state = head switch
        {
            "Active" => Loc.TvOnline.Text, "Screen Off" or "Off" => Loc.ScreenOff.Text, "Standby" or "Active Standby" or "Suspend" => Loc.Standby.Text, "Power Off" => Loc.PoweredOff.Text, _ => head
        };
        return status.Contains('·') ? state + "  ·  " + status.Split('·', 2, StringSplitOptions.TrimEntries)[1] : state;
    }

    // Deck connection text can carry the outcome of the last key press.
    public static string DeckState(string connection) => connection.Split('·', StringSplitOptions.TrimEntries) switch
    {
        ["SharedRead"] => Loc.ListeningForKeys.Text, ["SharedRead", var key, var outcome] => Loc.ConsoleLabelsKey.Format(key) + (outcome == "Applied" ? Loc.Executed.Text : Loc.NotExecuted.Text),
        ["VendorActive"] => Loc.CloseTheVendorAppAndBindAgain.Text,
        [var other] when other.All(char.IsAsciiLetter) => Loc.InterfaceBusyBindAgain.Text, _ => connection
    };

    /// <summary>Requested and stored value after a write that did not stick, in the same words. Null when there is nothing exact to say.</summary>
    public static (string? Target, string? Actual) Readback(Device? d, Patch change)
    {
        (string, string?) Vcp(byte code, int target)
        {
            var display = d?.Find<DisplayDdc>();
            return (DisplayMenu.Value(display, code, target), display?.Items.GetValueOrDefault(code) is { } item ? DisplayMenu.Value(display, code, item.Value) : null);
        }
        MatrixKey? Key(ushort id) => d?.Find<KeyboardMatrix>()?.Keys.FirstOrDefault(k => k.KeyId == id);
        static string Angle(SensorRotation r) => r.Enabled ? $"{r.Degrees}°" : Loc.Off.Text;
        static string Tracking(SensorTracking t) => !t.Enabled ? Loc.Off.Text :
            t.Asymmetric ? $"{t.Lift} / {t.Landing}" : $"{t.Distance}";
        static string Sensitivity(SensitivityCurve c) => !c.Enabled ? Loc.Off.Text : c.Mode switch
        {
            SensitivityStyle.Classic => Loc.LinearBoost.Text, SensitivityStyle.Natural => Loc.Smooth.Text,
            SensitivityStyle.Jump => Loc.StepBoost.Text, _ => Loc.Custom.Text
        };
        if (change is ApplyKeyBatch batch)
        {
            foreach (var edit in batch.Edits)
            {
                var (target, actual) = Readback(d, edit);
                if (target != actual) return (Edit(edit, d?.Find<KeyboardMatrix>()), actual ?? Loc.Unknown.Text);
            }
            // A missing acknowledgement can leave every visible value matching.
            return (Loc.Keys.Format(batch.Edits.Length), Loc.VerifyReadback.Text);
        }
        var pro = d?.Find<PointerPro>();
        return change switch
        {
            SetPointerRotation r => (Angle(r.Value), pro?.Rotation is { } angle ? Angle(angle) : Loc.Unknown.Text),
            SetPointerTracking t => (Tracking(t.Value), pro?.Tracking is { } tracking ? Tracking(tracking) : Loc.Unknown.Text),
            SetPointerSensitivity s => (Sensitivity(s.Value), pro?.Sensitivity is { } curve ? Sensitivity(curve) : Loc.Unknown.Text),
            SetPointerButton b => (PointerTuning.Describe(b.Value), PointerTuning.Describe(UiPolicy.Binding(pro, b.Value.Button, b.Value.Shift))),
            SetVcp v => Vcp(v.Code, v.Value),
            SetDisplayTuning t => Vcp((byte)t.Field, t.Value),
            SetDisplayPicturePreset p => Vcp(DisplayMenu.Preset, (int)p.Preset),
            SetStaticBrightness b => ($"{b.Percent}%", d?.Find<StaticBrightness>() is { } body ? $"{body.Percent}%" : null),
            SetOnboard { Field: OnboardField.Color } c => ($"#{c.Value:X6}", d?.Find<StaticBrightness>()?.Color is uint rgb ? $"#{rgb:X6}" : null),
            SetPollingRate r => ($"{r.Hz} Hz", d?.Find<PollingRate>() is { } rate ? $"{rate.Hz} Hz" : null),
            SetDpiAxes a => ($"{a.X} × {a.Y} DPI", d?.Find<Dpi>() is { } dpi && a.Index < dpi.Stages.Length ? $"{dpi.Stages[a.Index]} × {dpi.Y(a.Index)} DPI" : null),
            SetDpi a => ($"{a.Stages[a.ActiveIndex]} DPI", d?.Find<Dpi>() is { } dpi ? $"{dpi.Stages[dpi.ActiveIndex]} DPI" : null),
            SetSidetone s => ($"{s.Level}", d?.Find<Sidetone>()?.Level.ToString()),
            SetBalance b => ($"{100 - b.GameChat} / {b.GameChat}", d?.Find<AudioBalance>() is { } mix ? $"{100 - mix.GameChat} / {mix.GameChat}" : null),
            SetAmbientSound a => ($"{a.Level}", d?.Find<AmbientSound>()?.Level.ToString()),
            SetPowerLimit w => ($"{w.Watts} W", d?.Find<GpuPowerLimit>() is { } wall ? $"{wall.Watts} W" : null),
            SetDuty f => ($"{f.Percent}%", d?.Find<FanCurve>()?.Channels.ElementAtOrDefault(f.Index) is { } fan ? fan.TargetPercent is int duty ? $"{duty}%" : Loc.Auto.Text : null),
            SetKeyActuation k => ($"{k.Mm:F2} mm", Key(k.KeyId) is { } key ? $"{key.ActuationMm:F2} mm" : null),
            SetKeyDeadzone k => ($"{k.TopMm:F2} / {k.BottomMm:F2} mm",
                Key(k.KeyId) is { } key ? $"{key.TopDeadzoneMm:F2} / {key.BottomDeadzoneMm:F2} mm" : null),
            SetKeyRapidTrigger k => (Edit(k, d?.Find<KeyboardMatrix>()), Key(k.KeyId) is { } key
                ? Edit(new SetKeyRapidTrigger(k.KeyId, key.RapidEnabled, key.ContinuousRt, key.Independent,
                    key.RapidPressMm, key.RapidReleaseMm), d?.Find<KeyboardMatrix>()) : null),
            PatchEndpoint { Volume: int level } e => ($"{level}%", d?.Find<AudioRouting>()?.Endpoints.GetValueOrDefault(e.EndpointId) is { } port ? $"{port.Volume}%" : null),
            _ => (null, null)
        };
    }
}
