using UniHub.Shared;

namespace UniHub.ThermalGuard;

public enum ControlMode { Unchanged, Preview, HardwareAuto }
public enum ReleaseReason { Manual, SensorTimeout, Power, Disposed }

public sealed record ChannelState(ControlMode Mode, int? PreviewDuty = null, int? SuggestedDuty = null,
    ReleaseReason? LastRelease = null);

/// <summary>In-memory control model only. HardwareAuto denotes a fallback decision, never hardware readback.</summary>
public sealed class ThermalWatchdog : IDisposable
{
    public bool InitDoesNotOverwrite => true;
    public Access Access => Access.Read;
    public const string PhysicalLimit =
        "硬断电或 TerminateProcess 强杀时进程无法保证执行回退，必须由硬件或固件提供独立失效保护。";
    public static readonly TimeSpan SensorTimeout = TimeSpan.FromSeconds(3);

    private sealed class Entry(FanChannel channel, TimeProvider clock)
    {
        public FanChannel Channel => channel;
        public DampedCurve Curve { get; } = new(channel, clock);
        public ChannelState State { get; set; } = new(ControlMode.Unchanged);
        public bool PumpApproved { get; set; }
    }

    private readonly Lock gate = new();
    private readonly Dictionary<string, Entry> entries = new();
    private readonly TimeProvider clock;
    private readonly ITimer timer;
    private long? lastHeartbeat;
    private long timeoutCount;
    private bool disposed;

    public long TimeoutCount { get { lock (gate) return timeoutCount; } }

    // Competitive mode is metadata only. Timer scheduling never depends on telemetry throttling.
    public bool Competitive { get; set; }

    public ThermalWatchdog(IEnumerable<FanChannel> channels, TimeProvider? timeProvider = null)
    {
        clock = timeProvider ?? TimeProvider.System;
        foreach (var channel in channels)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(channel.Name);
            if (new Temperatures(0, 0, 0).Resolve(channel.Source) is null ||
                channel.MinimumDuty is < 0 or > 100 || (channel.ZeroForbidden && channel.MinimumDuty == 0) ||
                channel.Curve.IsDefaultOrEmpty)
                throw new ArgumentException("Invalid channel source, floor or curve.", nameof(channels));
            int? previous = null;
            foreach (var point in channel.Curve)
            {
                if (point.Celsius <= previous || point.DutyPercent < channel.MinimumDuty || point.DutyPercent > 100)
                    throw new ArgumentException("Invalid curve point.", nameof(channels));
                previous = point.Celsius;
            }
            entries.Add(channel.Name, new(channel, clock));
        }
        if (entries.Count == 0) throw new ArgumentException("No channels.", nameof(channels));
        timer = clock.CreateTimer(CheckDeadline, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public ChannelState Read(string name)
    {
        lock (gate)
        {
            ExpireIfDue(clock.GetTimestamp());
            return entries[name].State;
        }
    }

    public bool Heartbeat(Temperatures sample)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            long now = clock.GetTimestamp();
            ExpireIfDue(now);
            if (entries.Values.Any(e => sample.Resolve(e.Channel.Source) is null)) return false;
            foreach (var entry in entries.Values)
            {
                int duty = entry.Curve.Update(sample.Resolve(entry.Channel.Source)!.Value, now);
                entry.State = entry.State with { SuggestedDuty = duty };
            }
            lastHeartbeat = now;
            timer.Change(SensorTimeout, Timeout.InfiniteTimeSpan);
            return true;
        }
    }

    // Explicit, per-channel simulation approval. Neither this nor TryPreviewDuty can unlock I/O.
    public bool ApprovePumpPreview(string name)
    {
        lock (gate)
        {
            ExpireIfDue(clock.GetTimestamp());
            var entry = entries[name];
            if (lastHeartbeat is null || !entry.Channel.ZeroForbidden) return false;
            entry.PumpApproved = true;
            return true;
        }
    }

    public bool TryPreviewDuty(string name, int percent)
    {
        lock (gate)
        {
            ExpireIfDue(clock.GetTimestamp());
            var entry = entries[name];
            if (lastHeartbeat is null || percent < entry.Channel.MinimumDuty || percent > 100 ||
                (entry.Channel.ZeroForbidden && (!entry.PumpApproved || percent == 0))) return false;
            entry.State = entry.State with { Mode = ControlMode.Preview, PreviewDuty = percent };
            return true;
        }
    }

    public void RevertChannelToHardwareAuto(string name)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ExpireIfDue(clock.GetTimestamp());
            Release(entries[name], ReleaseReason.Manual);
        }
    }

    public void OnSystemPowerSuspendOrShutdown()
    {
        lock (gate)
            if (!disposed) ReleaseAll(ReleaseReason.Power);
    }

    private void CheckDeadline(object? _)
    {
        lock (gate)
        {
            if (disposed || lastHeartbeat is null) return;
            long now = clock.GetTimestamp();
            ExpireIfDue(now);
            // An earlier callback may have been queued concurrently with a new sample.
            if (lastHeartbeat is long start)
            {
                var remaining = SensorTimeout - clock.GetElapsedTime(start, now);
                timer.Change(TimeSpan.FromMilliseconds(Math.Ceiling(remaining.TotalMilliseconds)), Timeout.InfiniteTimeSpan);
            }
        }
    }

    private void ExpireIfDue(long now)
    {
        if (lastHeartbeat is long start && clock.GetElapsedTime(start, now) >= SensorTimeout)
        {
            timeoutCount++;
            ReleaseAll(ReleaseReason.SensorTimeout);
        }
    }

    private void ReleaseAll(ReleaseReason reason)
    {
        lastHeartbeat = null;
        timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        foreach (var entry in entries.Values) Release(entry, reason);
    }

    private static void Release(Entry entry, ReleaseReason reason)
    {
        entry.PumpApproved = false;
        entry.Curve.Reset();
        entry.State = new(ControlMode.HardwareAuto, LastRelease: reason);
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            ReleaseAll(ReleaseReason.Disposed);
            disposed = true;
            timer.Dispose();
        }
    }
}
