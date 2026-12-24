using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.UI;

// Translate standard controls and use reported choices for the remaining display-specific modes.
internal static class DisplayMenu
{
    public const byte Preset = 0xE0, Size = 0xFF, Brightness = 0x10, Contrast = 0x12, Temperature = 0x14, Input = 0x60,
        RedGain = 0x16, GreenGain = 0x18, BlueGain = 0x1A, Power = 0xD6;

    static string[] Toggle => [Loc.DisplayConsoleOff.Text, Loc.DisplayMenuOn.Text];
    static Dictionary<byte, string[]> Words => new()
    {
        [(byte)DisplayTuning.LowLatency] = Toggle, [(byte)DisplayTuning.RefreshCounter] = Toggle, [(byte)DisplayTuning.ScreenSaver] = Toggle,
        [(byte)DisplayTuning.BrightnessStability] = [Loc.DisplayConsoleOff.Text, Loc.Medium.Text, Loc.High.Text], [(byte)DisplayTuning.AntiFlicker] = [Loc.DisplayConsoleOff.Text, Loc.Medium.Text, Loc.High.Text, Loc.VeryHigh.Text],
        [(byte)DisplayTuning.PixelShift] = [Loc.DisplayConsoleOff.Text, Loc.Low.Text, Loc.Medium.Text, Loc.High.Text], [(byte)DisplayTuning.Gamma] = ["1.8", "2.0", "2.2", "2.4", "2.6", Loc.SCurve.Text],
        [(byte)DisplayTuning.GameTimer] = [Loc.DisplayConsoleOff.Text, Loc.Value10Min.Text, Loc.Value20Min.Text, Loc.Value30Min.Text, Loc.Value40Min.Text, Loc.Value50Min.Text, Loc.Value60Min.Text],
        [(byte)DisplayTuning.Crosshair] = [Loc.DisplayConsoleOff.Text, Loc.GreenDot.Text, Loc.RedDot.Text, Loc.GreenCross.Text, Loc.RedCross.Text, Loc.GreenRing.Text, Loc.RedRing.Text, Loc.GreenSquare.Text, Loc.RedSquare.Text]
    };

    public static string Name(DisplayTuning field) => field switch
    {
        DisplayTuning.LowLatency => Loc.LowLatency.Text, DisplayTuning.BrightnessStability => Loc.StableBrightness.Text, DisplayTuning.AntiFlicker => Loc.VRRAntiFlicker.Text,
        DisplayTuning.Red => Loc.Red.Text, DisplayTuning.Yellow => Loc.Yellow.Text, DisplayTuning.Green => Loc.Green.Text, DisplayTuning.Cyan => Loc.Cyan.Text,
        DisplayTuning.Blue => Loc.Blue.Text, DisplayTuning.Magenta => Loc.Magenta.Text, DisplayTuning.Volume => Loc.MonitorVolume.Text, DisplayTuning.HeadphoneVolume => Loc.HeadphoneVolume.Text,
        DisplayTuning.Gamma => Loc.Gamma.Text, DisplayTuning.Saturation => Loc.Saturation.Text, DisplayTuning.Sharpness => Loc.Sharpness.Text, DisplayTuning.Hue => Loc.Hue.Text,
        DisplayTuning.BlackEqualizer => Loc.BlackEqualizer.Text, DisplayTuning.Crosshair => Loc.Crosshair.Text, DisplayTuning.GameTimer => Loc.GameTimer.Text,
        DisplayTuning.RefreshCounter => Loc.RefreshCounter.Text, DisplayTuning.ScreenSaver => Loc.ScreenSaver.Text, _ => Loc.PixelShift.Text
    };

    public static string Label(Vcp item) => item.Code switch
    {
        Preset => Loc.PicturePreset.Text, Input => Loc.DisplayConsoleInput.Text, Size => Loc.GamingSize.Text,
        Temperature => Loc.ColorTemp.Text, Power => Loc.Power.Text, Brightness => Loc.DisplayConsoleBrightness.Text,
        Contrast => Loc.Contrast.Text, RedGain => Loc.DataRedGain.Text, GreenGain => Loc.DataGreenGain.Text, BlueGain => Loc.DataBlueGain.Text,
        0xDC => Loc.Mode.Text, 0x51 => Loc.CenteredResolution.Text,
        var code when code >= (byte)DisplayTuning.Red && code <= (byte)DisplayTuning.Yellow => Loc.ColorSaturation.Format(Name((DisplayTuning)code)),
        var code when Enum.IsDefined((DisplayTuning)code) => Name((DisplayTuning)code),
        _ => Loc.Reported(item.Label)
    };

    public static string Value(DisplayDdc? display, byte code, int value)
    {
        var named = display?.Choices.GetValueOrDefault(code)?.GetValueOrDefault(value);
        if (Words.GetValueOrDefault(code)?.ElementAtOrDefault(value) is { } choice) return choice;
        if (code == Preset && Enum.IsDefined((PicturePreset)value)) return ConsoleLabels.Preset((PicturePreset)value);
        if (!string.IsNullOrWhiteSpace(named) && !int.TryParse(named, out _)) return Loc.DisplayOption(named);
        return (code, value) switch
        {
            (0x14, 4) => "5000K", (0x14, 5) => Loc.Value6500KWarm.Text, (0x14, 8) => Loc.Value9300KCool.Text, (0x14, 11) => Loc.Custom.Text, (0x14, 12) => Loc.Standard.Text,
            (0xDC, 0) => Loc.Standard.Text, (0xDC, 1) => Loc.Office.Text, (0xDC, 2) => Loc.Mixed.Text, (0xDC, 3) => Loc.Cinema.Text, (0xDC, 5) => Loc.Game.Text,
            (0x60, 15) => "DP 1",
            (0x60, 16) => "DP 2",
            (0x60, 17) => "HDMI 1",
            (0x60, 18) => "HDMI 2",
            (0xD6, 1) => Loc.On.Text,
            (0xD6, 4 or 5) => Loc.StudioStandby.Text,
            (Size, 0) => Loc.FullScreen.Text, (Size, 1) => Loc.Value245InCentered.Text, (Size, 2) => Loc.BottomAligned.Text,
            (0xDC or Input or Power or Temperature or Preset or Size, _) => Loc.UnknownMode.Text,
            _ when display?.Items.GetValueOrDefault(code) is { Options.IsDefaultOrEmpty: false } || Words.ContainsKey(code) => Loc.UnknownMode.Text,
            _ => value.ToString()
        };
    }

    /// <summary>Discrete choices for an item, in wire order. Empty when the item is a plain range.</summary>
    public static ImmutableArray<(int Value, string Label)> Options(DisplayDdc ddc, byte code)
    {
        if (!ddc.Items.TryGetValue(code, out var item)) return [];
        var named = ddc.Choices.GetValueOrDefault(code);
        var fallback = Words.GetValueOrDefault(code);
        string Label(int value) => Value(ddc, code, value);
        if (!item.Options.IsDefaultOrEmpty) return [.. item.Options.Order().Select(v => (v, Label(v)))];
        if (named != null) return [.. named.Keys.Order().Select(v => (v, Label(v)))];
        return fallback != null ? [.. Enumerable.Range((int)item.Range.Min, (int)(item.Range.Max - item.Range.Min) + 1).Select(v => (v, Label(v)))] : [];
    }

    /// <summary>Tuning fields and presets have typed commands. The remaining basic controls keep the plain VCP write.</summary>
    public static Patch Command(byte code, int value) =>
        code == Preset ? new SetDisplayPicturePreset((PicturePreset)value) :
        Enum.IsDefined((DisplayTuning)code) ? new SetDisplayTuning((DisplayTuning)code, value) : new SetVcp(code, value);
}
