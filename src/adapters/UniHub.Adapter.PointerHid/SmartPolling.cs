using UniHub.Shared;

namespace UniHub.Adapter.PointerHid;

public readonly record struct PollingPolicy(int DesktopHz, int GameHz)
{
    internal bool Valid => Codec.Rates.Contains(DesktopHz) && Codec.Rates.Contains(GameHz) && GameHz >= DesktopHz;
}

public readonly record struct PollingTransition(int? RequestedHz, int? ActualHz, Outcome Outcome);

// One instance per device. SessionAgent supplies foreground state; the caller schedules Tick at Due.
// A failed switch is latched until a new foreground state or explicit retry. Never retry a failed SET.
public sealed class SmartPolling
{
    private readonly PollingPolicy wired, wireless;
    private readonly TimeSpan debounce;
    private bool game;
    private bool failed;
    private bool returningToDesktop;
    private ViperLink? elevatedLink;
    public TimeSpan? Due { get; private set; }
    public bool RestorePending => elevatedLink.HasValue;

    public SmartPolling(PollingPolicy wired, PollingPolicy wireless, TimeSpan debounce)
    {
        if (!wired.Valid || !wireless.Valid || debounce < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(debounce));
        this.wired = wired;
        this.wireless = wireless;
        this.debounce = debounce;
    }

    public void ForegroundChanged(bool fullScreenGame, TimeSpan now)
    {
        if (game == fullScreenGame) return;
        game = fullScreenGame;
        returningToDesktop = false;
        failed = false;
        Due = now + debounce;
    }

    public void Retry(TimeSpan now)
    {
        if (!failed) return;
        failed = false;
        Due = now;
    }

    public PollingTransition? Tick(Driver driver, TimeSpan now) => Tick(now, driver.ActiveLink,
        () => driver.Current?.Hz, driver.WritePolling);

    internal PollingTransition? Tick(TimeSpan now, ViperLink? link, Func<int?> read, Func<ViperLink, int, Outcome> apply)
    {
        if (Due is not { } due || now < due || failed) return null;
        Due = null;
        bool entering = game && !returningToDesktop;
        if (!entering && !RestorePending) return null;
        if (link == null || (RestorePending && elevatedLink != link))
        {
            failed = true;
            return new(null, null, Outcome.Disconnected);
        }
        var policy = link == ViperLink.Wired ? wired : wireless;
        int target = entering ? policy.GameHz : policy.DesktopHz;
        int? current = read();
        if (current == target)
        {
            if (!entering) elevatedLink = null;
            return new(target, current, Outcome.Applied);
        }
        // Never overwrite another application's or a user's change, or adopt its high rate.
        if (current != (entering ? policy.DesktopHz : policy.GameHz))
        {
            if (current != null) elevatedLink = null;
            failed = true;
            return new(target, current, Outcome.Locked);
        }
        Outcome outcome;
        try { outcome = apply(link.Value, target); }
        catch (IOException) { outcome = Outcome.Disconnected; }
        int? actual = read();
        if (outcome == Outcome.Applied && actual == target)
            elevatedLink = entering ? link : null;
        else
        {
            failed = true;
            if (outcome == Outcome.Applied) outcome = Outcome.ReadbackMismatch;
            // Lost acknowledgement may leave the device high. Preserve restoration responsibility,
            // fall back to desktop intent and wait for explicit recovery instead of a blind second SET.
            if (entering && outcome is Outcome.ReadbackMismatch or Outcome.Disconnected &&
                (actual == target || actual == null)) elevatedLink = link;
            if (actual == policy.DesktopHz) elevatedLink = null;
            returningToDesktop = true;
        }
        return new(target, actual, outcome);
    }
}
