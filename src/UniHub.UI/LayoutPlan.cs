using UniHub.Shared;

namespace UniHub.UI;

// WorkArea and AppWindow are physical pixels. Layout breakpoints and the design size are DIPs.
internal readonly record struct LayoutPlan(bool Wide, bool Narrow, double Gutter, double Content, double Inspector, double Hero)
{
    public const double WideFrom = 1880, Gap = 16;
    public const double Slider = 480, RulerPitch = 10;

    public static LayoutPlan For(double width, double height = double.PositiveInfinity) =>
        width < 1230 || (width < 1400 && height < 810) ? new(false, true, 16, 1400, 0, 46)
        : width >= WideFrom ? new(true, false, 48, 2040, 440, 64)
        : new(false, false, width < 1360 ? 20 : 30, WideFrom, 380, 52);

    public static (int X, int Y, int Width, int Height) Fit(int x, int y, int width, int height, double scale)
    {
        if (!double.IsFinite(scale) || scale <= 0) scale = 1;
        var w = Math.Clamp((int)Math.Floor(1440 * scale), 1, Math.Max(1, width));
        var h = Math.Clamp((int)Math.Floor(900 * scale), 1, Math.Max(1, height));
        return (x + (width - w) / 2, y + (height - h) / 2, w, h);
    }

    public double Body(double width) => Math.Min(Content, width - 2 * Gutter);
    public double Stage(double width) => Narrow ? Body(width) : Body(width) - Inspector - Gap;
}

// Shared by the window close button, mode picker, session revocation and tray exit.
public static class WindowLifecycle
{
    public static bool NeedsInstance(AppRunMode? mode, bool screenshot) => !screenshot || mode != AppRunMode.Mock;

    public static async Task<SafeLeaveResult> LeaveAsync(ISafeShutdownHubClient client, Action allowed)
    {
        SafeLeaveResult receipt;
        try { receipt = await client.PrepareLeaveAsync(); }
        catch (Exception e)
        {
            return new(false, e.Message, [new(Loc.LeaveCheck.Text, false, e.Message)]);
        }
        if (receipt.Allowed) allowed();
        return receipt;
    }
}
