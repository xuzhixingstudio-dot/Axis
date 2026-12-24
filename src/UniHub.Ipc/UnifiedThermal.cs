using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.Ipc;

public sealed partial class UnifiedLiveHubClient
{
    private readonly Guid owner = Guid.NewGuid();
    private volatile ImmutableHashSet<string> owned = [];
    // A null channel is the independent GPU power override.
    private readonly HashSet<(string Device, int? Channel)> overrides = [];
    private Timer? heartbeat;
    private int sending;

    private async Task Renew()
    {
        if (disposed || daemon == null || Interlocked.Exchange(ref sending, 1) != 0) return;
        try
        {
            var reply = await daemon.ExecuteAsync(new ThermalRequest(owner, null)).ConfigureAwait(false);
            if (!reply.Success) Interlocked.Exchange(ref heartbeat, null)?.Dispose();
        }
        finally { Volatile.Write(ref sending, 0); }
    }

    private async Task<Reply> Thermal(Write write)
    {
        if (daemon == null || readOnly) return new(Outcome.Locked, current!, [write]);
        await thermal.WaitAsync().ConfigureAwait(false);
        try { return await ApplyThermal(write).ConfigureAwait(false); }
        finally { thermal.Release(); }
    }

    private async Task<Reply> ApplyThermal(Write write)
    {
        if (write.Change is not RestoreAuto && (!Online ||
            current!.Devices.GetValueOrDefault(write.DeviceId) is not { Handle: HandleState.Acquired, Connected: true }))
            return new(Outcome.Locked, current!, [write]);
        var result = await daemon!.ExecuteAsync(new ThermalRequest(owner, write)).ConfigureAwait(false);
        var id = write.DeviceId;
        if (write.Change is RestoreAuto restore)
        {
            if (result.Success)
            {
                overrides.RemoveWhere(x => x.Device == id && (restore.Index == null || x.Channel == restore.Index));
                if (!overrides.Any(x => x.Device == id)) owned = owned.Remove(id);
            }
        }
        else if (result.Success || result.Outcome is Outcome.ReadbackMismatch or Outcome.Disconnected)
        {
            overrides.Add((id, FanIndex(write.Change)));
            owned = owned.Add(id);
        }
        if (owned.Count == 0 || disposed || result.Outcome == Outcome.Disconnected)
        {
            heartbeat?.Dispose();
            heartbeat = null;
        }
        else heartbeat ??= new(state => _ = Renew(), null, 1000, 1000);
        lock (publish)
        {
            serviceRevision++;
            if (result.Outcome == Outcome.Disconnected)
                service = DaemonViewClient.Expired(service, result.Message ?? "热控连接中断");
            else if (Online && result.State.Devices.TryGetValue(id, out var actual) && actual.Find<FanCurve>() != null)
                service = service! with { Devices = service.Devices.SetItem(id, actual) };
        }
        return result with { State = Publish(Online ? id : null), Skipped = result.Success ? [] : [write] };
    }
}
