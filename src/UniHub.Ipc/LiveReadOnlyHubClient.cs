using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.Ipc;

// The registry supplies reads only. No command or device handle is forwarded to an adapter.
public sealed record LiveSource(string Name, Func<Device[]> Read, TimeSpan Interval = default, bool Optional = false);

public sealed class LiveReadOnlyHubClient(params LiveSource[] sources) : IHubIpcClient
{
    private static readonly HubSnapshot Empty = new(ImmutableDictionary<string, Device>.Empty,
        [], [], null, null, false, false, []) { Live = new([]) };
    private readonly Reader[] readers = sources.Select(s => new Reader(s)).ToArray();
    private readonly Lock publish = new();
    private volatile HubSnapshot snapshot = Empty;

    public ValueTask<Reply> ExecuteAsync(HubCommand command, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(new Reply(Outcome.Locked, snapshot, command is Write w ? [w] : []));

    public async ValueTask<HubSnapshot> PullAsync(CancellationToken cancellationToken = default)
    {
        await Task.WhenAll(readers.Select(r => r.Refresh(cancellationToken))).ConfigureAwait(false);
        lock (publish)
        {
            var devices = ImmutableDictionary.CreateBuilder<string, Device>();
            var unavailable = ImmutableArray.CreateBuilder<string>();
            foreach (var reader in readers)
            {
                var latest = reader.Devices;
                if (reader.Stalled || latest.Length == 0 && !reader.Optional) unavailable.Add(reader.Name);
                foreach (var d in latest)
                    if (!devices.TryAdd(d.Id, d)) unavailable.Add(reader.Name);
            }
            return snapshot = Empty with { Devices = devices.ToImmutable(), Live = new(unavailable.ToImmutable()) };
        }
    }

    private sealed class Reader(LiveSource source)
    {
        private readonly Lock sync = new();
        private Task? pending;
        private long next;
        public string Name => source.Name;
        public bool Optional => source.Optional;
        public volatile Device[] Devices = [];
        public volatile bool Stalled;

        public async Task Refresh(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Task work;
            lock (sync)
            {
                if (Environment.TickCount64 < next || Stalled && pending is { IsCompleted: false }) return;
                if (pending is not { IsCompleted: false }) pending = Task.Run(Read);
                work = pending;
            }
            try { await work.WaitAsync(TimeSpan.FromMilliseconds(300), token).ConfigureAwait(false); }
            catch (TimeoutException)
            {
                lock (sync)
                    if (pending == work && !work.IsCompleted) Stalled = true;
            }
        }

        private void Read()
        {
            Device[] result;
            try
            {
                result = source.Read().Where(d => d.Capabilities.Values.All(s => s.Access == Access.Read &&
                    (s.Value is not DisplayDdc ddc || ddc.Items.Values.All(v => v.Access == Access.Read)) &&
                    s.Value is not AudioRouting { PolicyConfigEnabled: true })).ToArray();
            }
            catch (Exception) { result = []; }
            lock (sync)
            {
                Devices = result;
                Stalled = false;
                next = Environment.TickCount64 + (result.Length == 0 ? 0 : (long)source.Interval.TotalMilliseconds);
            }
        }
    }
}
