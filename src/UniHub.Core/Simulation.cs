using UniHub.Shared;

namespace UniHub.Core;

// Sandbox inputs are deliberately absent from IHubIpcClient.
public sealed partial class HubEngine
{
    public void SimulateConnection(string id, bool connected)
    {
        lock (gate)
        {
            if (!connected && preview?.DeviceId == id) Resolve(false);
            Store(state.Devices[id] with { Connected = connected });
        }
    }

    public void FailNextReadback(string id, CapabilityId capability, byte? code = null)
    {
        lock (gate)
        {
            if (capability == CapabilityId.DisplayDdc && code == null)
                throw new ArgumentException("Select one VCP.", nameof(code));
            mismatches.Add((id, capability, code));
        }
    }

    public void ObserveExternalVolume(string id, string endpoint, int volume)
    {
        if (volume is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(volume));
        lock (gate)
        {
            var device = state.Devices[id];
            var slot = device.Capabilities[CapabilityId.AudioRouting];
            var routing = (AudioRouting)slot.Value;
            var observed = routing.Endpoints[endpoint] with { Volume = volume };
            Store(device, slot with { Value = routing with { Endpoints = routing.Endpoints.SetItem(endpoint, observed) } });
        }
    }

    public bool VerifyControls(string id, DeclarativeControls independentReadback)
    {
        lock (gate)
        {
            var d = state.Devices[id];
            if (!d.Connected || d.Handle != HandleState.Acquired ||
                d.Find<DeclarativeControls>() is not { } expected || !ControlPolicy.Valid(independentReadback) ||
                independentReadback.Items.Length != expected.Items.Length ||
                !expected.Items.All(c => independentReadback.Items.Any(r =>
                    r.OperationId == c.OperationId && r.Kind == c.Kind && r.Value == c.Value))) return false;
            var slot = d.Capabilities[CapabilityId.DeclarativeControls];
            if (slot.Health != Health.Degraded) return false;
            Store(d, slot with { Access = Access.ReadWrite, Health = Health.Healthy });
            return true;
        }
    }
}
