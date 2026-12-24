#if HIDPP_PROBE
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Reflection;
using UniHub.Core;
using UniHub.Ipc;
using UniHub.Shared;
using Hidpp = UniHub.Adapter.LogitechHidpp;

namespace UniHub.Host;

internal sealed partial class PeripheralSource : IExperimentalPeripheralSource
{
    private readonly Lock sourceGate = new();
    private sealed record Target(Candidate Candidate, Hidpp.ReadOnlyReceiver Receiver, byte Slot,
        Device Card, ExperimentalReading Reading);
    private readonly ConcurrentDictionary<string, Target> collecting = new();
    private volatile ImmutableDictionary<string, Target> targets = ImmutableDictionary<string, Target>.Empty;
    private readonly ExperimentalConsentStore store = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UniHub"));
    private static readonly string? AppVersion = typeof(PeripheralSource).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

    public ImmutableDictionary<string, ExperimentalReading> Observations =>
        targets.ToImmutableDictionary(p => p.Key, p => p.Value.Reading);

    public ImmutableArray<ExperimentalEntry> Load() => [.. store.Load().Select(e =>
        new ExperimentalEntry(e.DeviceId, e.Consent, e.Connection, e.Change is { } c ?
            new(c.Fingerprint, c.Name, c.Operation, c.Previous, c.Applied) : null, e.Fault))];

    public void Save(ExperimentalEntry entry) => store.Save(new(entry.DeviceId, entry.Consent, entry.Connection,
        entry.Undo is { } u ? new(u.Fingerprint, u.Name, u.Operation, u.Previous, u.Applied) : null, entry.Fault));

    // The downloaded manager may still have its version suffix.
    private static bool MemoryManagerActive()
    {
        bool active = false;
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    string name = process.ProcessName;
                    active |= name.Equals("OMM", StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith("OnboardMemoryManager", StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith("Onboard Memory Manager", StringComparison.OrdinalIgnoreCase);
                }
                catch (InvalidOperationException) { } // process exited
            }
        }
        return active;
    }

    private static ExperimentalReading Reading(Candidate c, string id, Hidpp.Snapshot s)
    {
        var connection = string.Join("/", c.Ports.Select(p => p.Arrival));
        var fp = AppVersion is { Length: > 0 } version ?
            s.Identity?.Fingerprint(c.Ports[0].Endpoint.Pid, s.DeviceIndex, c.Key, version) : null;
        var sensor = s.Sensors.Length == 1 ? s.Sensors[0] : null;
        var rate = s.Features.ContainsKey(0x8061) ? null : s.Polling;
        return new(id, fp, connection, s.Identity != null, false, sensor?.Current, sensor?.Choices ?? [],
            rate?.Hz, rate?.Options ?? []) { HostMode = s.Identity?.HostMode == true };
    }

    private void Observe(Candidate c, Hidpp.ReadOnlyReceiver receiver, Device card, Hidpp.Snapshot s)
    {
        var id = "peripheral/" + card.Id;
        if (s.Identity == null && !targets.ContainsKey(id)) return;
        collecting[id] = new(c, receiver, s.DeviceIndex, card, Reading(c, id, s));
    }

    public ExperimentalReading? ReadCurrent(string id, Func<bool> admitted) =>
        Exchange(id, admitted, null, null, 0).Reading;

    public (Outcome Outcome, int? Actual) Apply(ExperimentalReading baseline, ExperimentalOperation operation,
        int target, Func<bool> admitted)
    {
        var result = Exchange(baseline.DeviceId, admitted, baseline, operation, target);
        return (result.Outcome, result.Actual);
    }

    private (ExperimentalReading? Reading, Outcome Outcome, int? Actual) Exchange(string id,
        Func<bool> admitted, ExperimentalReading? baseline, ExperimentalOperation? operation, int value)
    {
        lock (sourceGate)
        {
            if (!targets.TryGetValue(id, out var t) || t.Reading.Conflict || !admitted() ||
                baseline != null && (baseline.Connection != t.Reading.Connection ||
                    baseline.Fingerprint != t.Reading.Fingerprint)) return (null, Outcome.Locked, null);
            var c = t.Candidate;
            using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var gate = new DesktopSession.PeripheralGate(c.Vendor,
                _ => !budget.IsCancellationRequested && admitted() && SessionAgent.LocalSession.Unlocked(),
                () => c.Ports.All(p => Arrival(p.Path) == p.Arrival), () => DetectConflicts(c.Vendor));
            FileStream? Pipe(int length) => c.Ports.FirstOrDefault(p => p.Endpoint.InputBytes == length) is { } port
                ? new FileStream(port.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite, 1,
                    FileOptions.Asynchronous) : null;
            try
            {
                var result = t.Receiver.InspectOrChangeAsync(t.Slot, () => gate.Check(id),
                    () => Pipe(7), () => Pipe(20), budget.Token, operation,
                    operation is { } op ? baseline?.Current(op) ?? 0 : 0, value,
                    identity => baseline != null && AppVersion != null &&
                        identity.Fingerprint(c.Ports[0].Endpoint.Pid, t.Slot, c.Key, AppVersion) == baseline.Fingerprint)
                    .GetAwaiter().GetResult();
                var reading = Reading(c, id, result.State);
                targets = targets.SetItem(id, t with { Reading = reading });
                return (reading, result.Outcome, result.Actual);
            }
            catch (Exception)
            {
                targets = targets.SetItem(id, t with { Reading = t.Reading with
                    { Fingerprint = null, Reviewed = false, Conflict = gate.Warning != null } });
                throw;
            }
        }
    }

    // WinUI and IPC both reference Shared only for this contract. Bind the
    // concrete local commands to this exact snapshot at the composition root.
    public void BindPanel(ExperimentalDeviceState state, ExperimentalReading? reading, int? target, int? actual)
    {
        UI.MainWindow.BindExperimental(state, new(
            reading?.Fingerprint, reading?.Dpi, reading?.DpiRanges ?? [], reading?.Hertz, reading?.Rates ?? [],
            reading is { Reviewed: true, HostMode: false }, target, actual,
            (op, value) => new ApplyExperimentalChange(state.DeviceId, reading!.Fingerprint!, reading.Connection, op, value),
            () => new RetryExperimentalRead(state.DeviceId)));
    }
}
#endif
