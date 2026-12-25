namespace UniHub.Core;

public enum TrayRegistrationTrigger { Startup, TaskbarCreated, Wake }

public readonly record struct TrayRegistrationDiagnostics(
    TrayRegistrationTrigger Trigger, int Attempt, bool IsRegistered, int? ShellErrorHint, TimeSpan? RetryAfter);

// All calls (including the one-shot timer callback) run on the window thread.
// The scheduler returns a cancellation action. A stopped timer can still have a queued tick.
public sealed class TrayRegistrationState(
    Func<(bool Success, int ErrorHint)> add,
    Func<TimeSpan, Action, Action> schedule) : IDisposable
{
    private static readonly int[] DelaysMs = [250, 1000, 2000, 5000];
    private Action? cancelRetry;
    private int generation;
    private bool disposed;

    public TrayRegistrationDiagnostics Diagnostics { get; private set; }
    public bool IsRegistered => Diagnostics.IsRegistered;

    public static bool CanStartHidden(bool minimized, bool registered) => minimized && registered;

    public void Start()
    {
        if (Diagnostics.Attempt == 0) Begin(TrayRegistrationTrigger.Startup);
    }

    public void OnWake()
    {
        if (!IsRegistered) Begin(TrayRegistrationTrigger.Wake);
    }

    public void OnTaskbarCreated() => Begin(TrayRegistrationTrigger.TaskbarCreated);

    private void Begin(TrayRegistrationTrigger trigger)
    {
        if (disposed) return;
        CancelRetry();
        Diagnostics = new(trigger, 0, false, null, null);
        AttemptAdd();
    }

    private void AttemptAdd()
    {
        var ticket = ++generation;
        var attempt = Diagnostics.Attempt + 1;
        Diagnostics = Diagnostics with { Attempt = attempt, RetryAfter = null };
        var (success, error) = add();
        // Shell calls can dispatch nested window messages, including destruction.
        if (ticket != generation) return;
        TimeSpan? delay = !success && attempt <= DelaysMs.Length
            ? TimeSpan.FromMilliseconds(DelaysMs[attempt - 1]) : null;
        Diagnostics = new(Diagnostics.Trigger, attempt, success, success ? null : error, delay);
        if (delay is { } interval)
            cancelRetry = schedule(interval, () =>
            {
                if (ticket != generation) return;
                cancelRetry = null;
                AttemptAdd();
            });
    }

    private void CancelRetry()
    {
        ++generation;
        cancelRetry?.Invoke();
        cancelRetry = null;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        CancelRetry();
        Diagnostics = Diagnostics with { IsRegistered = false, RetryAfter = null };
    }
}
