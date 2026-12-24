using System.Collections.Immutable;

namespace UniHub.Adapter.LogitechHidpp;

// One instance per physical connection. No streams are retained between polls.
public sealed class ReadOnlyReceiver(ushort product)
{
    private readonly SemaphoreSlim lane = new(1, 1);
    private readonly Dictionary<byte, long> next = [];
    private readonly Dictionary<byte, Snapshot> online = [];
    private readonly Link link = Probe.Classify(product);
    internal Func<long> Clock { get; init; } = () => Environment.TickCount64;
    internal TimeSpan Budget { get; init; } = TimeSpan.FromMilliseconds(900);

    public Task<ImmutableArray<Snapshot>> ReadAsync(Func<byte, bool> permitted,
        Func<FileStream?> openShort, Func<FileStream?> openLong, CancellationToken token) =>
        ReadAsync(permitted, guard =>
        {
            FileStream? shortPipe = null, longPipe = null;
            try
            {
                if (!guard()) throw new OperationCanceledException();
                shortPipe = openShort();
                if (!guard()) throw new OperationCanceledException();
                longPipe = openLong();
                return new WindowsReports(product, shortPipe, longPipe);
            }
            catch
            {
                try { shortPipe?.Dispose(); }
                finally { longPipe?.Dispose(); }
                throw;
            }
        }, token);

    internal async Task<ImmutableArray<Snapshot>> ReadAsync(Func<byte, bool> permitted,
        Func<Func<bool>, IReports> open, CancellationToken token)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(Budget);
        await lane.WaitAsync(budget.Token).ConfigureAwait(false);
        try
        {
            // At most one slot per poll, even on the first discovery. Rate-limit
            // the whole snapshot (including failed reads) from the end of the attempt.
            var slot = Probe.Indices(link).Where(i => next.GetValueOrDefault(i) <= Clock())
                .OrderByDescending(online.ContainsKey).ThenBy(i => next.GetValueOrDefault(i))
                .FirstOrDefault(i => permitted(i));
            if (slot != 0)
            {
                bool Guard() => !budget.IsCancellationRequested && permitted(slot);
                online.Remove(slot);
                try
                {
                    if (!Guard()) throw new OperationCanceledException();
                    using var driver = new Driver(link, open(Guard), readGuard: Guard);
                    var state = await driver.PullAsync(slot, budget.Token).ConfigureAwait(false);
                    if (state is { Presence: Presence.Awake, Category: not null } && Guard())
                        online[slot] = state;
                }
                catch (OperationCanceledException) when (budget.IsCancellationRequested &&
                    !token.IsCancellationRequested && online.Count != 0)
                {
                    // An empty slot may time out. Keep other validated slots visible.
                }
                finally { next[slot] = Clock() + 60_000; }
            }
            return [.. online.Values.Where(s => permitted(s.DeviceIndex))];
        }
        finally { lane.Release(); }
    }
}
