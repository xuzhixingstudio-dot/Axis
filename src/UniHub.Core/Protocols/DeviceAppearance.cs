using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.Core.Protocols;

/// <summary>
/// Joins three sources into one finish per device: pack declarations, what the adapter detected, and the user's
/// saved choice. The host maps a live device to its fingerprint, so neither this class nor the UI knows a brand.
/// </summary>
public sealed class DeviceAppearance(DevicePackLoader loader, ColorwayStore store,
    Func<Device, HardwareFingerprint?> identify) : IDeviceAppearance
{
    private readonly Lock gate = new();
    private readonly Dictionary<HardwareFingerprint, ColorwaySet?> declared = [];
    private ProtocolMatcher? matcher;
    private ImmutableDictionary<string, string>? choices;

    public HubSnapshot Decorate(HubSnapshot snapshot)
    {
        lock (gate)
        {
            choices ??= store.Load();
            var devices = snapshot.Devices.ToBuilder();
            foreach (var device in snapshot.Devices.Values)
            {
                var set = Declared(device);
                if (set != null || device.DetectedColorway != null || !device.AvailableColorways.IsEmpty)
                    devices[device.Id] = Colorways.Resolve(device, set, choices.GetValueOrDefault(device.Id));
            }
            return snapshot with { Devices = devices.ToImmutable() };
        }
    }

    public Outcome Choose(Device device, string? colorway)
    {
        lock (gate)
        {
            if (colorway != null && !device.AvailableColorways.Any(o => o.Key == colorway)) return Outcome.Invalid;
            choices ??= store.Load();
            var next = colorway == null ? choices.Remove(device.Id) : choices.SetItem(device.Id, colorway);
            if (next == choices) return Outcome.Applied;
            if (!store.TrySave(next)) return Outcome.Locked;
            choices = next;
            return Outcome.Applied;
        }
    }

    public void Reload()
    {
        lock (gate)
        {
            matcher = null;
            choices = null;
            declared.Clear();
        }
    }

    private ColorwaySet? Declared(Device device)
    {
        if (identify(device) is not { } fingerprint) return null;
        if (declared.TryGetValue(fingerprint, out var set)) return set;
        matcher ??= new(loader.Load());
        return declared[fingerprint] = matcher.Colorways(fingerprint);
    }
}
