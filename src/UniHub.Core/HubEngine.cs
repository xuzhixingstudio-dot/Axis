using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.Core;

public sealed partial class HubEngine : IDisposable
{
    private readonly Lock gate = new();
    private readonly TimeProvider clock;
    private readonly ControlBudget budget;
    private readonly ITimer telemetry;
    private readonly ITimer displayTimer;
    private readonly ImmutableDictionary<string, Device> baseline;
    private readonly Dictionary<string, HandleState> previous = [];
    private readonly HashSet<(string, CapabilityId, byte?)> mismatches = [];
    private volatile ImmutableDictionary<string, long> epochs = ImmutableDictionary<string, long>.Empty;
    private HubSnapshot state;
    private bool disposed;

    public HubEngine(HubSnapshot initial, ImmutableDictionary<string, Device> baseline, TimeProvider clock)
    {
        foreach (var device in initial.Devices.Values)
            if (device.Find<DeclarativeControls>() is { } controls && !ControlPolicy.Valid(controls))
                throw new ArgumentException("Unapproved declarative schema.", nameof(initial));
        state = initial;
        this.baseline = baseline;
        this.clock = clock;
        budget = new(clock);
        var period = TimeSpan.FromMilliseconds(state.TelemetryIntervalMs);
        telemetry = clock.CreateTimer(_ => Sample(), null, period, period);
        displayTimer = clock.CreateTimer(_ => Expire(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public HubSnapshot Pull()
    {
        lock (gate)
        {
            Expire();
            return state;
        }
    }

    public Reply Execute(HubCommand command, CancellationToken token = default)
    {
        // Invalidate even writers already waiting on the lock if a fault and re-verification intervene.
        var submitted = epochs;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            token.ThrowIfCancellationRequested();
            Expire();
            if (command is Write { Change: SetControl } queued &&
                submitted.GetValueOrDefault(queued.DeviceId) != epochs.GetValueOrDefault(queued.DeviceId))
                return Result(Outcome.Locked);
            return command switch
            {
                PullMacros m => MacroOperation(m.DeviceId, null),
                WriteMacroSlot m => MacroOperation(m.DeviceId, m),
                Write w => Result(Apply(w)),
                SetMaintenance m => Maintenance(m),
                SetReleased r => Release(r),
                SetCompetitive c => Competitive(c.Enabled),
                SetPolicyConfig p => Policy(p.Enabled),
                ApplyScene s => StartScene(s.SceneId),
                RevertScene => EndScene(),
                RestoreBaseline => Restore(),
                ResolveDisplay d => Resolve(d.Confirm),
                ConfirmDisplaySizeMode when preview?.Size != null => Resolve(true),
                RevertDisplaySizeMode when preview?.Size != null => Resolve(false),
                SetColorway c => Result(Paint(c)),
                _ => Result(Outcome.Invalid)
            };
        }
    }

    private Reply Result(Outcome status = Outcome.Applied) => new(status, state, []);
    private void Store(Device device) => state = state with { Devices = state.Devices.SetItem(device.Id, device) };
    private void Store(Device device, Slot slot) =>
        Store(device with { Capabilities = device.Capabilities.SetItem(slot.Value.Id, slot) });

    private Outcome Paint(SetColorway change)
    {
        if (!state.Devices.TryGetValue(change.DeviceId, out var device)) return Outcome.NotFound;
        if (change.Colorway != null && !device.AvailableColorways.Any(o => o.Key == change.Colorway)) return Outcome.Invalid;
        Store(Colorways.Resolve(device, null, change.Colorway));
        return Outcome.Applied;
    }

    private Outcome Apply(Write write)
    {
        if (write.Change is SetDisplayTuning tuning && Enum.IsDefined(tuning.Field))
            write = write with { Change = new SetVcp((byte)tuning.Field, tuning.Value) };
        if (write.Change is SetDisplayPicturePreset preset && Enum.IsDefined(preset.Preset))
            write = write with { Change = new SetVcp(0xE0, (int)preset.Preset) };
        if (!state.Devices.TryGetValue(write.DeviceId, out var device) ||
            !device.Capabilities.TryGetValue(write.Change.Id, out var slot)) return Outcome.NotFound;
        if (!device.Connected) return Outcome.Disconnected;
        if (device.Handle != HandleState.Acquired || slot.Access != Access.ReadWrite ||
            slot.Health != Health.Healthy || slot.Tier != 1) return Outcome.Locked;
        if (preview != null && (write.Change is SetDisplaySizeMode ||
            preview.Size != null && slot.Value is DisplayTopology or DisplayDdc)) return Outcome.Locked;
        var (status, value) = CapabilityRules.Evaluate(slot.Value, write.Change);
        if (status != Outcome.Applied || value is null) return status;
        if (write.Change is SetControl c && !budget.Admit(device.Id, c.OperationId)) return Outcome.RateLimited;

        byte? code = (write.Change as SetVcp)?.Code;
        if (mismatches.Remove((device.Id, slot.Value.Id, code)))
        {
            if (value is DeclarativeControls)
                epochs = epochs.SetItem(device.Id, epochs.GetValueOrDefault(device.Id) + 1);
            Degrade(write);
            return Outcome.ReadbackMismatch;
        }
        if (slot.Value is DisplayTopology before && value is DisplayTopology after &&
            !RestorePlan.SameLayout(after.Layout, before.Layout))
            BeginPreview(device.Id, before.Layout);
        if (write.Change is SetDisplaySizeMode && slot.Value is DisplayDdc monitor)
        {
            preview = new(device.Id, null, clock.GetTimestamp(), monitor.Items[0xFF]);
            state = state with { SizePreviewDevice = device.Id, DisplayConfirmationDeadline = clock.GetUtcNow() + DisplayTimeout };
            displayTimer.Change(DisplayTimeout, Timeout.InfiniteTimeSpan);
        }
        if (value is GameAudio game && write.Change is SetInzoneMicrophone mic &&
            device.Find<AudioRouting>() is { } audio && audio.Endpoints.GetValueOrDefault(mic.EndpointId) is { Capture: true } endpoint)
        {
            var updated = endpoint with { Volume = mic.Gain ?? endpoint.Volume, Muted = mic.Muted ?? endpoint.Muted };
            var routing = audio with { Endpoints = audio.Endpoints.SetItem(mic.EndpointId, updated) };
            device = device with { Capabilities = device.Capabilities.SetItem(audio.Id, device.Capabilities[audio.Id] with { Value = routing }) };
        }
        if (value is AudioRouting ports && device.Find<GameAudio>() is { MicrophoneId: { } id } settings &&
            ports.Endpoints.GetValueOrDefault(id) is { } input)
        {
            var updated = settings with { Gain = input.Volume, Muted = input.Muted };
            device = device with { Capabilities = device.Capabilities.SetItem(settings.Id, device.Capabilities[settings.Id] with { Value = updated }) };
        }
        Store(device, slot with { Value = value });
        return Outcome.Applied;
    }

    private void Degrade(Write failed)
    {
        var device = state.Devices[failed.DeviceId];
        var slot = device.Capabilities[failed.Change.Id];
        if (failed.Change is SetVcp v && slot.Value is DisplayDdc ddc)
        {
            var locked = ddc.Items[v.Code] with { Access = Access.Read, Health = Health.Degraded };
            Store(device, slot with { Value = ddc with { Items = ddc.Items.SetItem(v.Code, locked) } });
        }
        else Store(device, slot with { Access = Access.Read, Health = Health.Degraded });
    }

    private Reply Maintenance(SetMaintenance command)
    {
        if (command.VendorKey is { } vendor)
        {
            if (!state.Devices.Values.Any(d => d.VendorKey == vendor)) return Result(Outcome.NotFound);
            var keys = state.MaintenanceVendors;
            state = state with { MaintenanceVendors = command.Enabled ? keys.Add(vendor) : keys.Remove(vendor) };
        }
        else state = state with { GlobalMaintenance = command.Enabled };

        if (preview != null && (state.GlobalMaintenance ||
            state.MaintenanceVendors.Contains(state.Devices[preview.DeviceId].VendorKey))) Resolve(false);
        foreach (var d in state.Devices.Values)
        {
            if (state.GlobalMaintenance || state.MaintenanceVendors.Contains(d.VendorKey))
            {
                previous.TryAdd(d.Id, d.Handle);
                Store(d with { Handle = HandleState.Maintenance });
            }
            else if (previous.Remove(d.Id, out var saved)) Store(d with { Handle = saved });
        }
        return Result();
    }

    private Reply Release(SetReleased command)
    {
        if (!state.Devices.TryGetValue(command.DeviceId, out var d)) return Result(Outcome.NotFound);
        if (d.Handle == HandleState.Maintenance) return Result(Outcome.Locked);
        if (command.Released && preview?.DeviceId == d.Id) Resolve(false);
        Store(state.Devices[d.Id] with { Handle = command.Released ? HandleState.Released : HandleState.Acquired });
        return Result();
    }

    private Reply Policy(bool enabled)
    {
        foreach (var d in state.Devices.Values)
        {
            if (d.Find<AudioRouting>() is not { } routing) continue;
            var slot = d.Capabilities[CapabilityId.AudioRouting];
            Store(d, slot with { Value = routing with { PolicyConfigEnabled = enabled } });
        }
        return Result();
    }

    private Reply Competitive(bool enabled)
    {
        if (state.Competitive != enabled)
        {
            state = state with { Competitive = enabled };
            var interval = TimeSpan.FromMilliseconds(state.TelemetryIntervalMs);
            telemetry.Change(interval, interval);
        }
        return Result();
    }

    private void Sample()
    {
        lock (gate)
        {
            if (disposed) return;
            foreach (var device in state.Devices.Values)
            {
                if (!device.Connected || device.Handle != HandleState.Acquired ||
                    device.Find<Telemetry>() is not { } t) continue;
                Store(device, device.Capabilities[CapabilityId.Telemetry] with
                {
                    Value = t with { Samples = t.Samples + 1 }
                });
            }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            displayTimer.Dispose();
            telemetry.Dispose();
        }
    }
}
