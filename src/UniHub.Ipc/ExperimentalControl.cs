using System.Collections.Immutable;
using UniHub.Shared;
using static UniHub.Shared.ExperimentalOperation;

namespace UniHub.Ipc;

public sealed partial class LiveControlledHubClient
{
    private readonly IExperimentalPeripheralSource? experiments;
    private readonly Lock experimentGate = new();
    private readonly Dictionary<string, ExperimentalEntry> entries = [];
    private readonly Dictionary<string, (ExperimentalPendingConfirm Window, ITimer Timer)> pending = [];
    private readonly Dictionary<string, (string Code, int? Target, int? Actual)> notices = [];
    private readonly HashSet<string> observedGrants = [];
    private readonly HashSet<string> externalLocks = [];
    private bool experimentalUnavailable;
    internal TimeProvider ExperimentClock { get; init; } = TimeProvider.System;
    private static readonly TimeSpan WindowLength = TimeSpan.FromSeconds(15);

    private static string? ExperimentalId(HubCommand command) => command switch
    {
        GrantExperimentalConsent c => c.DeviceId,
        RevokeExperimentalConsent c => c.DeviceId,
        ApplyExperimentalChange c => c.DeviceId,
        ConfirmExperimentalChange c => c.DeviceId,
        RevertExperimentalChange c => c.DeviceId,
        RecoverExperimentalChange c => c.DeviceId,
        DismissExperimentalRecovery c => c.DeviceId,
        RetryExperimentalRead c => c.DeviceId,
        _ => null
    };

    private static bool Identified(ExperimentalReading? r) =>
        r is { Reviewed: true, Fingerprint: { VendorId: 0x046D, ProductId: > 0, DeviceIdentityHash.Length: 64 } f }
        && f.DeviceIdentityHash.All(char.IsAsciiHexDigit) && !string.IsNullOrWhiteSpace(f.FirmwareVersion)
        && !string.IsNullOrWhiteSpace(f.AppVersion) && !string.IsNullOrWhiteSpace(r.Connection);

    private static bool Matches(ExperimentalEntry e, ExperimentalReading? r) =>
        Identified(r) && e.Consent is { } g && g.DeviceId == r!.DeviceId &&
        g.Fingerprint == r.Fingerprint && e.Connection == r.Connection;

    // Other safety-state writers may have recorded a failure since startup.
    // Observe their locks, never call TryClear or save to their ledger.
    private bool CheckSafety(string id)
    {
        if (persistence == null) return true;
        try
        {
            if (persistence.LoadLocks() is { } locks && !locks.Any(x => x.Device == id)) return true;
        }
        catch (Exception) { }
        externalLocks.Add(id);
        return false;
    }

    private bool Faulted(string id) => experimentalUnavailable || stateUnavailable || externalLocks.Contains(id) ||
        failed.Any(f => f.Device == id) || raw.Devices.GetValueOrDefault(id)?.Capabilities.Values
            .Any(s => s.Health != Health.Healthy) == true;

    private bool Available(string id) =>
        id.StartsWith("peripheral/logitech/", StringComparison.Ordinal) &&
        raw.Devices.GetValueOrDefault(id) is { Connected: true, VendorKey: "logitech",
            Category: DeviceCategory.Pointer, Handle: HandleState.Acquired } d &&
        d.Capabilities.Values.All(s => s.Access == Access.Read) &&
        Handle(id, d.VendorKey) == HandleState.Acquired &&
        Handle(id[..id.LastIndexOf('/')], d.VendorKey) == HandleState.Acquired;

    private ImmutableArray<ExperimentalOperation> Operations(string id, ExperimentalReading? r)
    {
        if (!Identified(r) || r!.DeviceId != id || !Available(id) || r.Conflict || !r.HostMode) return [];
        if (!raw.Devices.TryGetValue(id, out var d)) return [];
        return [.. new[] { LogitechDpi, LogitechPollingRate }.Where(op =>
            r.Current(op) is int n && r.Supports(op, n) &&
            (op == LogitechDpi ? d.Find<Dpi>() != null : d.Find<PollingRate>() != null))];
    }

    private static ExperimentalRecoveryNotice? Recovery(ExperimentalEntry entry) =>
        entry.Undo is { } u ? new(entry.DeviceId, u.Name, u.Operation,
            u.Previous.ToString(), u.Applied.ToString()) : null;

    private ImmutableDictionary<string, ExperimentalDeviceState>? ExperimentalStates()
    {
        if (experiments == null) return null;
        lock (experimentGate)
        {
            var observations = experiments.Observations;
            var result = ImmutableDictionary.CreateBuilder<string, ExperimentalDeviceState>();
            foreach (var id in observations.Keys.Union(entries.Keys).ToArray())
            {
                var r = observations.GetValueOrDefault(id);
                var entry = entries.GetValueOrDefault(id) ?? new(id);
                if (r == null && entry.Undo == null && entry.Fault == null && entry.Consent == null) continue;
                bool granted = Matches(entry, r);
                if (granted) observedGrants.Add(id);
                // An empty first inventory is normal. Once seen, losing the identity
                // invalidates the grant even if a cached slot later reappears.
                else if (entry.Consent != null && (r != null || observedGrants.Contains(id)))
                {
                    observedGrants.Remove(id);
                    entries[id] = entry = entry with { Consent = null };
                    Save(entry);
                }
                var ops = Operations(id, r);
                if (granted) ops = [.. ops.Where(entry.Consent!.Operations.Contains)];
                var window = pending.GetValueOrDefault(id).Window;
                var notice = notices.GetValueOrDefault(id);
                bool need = !granted && (entry.Connection != null || !Identified(r) ||
                    entries.Keys.Any(k => k != id && k.StartsWith(id[..(id.LastIndexOf('/') + 1)], StringComparison.Ordinal)));
                bool locked = Faulted(id) || entry.Fault != null;
                bool foreignUndo = entry.Undo != null && entry.Undo.Fingerprint != r?.Fingerprint;
                var state = new ExperimentalDeviceState(id, ops.Length > 0 && !locked, granted, r?.Conflict == true,
                    locked, need, need ? "IdentityChanged" : null, ops, window,
                    window == null ? Recovery(entry) : null,
                    experimentalUnavailable ? "Storage" : notice.Code ?? (entry.Fault != null ? "Mismatch" :
                        foreignUndo ? "OtherIdentity" : null));
                result[id] = state;
                experiments.BindPanel(state, r, notice.Target, notice.Actual);
            }
            return result.Count == 0 ? null : result.ToImmutable();
        }
    }

    private bool Save(ExperimentalEntry entry)
    {
        if (experimentalUnavailable) return false;
        try { experiments!.Save(entry); }
        catch (Exception) { experimentalUnavailable = true; return false; }
        entries[entry.DeviceId] = entry;
        return true;
    }

    private Reply ExperimentalCommand(string id, HubCommand command, CancellationToken token)
    {
        lock (experimentGate)
        {
            var result = experiments == null || string.IsNullOrWhiteSpace(id) ? Outcome.Locked :
                RunExperiment(id, command, token);
            var info = notices.GetValueOrDefault(id);
            return new(result, Snapshot(), [])
            {
                Message = result != Outcome.Applied && info.Target is int target
                    ? $"目标 {target} · 实际 {info.Actual?.ToString() ?? "未知"} · 尚未确认恢复" : null
            };
        }
    }

    private Outcome RunExperiment(string id, HubCommand command, CancellationToken token)
    {
        var entry = entries.GetValueOrDefault(id) ?? new(id);
        var window = pending.GetValueOrDefault(id).Window;
        Outcome Finish(ExperimentalEntry next)
        {
            if (!Save(next)) return Outcome.Locked;
            notices.Remove(id);
            return Outcome.Applied;
        }

        if (command is RevokeExperimentalConsent)
        {
            if (entry.Consent == null && window == null) return Outcome.Locked;
            var result = window == null ? Outcome.Applied : UndoExperiment(id);
            var revoked = entries[id] with { Consent = null, Connection = null };
            entries[id] = revoked;
            return Save(revoked) ? result : Outcome.Locked;
        }
        if (window != null)
        {
            if (command is RevertExperimentalChange revert && revert.DeadlineUtc == window.DeadlineUtc &&
                revert.Operation == window.Operation) return UndoExperiment(id);
            if (command is not ConfirmExperimentalChange keep || keep.DeadlineUtc != window.DeadlineUtc ||
                keep.Operation != window.Operation || ExperimentClock.GetUtcNow() >= window.DeadlineUtc)
                return Outcome.Locked;
            if (Finish(entry with { Undo = null }) != Outcome.Applied) return Outcome.Locked;
            EndWindow(id);
            return Outcome.Applied;
        }
        if (command is DismissExperimentalRecovery dismiss && entry.Undo?.Operation == dismiss.Operation)
            return Finish(entry with { Undo = null });
        if (command is RecoverExperimentalChange restore && entry.Undo?.Operation == restore.Operation)
            return UndoExperiment(id);
        if (command is not (GrantExperimentalConsent or ApplyExperimentalChange or RetryExperimentalRead))
            return Outcome.Locked;

        var seen = experiments!.Observations.GetValueOrDefault(id);
        bool Guard() => !token.IsCancellationRequested && !frozen && Available(id) && !Faulted(id);
        if (!Guard() || seen is not { Conflict: false } || !Identified(seen)) return Outcome.Locked;
        if (command is RetryExperimentalRead)
        {
            if (entry.Fault is not { } fault || Fresh(id, seen, Guard) is not { } verified ||
                !Operations(id, verified).Contains(fault)) return Outcome.Locked;
            bool original = entry.Undo is { } u && u.Fingerprint == verified.Fingerprint &&
                verified.Current(u.Operation) == u.Previous;
            return Finish(entry with { Fault = null, Undo = original ? null : entry.Undo });
        }
        if (entry.Fault != null) return Outcome.Locked;
        if (command is GrantExperimentalConsent grant)
        {
            if (grant.Fingerprint != seen.Fingerprint || grant.Operations.IsDefaultOrEmpty ||
                grant.Operations.Distinct().Count() != grant.Operations.Length ||
                Fresh(id, seen, Guard) is not { } actual ||
                !grant.Operations.All(Operations(id, actual).Contains)) return Outcome.Locked;
            return Finish(entry with { Consent = new(id, grant.Fingerprint, grant.Operations, ExperimentClock.GetUtcNow()),
                Connection = actual.Connection });
        }
        if (command is not ApplyExperimentalChange edit || entry.Undo != null ||
            !Matches(entry, seen) || edit.Fingerprint != seen.Fingerprint || edit.Connection != seen.Connection ||
            !entry.Consent!.Operations.Contains(edit.Operation) || !Operations(id, seen).Contains(edit.Operation) ||
            Fresh(id, seen, Guard) is not { } fresh || !Operations(id, fresh).Contains(edit.Operation) ||
            fresh.Current(edit.Operation) is not int previous) return Outcome.Locked;
        if (!fresh.Supports(edit.Operation, edit.Target) || previous == edit.Target) return Outcome.Invalid;

        // Journal before SET. Even a kill between SET and GET leaves only a question at startup.
        if (!raw.Devices.TryGetValue(id, out var mouse)) return Outcome.Locked;
        var undo = new ExperimentalUndo(edit.Fingerprint, mouse.Model, edit.Operation, previous, edit.Target);
        entry = entry with { Undo = undo };
        if (!Save(entry)) return Outcome.Locked;
        var written = WriteExperiment(entry, fresh, edit.Target, Guard);
        if (written is Outcome.Invalid or Outcome.Locked)
            Save(entry with { Undo = null }); // driver proved SET was never attempted
        if (written != Outcome.Applied) return written;
        notices.Remove(id);
        var deadline = ExperimentClock.GetUtcNow() + WindowLength;
        var confirm = new ExperimentalPendingConfirm(id, edit.Operation, previous.ToString(), edit.Target.ToString(), deadline);
        var timer = ExperimentClock.CreateTimer(_ =>
        {
            lock (experimentGate)
                if (ReferenceEquals(pending.GetValueOrDefault(id).Window, confirm)) UndoExperiment(id);
        }, null, WindowLength, Timeout.InfiniteTimeSpan);
        pending.Add(id, (confirm, timer));
        return Outcome.Applied;
    }

    private ExperimentalReading? Fresh(string id, ExperimentalReading expected, Func<bool> guard)
    {
        if (!CheckSafety(id)) return null;
        ExperimentalReading? r;
        try { r = guard() ? experiments!.ReadCurrent(id, guard) : null; }
        catch (Exception) { r = null; }
        if (!Identified(r) || r!.DeviceId != id || r.Fingerprint != expected.Fingerprint || r.Connection != expected.Connection)
        {
            if (entries.TryGetValue(id, out var entry) && entry.Consent != null)
                Save(entry with { Consent = null });
            return null;
        }
        return !r.Conflict && guard() ? r : null;
    }

    private Outcome WriteExperiment(ExperimentalEntry entry, ExperimentalReading fresh, int target, Func<bool> guard)
    {
        var id = entry.DeviceId;
        var op = entry.Undo!.Operation;
        if (!guard() || !CheckSafety(id)) return Outcome.Locked;
        Outcome result;
        int? actual;
        try { (result, actual) = experiments!.Apply(fresh, op, target, guard); }
        catch (Exception) { (result, actual) = (Outcome.ReadbackMismatch, null); }
        if (actual is int n && fresh.Supports(op, n)) PublishExperimentalValue(id, op, n);
        if (result == Outcome.Applied && actual == target) return result;
        if (result is Outcome.Locked or Outcome.Invalid) return result; // rejected before SET
        notices[id] = ("Mismatch", target, actual);
        Save(entry with { Fault = op });
        return Outcome.ReadbackMismatch;
    }

    // Publish the independently observed number immediately, preserving the
    // original access, health and tier even in the reply to a failed change.
    private void PublishExperimentalValue(string id, ExperimentalOperation op, int actual)
    {
        lock (sync)
        {
            if (!raw.Devices.TryGetValue(id, out var device)) return;
            if (op == LogitechDpi && device.Find<Dpi>() is { } dpi)
                Update(id, dpi with { Stages = [actual], ActiveIndex = 0, Range = new(actual, actual, 1) });
            if (op == LogitechPollingRate && device.Find<PollingRate>() is { } rate)
                Update(id, rate with { Hz = actual });
        }
    }

    private void EndWindow(string id)
    {
        if (pending.Remove(id, out var previous)) previous.Timer.Dispose();
    }

    private Outcome UndoExperiment(string id)
    {
        // Consume the timer first. Failure becomes a notice, never a retry queue.
        EndWindow(id);
        var entry = entries[id];
        var undo = entry.Undo!;
        var seen = experiments!.Observations.GetValueOrDefault(id);
        bool Guard() => Available(id) && !Faulted(id);
        if (entry.Fault != null) return Outcome.Locked;
        notices[id] = ("Unconfirmed", undo.Previous, null);
        if (!Guard() || seen is not { Conflict: false } || !Matches(entry, seen) ||
            entry.Consent!.Fingerprint != undo.Fingerprint || !entry.Consent.Operations.Contains(undo.Operation) ||
            Fresh(id, seen, Guard) is not { } fresh || !Operations(id, fresh).Contains(undo.Operation) ||
            !fresh.Supports(undo.Operation, undo.Previous)) return Outcome.Locked;
        int? current = fresh.Current(undo.Operation);
        notices[id] = ("Unconfirmed", undo.Previous, current);
        if (current != undo.Applied)
        {
            if (current is int value) PublishExperimentalValue(id, undo.Operation, value);
            return Outcome.Locked;
        }
        var result = WriteExperiment(entry, fresh, undo.Previous, Guard);
        if (result != Outcome.Applied) return result;
        if (!Save(entry with { Undo = null })) return Outcome.Locked;
        notices.Remove(id);
        return Outcome.Applied;
    }

    private bool RollbackExperimentsForLeave()
    {
        lock (experimentGate)
        {
            bool ok = true;
            foreach (var id in pending.Keys.ToArray()) ok &= UndoExperiment(id) == Outcome.Applied;
            return ok;
        }
    }
}
