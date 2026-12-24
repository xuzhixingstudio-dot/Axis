using System.Collections.Immutable;
using UniHub.Shared;
using Lights = System.Collections.Immutable.ImmutableSortedDictionary<byte, UniHub.Adapter.BoardRgbVendors.Light>;

namespace UniHub.Adapter.BoardRgbVendors;

// Read must sample the physical device independently, never the last requested colors.
public sealed record WritePolicy<T>(Func<T, Lights?> Read, Func<Snapshot<T>, Lights, bool> Authorize);
public sealed record Snapshot<T>(T Info, Lights? Zones);
public sealed record WriteResult<T>(Lights Target, Snapshot<T> Actual, bool Verified, string? Warning);

public abstract class Driver<T> : IDisposable where T : notnull
{
    private readonly object gate = new();
    private readonly Reports reports;
    private readonly WritePolicy<T>? policy;
    private Snapshot<T>? baseline;
    private bool released, busy, degraded;

    private protected Driver(Reports reports, WritePolicy<T>? policy) =>
        (this.reports, this.policy) = (reports, policy);

    public DeviceCategory Category => DeviceCategory.System;
    public Health Health => degraded ? Health.Degraded : Health.Healthy;
    public Snapshot<T>? Current { get; private set; }
    public Lights? Baseline => baseline?.Zones;
    public Access Access => !released && !degraded && Current?.Zones is not null &&
        policy?.Authorize is not null ? Access.ReadWrite : Access.Read;

    private protected abstract T Identify(Reports channel);
    private protected abstract Light Normalize(Light light);
    private protected abstract IEnumerable<byte[]> Encode(T info, Lights changes);

    public Snapshot<T> Pull() => Run(() => Refresh(false));
    public Snapshot<T> Retry() => Run(() => Refresh(true));

    private Snapshot<T> Refresh(bool retry)
    {
        var previous = Current;
        Current = null;
        // A failed refresh must not leave an old write grant behind.
        bool wasDegraded = degraded;
        degraded = true;
        var state = Observe();
        if (baseline != null && (!Equals(state.Info, baseline.Info) || state.Zones is null ||
            !state.Zones.Keys.SequenceEqual(baseline.Zones!.Keys)))
        {
            throw new InvalidDataException("设备信息或可核验区域改变，请释放后重新接管。");
        }
        if (state.Zones is { } zones)
        {
            if (zones.Count == 0) throw new InvalidDataException("没有可核验的灯区。");
            if (zones.Values.Any(value => Normalize(value) != value))
                throw new InvalidDataException("当前灯效不能无损恢复。");
            // Check calibration, channels and mask capacity before accepting a baseline.
            foreach (var _ in Encode(state.Info, zones)) { }
            baseline ??= state;
        }
        bool externalChange = previous?.Zones is { } last &&
            (state.Zones == null || !last.SequenceEqual(state.Zones));
        degraded = !retry && (wasDegraded || externalChange);
        return Current = state;
    }

    private Snapshot<T> Observe()
    {
        var info = Identify(reports);
        var zones = policy?.Read(info);
        ObjectDisposedException.ThrowIf(released, this);
        return new(info, zones?.WithComparers(Comparer<byte>.Default, EqualityComparer<Light>.Default));
    }

    public WriteResult<T> SetZone(byte zone, Light light) =>
        Write(zones => zones.ContainsKey(zone) ? Lights.Empty.Add(zone, Normalize(light))
            : throw new ArgumentOutOfRangeException(nameof(zone)));

    public WriteResult<T> SetAll(Light light) =>
        Write(zones => zones.Keys.ToImmutableSortedDictionary(key => key, _ => Normalize(light)));

    public WriteResult<T> Off() => SetAll(new(LightingMode.Off));
    public WriteResult<T> Restore() => Write(_ => baseline!.Zones!);

    private WriteResult<T> Write(Func<Lights, Lights> select) => Run(() =>
    {
        if (Access != Access.ReadWrite || Current?.Zones is not { } previous || policy is null)
            throw new InvalidOperationException("请先读取设备并提供独立回读、写入授权或手动复验。");
        var changes = select(previous);
        var target = previous.SetItems(changes);
        var packets = Encode(Current.Info, changes).ToArray();
        var expectedInfo = Current.Info;
        Current = null;
        degraded = true;
        var before = Observe();
        if (!Equals(expectedInfo, before.Info) || before.Zones == null || !previous.SequenceEqual(before.Zones))
            return new WriteResult<T>(target, Current = before, false, "写前状态已改变，已停止，未发送灯效。");

        if (!policy.Authorize(before, changes))
        {
            ObjectDisposedException.ThrowIf(released, this);
            Current = before;
            degraded = false;
            throw new UnauthorizedAccessException("宿主拒绝写入。");
        }
        ObjectDisposedException.ThrowIf(released, this);
        foreach (var packet in packets) reports.Send(packet);
        var after = Observe();
        Current = after;
        if (!Equals(expectedInfo, after.Info) || after.Zones == null || !target.SequenceEqual(after.Zones))
            return new WriteResult<T>(target, after, false, "灯效回读失配，已停写。请核对目标值和实际值后手动复验。");
        degraded = false;
        return new WriteResult<T>(target, after, true, null);
    });

    private TResult Run<TResult>(Func<TResult> operation)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(released, this);
            if (busy) throw new InvalidOperationException("禁止从回调重入设备。");
            busy = true;
            try { return operation(); }
            finally { busy = false; }
        }
    }

    public void Release()
    {
        lock (gate)
        {
            if (released) return;
            released = true;
            baseline = Current = null;
            reports.Dispose();
        }
    }

    public void Dispose() => Release();
}
