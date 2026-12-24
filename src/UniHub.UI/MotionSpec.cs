namespace UniHub.UI;

/// <summary>Damping ratio and WinUI Composition period.</summary>
internal readonly record struct Spring(double Damping, double PeriodMs)
{
    // Keep the blueprint damping ratio. The web oscillator's full cycle takes much too long
    // as a WinUI Period. Tune both translation and clipping to settle within 2% in 150–230 ms.
    public static Spring From(double stiffness, double damping, double mass, double periodMs) =>
        new(damping / (2 * Math.Sqrt(stiffness * mass)), periodMs);
}

// The four steps of motion. Every animation in the interface uses one of them.
internal static class MotionSpec
{
    /// <summary>Knobs, slider thumbs, toasts.</summary>
    public static Spring Detent { get; } = Spring.From(460, 36, .8, 30);
    /// <summary>Navigation pill and segmented capsules.</summary>
    public static Spring Glide { get; } = Spring.From(380, 34, .9, 34);
    /// <summary>Cards and workbench panes.</summary>
    public static Spring Chassis { get; } = Spring.From(320, 34, .95, 35);
    /// <summary>Whole-page changes.</summary>
    public static Spring Ceremony { get; } = Spring.From(240, 28, 1, 43);
    /// <summary>Button press and release. Critically damped, so letting go never rings.</summary>
    public static Spring Press { get; } = new(1, 26);

    public const double PressedScale = .97, QuickMs = 110, FadeMs = 170;

    /// <summary>A button sinks to 0.97. Wide tiles sink by the same few pixels instead of the same ratio.</summary>
    public static double ScaleWhenPressed(double width) => width <= 200 ? PressedScale : 1 - 200 * (1 - PressedScale) / width;
}
