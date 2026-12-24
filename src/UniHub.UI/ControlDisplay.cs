namespace UniHub.UI;

internal static class ControlDisplay
{
    internal static double Opacity(bool enabled) => enabled ? 1 : 0.45;
    internal static string FanLabel(string name) => $"{name} ·";

    // Three heights for every button. Tiles, key caps and device chips are not buttons in this sense.
    internal const double Small = 28, Regular = 34, Large = 40;
    internal static double Height(double asked) => asked <= 31 ? Small : asked <= 36 ? Regular : Large;

    internal static bool StartsSliderDrag(bool left, bool right, bool middle) => left && !right && !middle;

    /// <summary>Side padding by height. A capsule loses about a third of its radius to the curve, so the text keeps the same optical margin in all three.</summary>
    internal static double Padding(double height) => height <= Small ? 12 : height <= Regular ? 15 : 18;
    /// <summary>Label size by height.</summary>
    internal static double Label(double height) => height >= Large ? 14 : 13;

    // Large readings use the display cut of the interface face, tightened the larger they get. Everything below stays tabular mono.
    internal const double DisplayFrom = 28;
    internal static bool IsDisplay(double size) => size >= DisplayFrom;
    /// <summary>Letter spacing in thousandths of an em.</summary>
    internal static int Tracking(double size) => IsDisplay(size) ? -(int)Math.Clamp(Math.Round(size * .45), 12, 32) : 0;

    /// <summary>Letting go of a slider where it was picked up is not a write.</summary>
    internal static bool Changed(double before, double after) => Math.Abs(before - after) > 1e-9;
}
