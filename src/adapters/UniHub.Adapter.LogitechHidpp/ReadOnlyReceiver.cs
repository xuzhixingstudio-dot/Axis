using System.Collections.Immutable;
using UniHub.Shared;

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
        ReadAsync(permitted, guard => Open(guard, openShort, openLong), token);

    private IReports Open(Func<bool> guard, Func<FileStream?> openShort, Func<FileStream?> openLong)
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
    }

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
                    using var driver = new Driver(link, open(Guard), readGuard: Guard, experimentalProduct: product);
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

    // Use the same lane as the background poll, but never its 60-second cache.
    public Task<WriteResult> InspectOrChangeAsync(byte slot, Func<bool> guard,
        Func<FileStream?> openShort, Func<FileStream?> openLong, CancellationToken token,
        ExperimentalOperation? operation = null, int expected = 0, int target = 0,
        Func<ExperimentalIdentity, bool>? matches = null) =>
        ExchangeAsync(slot, guard, () => Open(guard, openShort, openLong), token, operation, expected, target, matches);

    internal async Task<WriteResult> ExchangeAsync(byte slot, Func<bool> guard, Func<IReports> open,
        CancellationToken token, ExperimentalOperation? operation, int expected, int target,
        Func<ExperimentalIdentity, bool>? matches)
    {
        await lane.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (!guard() || !Probe.Indices(link).Contains(slot)) throw new OperationCanceledException();
            bool Permit(byte s, CapabilityId cap) => s == slot && matches != null && guard() &&
                (cap, operation) is (CapabilityId.Dpi, ExperimentalOperation.LogitechDpi)
                    or (CapabilityId.PollingRate, ExperimentalOperation.LogitechPollingRate);
            online.Remove(slot);
            using var driver = new Driver(link, open(), Permit, guard, product);
            var state = await driver.PullAsync(slot, token).ConfigureAwait(false);
            var result = new WriteResult(Outcome.Locked, target, null, state);
            if (state.Identity is { HostMode: true } identity && matches?.Invoke(identity) == true &&
                expected != target && guard())
            {
                if (operation == ExperimentalOperation.LogitechDpi && state.Sensors[0].Current == expected)
                    result = await driver.WriteDpiAsync(state, 0, target, token).ConfigureAwait(false);
                if (operation == ExperimentalOperation.LogitechPollingRate && state.Polling?.Hz == expected &&
                    state.RateFeature == Codec.Rate)
                    result = await driver.WriteRateAsync(state, new(target), token).ConfigureAwait(false);
            }
            var readOnly = result.State with { DpiAccess = Access.Read, RateAccess = Access.Read };
            if (readOnly is { Presence: Presence.Awake, Category: not null } && guard())
                online[slot] = readOnly;
            return result with { State = readOnly };
        }
        finally { lane.Release(); }
    }
}
