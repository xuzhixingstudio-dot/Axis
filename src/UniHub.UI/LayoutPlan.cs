namespace UniHub.UI;

/// <summary>
/// The two window layouts, in effective pixels. Compact is made for 1440 × 900: device strip on top, instrument left, a fixed 380 px
/// inspector right. Wide is made for 2560 × 1440: centered content with air around it, a 440 px inspector and a live reading bar.
/// </summary>
internal readonly record struct LayoutPlan(bool Wide, double Gutter, double Content, double Inspector, double Hero)
{
    // 2560 px at 125 % scaling is 2048, and still has room for everything.
    public const double WideFrom = 1880, Narrow = 1360, Gap = 16;
    /// <summary>No slider travels further than a hand comfortably does. The DPI ruler is a scale and stops at 81 marks × 10 px.</summary>
    public const double Slider = 480, RulerPitch = 10;

    public static LayoutPlan For(double width) => width >= WideFrom ? new(true, 48, 2040, 440, 64)
        : new(false, width < Narrow ? 20 : 30, WideFrom, 380, 52);

    public double Body(double width) => Math.Min(Content, width - 2 * Gutter);
    /// <summary>What is left for the instrument beside the inspector.</summary>
    public double Stage(double width) => Body(width) - Inspector - Gap;
}
