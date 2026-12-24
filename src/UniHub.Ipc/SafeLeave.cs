using UniHub.Shared;

namespace UniHub.Ipc;

// All views of the same local writer share one admission gate. In particular, disposing
// the local client must not bypass the owning Unified client's thermal obligations.
public sealed partial class LiveControlledHubClient
{
    private readonly Lock lifetime = new();
    private readonly List<UnifiedLiveHubClient> views = [];
    private int running;
    private TaskCompletionSource? drained;
    private Task<SafeLeaveResult>? leaving;
    private volatile bool frozen;
    private Task? unfinished;
    private Queue<(string Name, Action Close)>? resources;
    internal TimeSpan DrainTimeout { get; set; } = TimeSpan.FromSeconds(5);
    internal TimeSpan StepTimeout { get; set; } = TimeSpan.FromSeconds(10);
    internal bool Frozen => frozen;

    internal void Attach(UnifiedLiveHubClient client)
    {
        lock (lifetime)
        {
            ObjectDisposedException.ThrowIf(frozen, this);
            views.Add(client);
        }
    }

    internal bool TryEnter()
    {
        lock (lifetime)
        {
            if (frozen) return false;
            running++;
            return true;
        }
    }

    internal void Enter() => ObjectDisposedException.ThrowIf(!TryEnter(), this);

    internal void Leave()
    {
        lock (lifetime)
            if (--running == 0) drained?.TrySetResult();
    }

    public Task<SafeLeaveResult> PrepareLeaveAsync(CancellationToken ct = default)
    {
        lock (lifetime)
        {
            if (leaving is { IsCompleted: false } or { IsCompletedSuccessfully: true, Result.Allowed: true })
                return leaving;
            if (ct.IsCancellationRequested)
                return Task.FromResult(new SafeLeaveResult(false, "等待设备操作 · 已取消安全退出", [new("等待设备操作", false, "已取消")]));
            frozen = true;
            drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
            if (running == 0) drained.SetResult();
            var wait = drained.Task;
            return leaving = Task.Run(() => PrepareCore(wait, ct));
        }
    }

    private async Task<SafeLeaveResult> PrepareCore(Task drain, CancellationToken ct)
    {
        var steps = new List<SafeLeaveStep>();
        string name = "等待设备操作";
        SafeLeaveResult Block(string? reason = null)
        {
            if (reason != null) steps.Add(new(name, false, reason));
            // Never admit a write alongside a late native restore or a half-closed device.
            lock (lifetime) frozen = resources != null || unfinished != null;
            return new(false, string.Join("；", steps.Where(s => !s.Succeeded).Select(s => $"{s.Name} · {s.Detail}")), [.. steps]);
        }

        async Task Check(string step, Func<Task> action, string success)
        {
            name = step;
            try
            {
                await RunStep(action, ct).ConfigureAwait(false);
                steps.Add(new(step, true, success));
            }
            catch (IOException e)
            {
                // A negative receipt must block disposal, but should never strand
                // independent thermal devices. A still-running step stops the sequence.
                steps.Add(new(step, false, e.Message));
            }
        }

        try
        {
            await drain.WaitAsync(DrainTimeout, ct).ConfigureAwait(false);
            if (unfinished != null)
            {
                // A timed-out native call is not cancellable. Join it before rechecking
                // the actual transaction/lease, even if the previous attempt failed.
                var previous = unfinished;
                await previous.WaitAsync(DrainTimeout, ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                if (!previous.IsCompleted) return Block("上次安全操作仍未完成，请重试");
                unfinished = null;
            }
            steps.Add(new(name, true, "写入和轮询已停止"));
            if (resources == null)
            {
                foreach (var view in views) view.StopHeartbeat();
                await Check("试验恢复", () =>
                {
                    if (!RollbackExperimentsForLeave())
                        throw new IOException("鼠标试验尚未确认恢复，已停止写入。再次退出将保留恢复提示。");
                    return Task.CompletedTask;
                }, "无待恢复的鼠标试验").ConfigureAwait(false);
                await Check("显示回滚", () => { RollbackForLeave(); return Task.CompletedTask; },
                    "无未确认的拓扑或尺寸预览").ConfigureAwait(false);
                // A game profile can write the display. Only undo it after rollback.
                if (steps.All(s => s.Succeeded))
                    foreach (var view in views)
                        await Check("恢复游戏配置", view.RestoreProfileForLeave, "已核对游戏配置").ConfigureAwait(false);
                foreach (var view in views)
                    foreach (var id in view.OwnedDevices)
                        await Check($"归还自动控制 · {id}", () => view.RestoreThermalForLeave(id),
                            "已确认硬件自动控制").ConfigureAwait(false);

                if (steps.Any(s => !s.Succeeded)) return Block();
                ct.ThrowIfCancellationRequested();
                resources = new();
                foreach (var binding in Bindings) resources.Enqueue((binding.Id, binding.Dispose));
                resources.Enqueue(("显示监听", controls.Display.Dispose));
                foreach (var item in unsaved)
                    resources.Enqueue(("安全记录", () =>
                    {
                        if (!persistence!.TryRecord(item)) throw new IOException("安全记录未保存");
                    }));
            }

            // Once closing starts, cancellation cannot put already released handles back.
            while (resources.TryPeek(out var item))
            {
                name = $"释放资源 · {item.Name}";
                await RunStep(() =>
                {
                    item.Close();
                    resources.Dequeue();
                    return Task.CompletedTask;
                }, CancellationToken.None).ConfigureAwait(false);
            }
            steps.Add(new("释放资源", true, "外设与监听器已释放"));
            return new(true, null, [.. steps]);
        }
        catch (TimeoutException) { return Block("超时，未确认完成，请重试"); }
        catch (OperationCanceledException) { return Block("已取消，未确认完成，请重试"); }
        catch (Exception e) { return Block(e.Message); }
    }

    private async Task RunStep(Func<Task> action, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var work = Task.Run(action);
        try { await work.WaitAsync(StepTimeout, ct).ConfigureAwait(false); }
        finally { if (!work.IsCompleted) unfinished = work; }
    }

    public void Dispose()
    {
        var result = PrepareLeaveAsync().GetAwaiter().GetResult();
        if (!result.Allowed) throw new InvalidOperationException(result.BlockedReason);
    }
}
