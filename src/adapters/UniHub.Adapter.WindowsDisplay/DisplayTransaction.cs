namespace UniHub.Adapter.WindowsDisplay;

// The host provides snapshot/apply operations for its layout or HDR backend.
// Consecutive previews retain the first confirmed snapshot and restart the countdown.
public sealed class DisplayTransaction<T>(Func<T> capture, Action<T> apply, TimeProvider clock) : IDisposable
    where T : class
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(15);
    private readonly Lock sync = new();
    private T? original;
    private ITimer? timer;
    private long started;
    private bool disposed;
    private Exception? failure;
    private DateTimeOffset? deadline;

    public DateTimeOffset? Deadline { get { lock (sync) return deadline; } }
    public Exception? RollbackError { get { lock (sync) return failure; } }

    public void Preview(T next)
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (failure != null) throw new InvalidOperationException("Retry rollback before previewing.", failure);
            if (Expired()) Restore();
            original ??= capture();
            StopTimer();
            try
            {
                apply(next);
                started = clock.GetTimestamp();
                deadline = clock.GetUtcNow() + Window;
                timer = clock.CreateTimer(OnTimeout, null, Window, Timeout.InfiniteTimeSpan);
            }
            catch
            {
                Restore();
                throw;
            }
        }
    }

    public bool Confirm()
    {
        lock (sync)
        {
            if (original == null || failure != null) return false;
            if (Expired())
            {
                Restore();
                return false;
            }
            StopTimer();
            original = null;
            return true;
        }
    }

    public void Rollback()
    {
        lock (sync) Restore();
    }

    private bool Expired() => deadline != null && clock.GetElapsedTime(started) >= Window;

    private void OnTimeout(object? state)
    {
        lock (sync)
        {
            if (timer == null) return;
            // A callback already queued by a previous timer must respect a renewed preview.
            var remaining = Window - clock.GetElapsedTime(started);
            if (remaining > TimeSpan.Zero)
            {
                timer.Change(remaining, Timeout.InfiniteTimeSpan);
                return;
            }
            try { Restore(); }
            catch (Exception) { /* Restore records the failure and retains the snapshot for retry. */ }
        }
    }

    private void StopTimer()
    {
        timer?.Dispose();
        timer = null;
        deadline = null;
    }

    private void Restore()
    {
        StopTimer();
        if (original == null) return;
        try
        {
            apply(original);
            original = null;
            failure = null;
        }
        catch (Exception error)
        {
            failure = error;
            throw;
        }
    }

    public void Dispose()
    {
        lock (sync)
        {
            disposed = true;
            Restore();
        }
    }
}
