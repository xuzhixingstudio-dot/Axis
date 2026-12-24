using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.Adapter.LogitechHidpp;

public sealed record WriteResult(Outcome Outcome, int Target, int? Actual, Snapshot State);

public sealed class Driver : IDisposable
{
    private readonly IReports reports;
    private readonly Func<byte, CapabilityId, bool>? authorize;
    private readonly Func<bool>? readGuard;
    private readonly ushort? experimentalProduct;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly Dictionary<byte, Snapshot> current = [];
    private readonly Dictionary<(byte, CapabilityId), string> faults = [];
    private int software = Random.Shared.Next(8, 16);

    internal Driver(Link link, IReports reports, Func<byte, CapabilityId, bool>? authorize = null,
        Func<bool>? readGuard = null, ushort? experimentalProduct = null)
    {
        Link = link;
        this.reports = reports;
        this.experimentalProduct = experimentalProduct;
        this.authorize = readGuard == null || experimentalProduct != null ? authorize : null;
        this.readGuard = readGuard;
    }

    public Link Link { get; }
    public bool Released => lifetime.IsCancellationRequested;

    public async Task<ImmutableArray<Snapshot>> ScanAsync(CancellationToken token = default)
    {
        var slots = ImmutableArray.CreateBuilder<Snapshot>();
        foreach (byte slot in Probe.Indices(Link)) slots.Add(await PullAsync(slot, token));
        return slots.ToImmutable();
    }

    public Task<Snapshot> PullAsync(byte slot, CancellationToken token = default) =>
        PullCoreAsync(slot, null, token);

    public Task<Snapshot> RetryAsync(byte slot, CapabilityId capability, CancellationToken token = default)
    {
        if (capability is not (CapabilityId.Dpi or CapabilityId.PollingRate))
            throw new ArgumentOutOfRangeException(nameof(capability));
        return PullCoreAsync(slot, capability, token);
    }

    private async Task<Snapshot> PullCoreAsync(byte slot, CapabilityId? retry, CancellationToken token)
    {
        if (!Probe.Indices(Link).Contains(slot)) throw new ArgumentOutOfRangeException(nameof(slot));
        await gate.WaitAsync(token);
        try
        {
            ObjectDisposedException.ThrowIf(Released, this);
            current.Remove(slot);
            var request = ForSlot(slot, token);
            var state = await Probe.DiscoverAsync(request, slot, readGuard != null);
            if (state.Presence != Presence.Awake) return state;
            state = state with { Power = await ReadPowerAsync(request, state, readGuard != null) };
            if (state.Features.TryGetValue(Codec.Dpi, out byte dpi))
            {
                try
                {
                    int count = (await request(dpi, 0, []))[0];
                    var sensors = ImmutableArray.CreateBuilder<Sensor>();
                    for (int i = 0; i < count; i++)
                        sensors.Add(await ReadSensorAsync(request, dpi, (byte)i));
                    state = state with { Sensors = sensors.ToImmutable() };
                }
                catch (Exception ex) when (readGuard == null && Unavailable(ex))
                {
                    state = state with { Unavailable = state.Unavailable.Add(CapabilityId.Dpi) };
                }
            }
            if (state.Features.TryGetValue(state.RateFeature, out byte rate))
            {
                try { state = state with { Polling = await ReadRateAsync(request, state.RateFeature, rate) }; }
                catch (Exception ex) when (readGuard == null && Unavailable(ex))
                {
                    state = state with { Unavailable = state.Unavailable.Add(CapabilityId.PollingRate) };
                }
            }
            if (experimentalProduct is ushort product)
                state = state with { Identity = await ExperimentalIdentity.ReadAsync(request, product, state) };
            if (retry == CapabilityId.Dpi && !state.Sensors.IsEmpty ||
                retry == CapabilityId.PollingRate && state.Polling != null)
                faults.Remove((slot, retry.Value));
            return Store(state);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or TimeoutException)
        {
            return Failure(slot, ex);
        }
        finally { gate.Release(); }
    }

    // A nonstandard report period or incomplete DPI list cannot authorize a write.
    // A link error, in contrast, must invalidate the entire slot.
    private static bool Unavailable(Exception ex) => ex is InvalidDataException or
        ProtocolException { Error: Error.Unsupported or Error.InvalidFunction };

    private static async Task<Power?> ReadPowerAsync(Request request, Snapshot state, bool strict)
    {
        foreach (ushort feature in new ushort[] { Codec.Unified, Codec.Status, Codec.Voltage })
        {
            if (!state.Features.TryGetValue(feature, out byte index)) continue;
            try
            {
                byte[] first = await request(index, 0, []);
                return feature == Codec.Unified
                    ? Codec.Battery(feature, await request(index, 1, []), (first[1] & 2) != 0)
                    : Codec.Battery(feature, first);
            }
            catch (ProtocolException ex) when (!strict && ex.Error is (Error.Unsupported or Error.InvalidFunction))
            {
                // Try the next advertised battery feature. Never estimate percent from voltage.
            }
        }
        return null;
    }

    private static async Task<Sensor> ReadSensorAsync(Request request, byte index, byte sensor)
    {
        var options = Codec.DpiChoices(sensor, await request(index, 1, [sensor]));
        int dpi = Codec.CurrentDpi(sensor, await request(index, 2, [sensor]));
        var result = new Sensor(sensor, dpi, options);
        if (!result.Supports(dpi)) throw new InvalidDataException("Current DPI outside reported choices.");
        return result;
    }

    private async Task<PollingRate> ReadRateAsync(Request request, ushort feature, byte index)
    {
        byte function = feature == Codec.Rate ? (byte)0 : (byte)1;
        var options = Codec.RateOptions(feature, await request(index, function, []));
        int hz = Codec.Hertz(feature, (await request(index, (byte)(function + 1), []))[0]);
        if (!options.Contains(hz)) throw new InvalidDataException("Current rate outside reported mask.");
        return new(hz, options, Link.ToString());
    }

    private Snapshot Store(Snapshot state)
    {
        byte slot = state.DeviceIndex;
        Access Permission(CapabilityId id) => !faults.ContainsKey((slot, id)) && authorize?.Invoke(slot, id) == true
            ? Access.ReadWrite : Access.Read;
        var warnings = state.Unavailable.Select(id => $"{id} 读数不可用")
            .Concat(faults.Where(f => f.Key.Item1 == slot).Select(f => f.Value));
        string warning = string.Join(" · ", warnings);
        return current[slot] = state with
        {
            DpiAccess = state.Sensors.IsEmpty ? Access.Read : Permission(CapabilityId.Dpi),
            RateAccess = state.Polling == null ? Access.Read : Permission(CapabilityId.PollingRate),
            Warning = warning.Length == 0 ? null : warning
        };
    }

    private static Snapshot Failure(byte slot, Exception ex)
    {
        var error = (ex as ProtocolException)?.Error;
        var presence = error switch
        {
            Error.UnknownDevice => Presence.Empty,
            Error.ResourceError or Error.HostUnavailable => Presence.SleepingOrUnreachable,
            Error.Unsupported => Presence.Unsupported,
            _ => ex is TimeoutException ? Presence.Timeout : Presence.Failed
        };
        return new(slot, presence) { Error = error, Warning = ex is ProtocolException ? ex.Message : presence.ToString() };
    }

    public Task<WriteResult> WriteDpiAsync(Snapshot baseline, byte sensor, int dpi, CancellationToken token = default) =>
        ApplyAsync(baseline, sensor, dpi, token);

    public Task<WriteResult> WriteRateAsync(Snapshot baseline, SetPollingRate change, CancellationToken token = default) =>
        ApplyAsync(baseline, null, change.Hz, token);

    private async Task<WriteResult> ApplyAsync(Snapshot state, byte? sensor, int target, CancellationToken token)
    {
        byte slot = state.DeviceIndex;
        bool dpi = sensor.HasValue;
        var capability = dpi ? CapabilityId.Dpi : CapabilityId.PollingRate;
        ushort feature = dpi ? Codec.Dpi : state.RateFeature;
        bool attempted = false;
        await gate.WaitAsync(token);
        try
        {
            ObjectDisposedException.ThrowIf(Released, this);
            if (!current.TryGetValue(slot, out var stored) || !ReferenceEquals(stored, state) ||
                (dpi ? state.DpiAccess : state.RateAccess) != Access.ReadWrite ||
                authorize?.Invoke(slot, capability) != true)
                return new(Outcome.Locked, target, null, stored ?? new(slot, Presence.Failed));
            if (dpi ? sensor!.Value >= state.Sensors.Length || !state.Sensors[sensor.Value].Supports(target)
                    : !state.Polling!.Options.Contains(target))
                return new(Outcome.Invalid, target, null, state);

            // Recheck the physical mapping and current setting before using a dynamic feature index.
            current.Remove(slot);
            var request = ForSlot(slot, token);
            byte index = state.Features[feature];
            if (await Probe.FindAsync(request, feature) != index)
                throw new InvalidDataException("Feature index changed.");
            if (experimentalProduct is ushort product && (state.Identity is not { HostMode: true } ||
                await ExperimentalIdentity.ReadAsync(request, product, state) != state.Identity))
                return new(Outcome.Locked, target, null, state with { Identity = null });
            int prior = dpi ? state.Sensors[sensor!.Value].Current : state.Polling!.Hz;
            byte read = feature == Codec.Rate ? (byte)1 : (byte)2;
            int actual;
            if (sensor is byte s)
            {
                var fresh = await ReadSensorAsync(request, index, s);
                state = state with { Sensors = state.Sensors.SetItem(s, fresh) };
                actual = fresh.Current;
                if (!fresh.Supports(target)) return new(Outcome.Invalid, target, actual, Store(state));
            }
            else
            {
                var fresh = await ReadRateAsync(request, feature, index);
                state = state with { Polling = fresh };
                actual = fresh.Hz;
                if (!fresh.Options.Contains(target)) return new(Outcome.Invalid, target, actual, Store(state));
            }
            if (experimentalProduct != null && actual == target)
                return new(Outcome.Invalid, target, actual, Store(state));
            if (actual != prior || authorize?.Invoke(slot, capability) != true)
                return new(Outcome.Locked, target, actual, Store(state));

            byte[] payload = sensor is byte id ? [id, (byte)(target >> 8), (byte)target]
                : [Codec.RateCode(feature, target)];
            attempted = true;
            faults[(slot, capability)] = $"{capability} 目标 {target}，实际未知，请重新读取";
            await request(index, (byte)(read + 1), payload);
            byte[] verification = await request(index, read, sensor is byte n ? [n] : []);
            if (sensor is byte k)
            {
                actual = Codec.CurrentDpi(k, verification);
                var updated = state.Sensors[k] with { Current = actual };
                state = state with { Sensors = state.Sensors.SetItem(k, updated) };
            }
            else
            {
                actual = Codec.Hertz(feature, verification[0]);
                state = state with { Polling = state.Polling! with { Hz = actual } };
            }
            if (experimentalProduct is ushort verifiedProduct &&
                await ExperimentalIdentity.ReadAsync(request, verifiedProduct, state) != state.Identity)
                return new(Outcome.ReadbackMismatch, target, null, state with { Identity = null });
            if (target != actual)
            {
                faults[(slot, capability)] = $"{capability} 目标 {target}，实际 {actual}，已降为只读";
                return new(Outcome.ReadbackMismatch, target, actual, Store(state));
            }
            faults.Remove((slot, capability));
            return new(Outcome.Applied, target, actual, Store(state));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or TimeoutException)
        {
            var failure = Failure(slot, ex);
            if (attempted) failure = failure with { Warning = faults[(slot, capability)] + " · " + failure.Warning };
            return new(Outcome.Disconnected, target, null, failure);
        }
        finally { gate.Release(); }
    }

    private Request ForSlot(byte slot, CancellationToken token) => async (index, function, data) =>
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(1));
        var request = Codec.Encode(slot, index, function, (byte)(8 + (software++ & 7)), data, reports.LongRequests);
        try
        {
            timeout.Token.ThrowIfCancellationRequested();
            if (readGuard?.Invoke() == false) throw new OperationCanceledException("HID++ access revoked.");
            timeout.Token.ThrowIfCancellationRequested();
            await reports.SendAsync(request, timeout.Token);
            while (true)
            {
                timeout.Token.ThrowIfCancellationRequested();
                var input = await reports.ReceiveAsync(timeout.Token);
                timeout.Token.ThrowIfCancellationRequested();
                if (Codec.Decode(request, input) is byte[] payload) return payload;
                if (readGuard != null) throw new InvalidDataException("Unexpected HID++ reply.");
            }
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !Released && !token.IsCancellationRequested)
        {
            throw new TimeoutException("HID++ request timed out.");
        }
    };

    public void Release()
    {
        if (Interlocked.Exchange(ref released, 1) != 0) return;
        try { lifetime.Cancel(); }
        finally { reports.Dispose(); }
    }

    private int released;
    public void Dispose() => Release();
}
