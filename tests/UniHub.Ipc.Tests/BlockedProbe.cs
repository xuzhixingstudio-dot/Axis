namespace UniHub.Ipc.Tests;

// Model a synchronous driver call. Task waits let the thread pool compensate for
// the blocked worker. The test releases it only after checking independent work.
internal sealed class BlockedProbe
{
    private readonly TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool exited;

    public Task Entered => entered.Task;
    public bool IsBlocked => Entered.IsCompleted && !exited;

    public void Block()
    {
        entered.TrySetResult();
        try { release.Task.WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult(); }
        finally { exited = true; }
    }

    public void Release() => release.TrySetResult();
}
