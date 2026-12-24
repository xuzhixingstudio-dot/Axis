using UniHub.Shared;

namespace UniHub.UI;

internal enum Accessory { Other, Lighting, Keys, Cooler, Panel }

internal static class UiPolicy
{
    internal static string TelemetryText(Metric metric) => metric.Status is { Length: > 0 } status
        ? Loc.Reported(status) : $"{metric.Value.ToString("F" + metric.Decimals)} {metric.Unit}".TrimEnd();

    internal static bool ProfessionalPointer(Device d) => d.Category == DeviceCategory.Pointer && d.Find<PointerPro>() != null;

    internal static bool SleepingPointer(Device d) => d is { Category: DeviceCategory.Pointer, Connected: true } &&
        d.Find<PointerPro>() is { ReceiverOnline: true, MouseSleeping: true };

    // A receiver can expose audio routes without a radio link. Only readings from the headset prove it is awake.
    internal static string? Pending(Device d)
    {
        if (!d.Connected) return d.Category == DeviceCategory.Keyboard ? Loc.ConnectKeyboard.Text : Loc.Offline.Text;
        if (SleepingPointer(d)) return Loc.ReceiverSleeping.Text;
        if (d.Category == DeviceCategory.Pointer && d.Find<Dpi>() == null)
            return ProfessionalPointer(d) ? Loc.ReadFailed.Text : Loc.DpiUnavailable.Text;
        if (d is { Category: DeviceCategory.Audio, HeadsetConnected: false }) return Loc.ReceiverWaiting.Text;
        if (d.Category == DeviceCategory.Audio && !d.Capabilities.Values.Any(s => s.Value is Battery or Anc or AudioBalance or AutoPowerOff or Sidetone or AmbientSound))
            return Loc.ReadbackUnavailable.Text;
        if (d.Find<KeyboardMatrix>() is { Keys.IsDefaultOrEmpty: true }) return Loc.NoKeyDataYet.Text;
        if (d.Find<PointerPro>() is { Rotation: null, Tracking: null, Sensitivity: null, Buttons.IsDefaultOrEmpty: true })
            return Loc.ReadFailed.Text;
        return d.Capabilities.IsEmpty ? Loc.ReadbackUnavailable.Text : null;
    }

    internal static PointerBinding? Binding(PointerPro? pro, PointerButton button, bool shift) =>
        pro is { Buttons.IsDefaultOrEmpty: false } ? pro.Buttons.FirstOrDefault(b => b.Button == button && b.Shift == shift) : null;

    internal static Endpoint[] Playback(AudioRouting routing) => [.. routing.Endpoints.Values.Where(e => !e.Capture).OrderBy(e => e.Label)];
    internal static bool ProtectedOutput(Endpoint? port) => port is { Capture: false, DefaultSwitchRestriction: not null };

    internal static bool RequiresApproval(ScreenAction action) =>
        action is ScreenAction.Off or ScreenAction.Standby or ScreenAction.Hdmi or ScreenAction.SwitchInput;

    internal static string Power(DisplayNetworkControl tv) => tv.Status.Split('·', 2, StringSplitOptions.TrimEntries)[0];
    internal static bool HasWakeAddress(DisplayNetworkControl tv) => !string.IsNullOrWhiteSpace(tv.Mac);
    internal static bool PanelOff(DisplayNetworkControl tv) => Power(tv) is "Screen Off" or "Off";
    internal static bool Standby(DisplayNetworkControl tv) => Power(tv) is "Standby" or "Active Standby" or "Suspend" or "Power Off";

    // Live may only report the HID collections. Never infer the device from its localized caption.
    internal static Accessory Form(Device device)
    {
        if (device.Category != DeviceCategory.Deck) return Accessory.Other;
        if (device.Find<Lighting>() != null) return Accessory.Lighting;
        if (device.Find<DeckControls>() != null) return Accessory.Keys;
        if (device.Find<HidSummary>() is not { Collections.IsDefaultOrEmpty: false } hid) return Accessory.Other;
        if (hid.Collections.Any(c => c is { Page: 1, Usage: 6 })) return Accessory.Keys;
        // The cooler exposes a duplex control channel and a larger streaming channel on the same usage.
        return hid.Collections.Length == 2 && hid.Collections.Select(c => (c.Page, c.Usage)).Distinct().Count() == 1
            && hid.Collections.Any(c => c.InputBytes > 0 && c.InputBytes == c.OutputBytes)
            && hid.Collections.Any(c => c.OutputBytes > c.InputBytes)
            ? Accessory.Cooler : Accessory.Panel;
    }

    internal static bool NeedsSetup(HubSnapshot snapshot, bool dismissed)
    {
        if (dismissed || snapshot.Live is not { Unified: true } live) return false;
        if (!live.DaemonConnected) return true;
        static bool Missing(string source) => source.Split('·', StringSplitOptions.TrimEntries)
            .Any(part => part is "ElevationRequired" or "PawnIoNotRunning" or "PawnIOUnavailable" or "PawnIoReadUnavailable");
        return live.Unavailable.Any(Missing) || !snapshot.Devices.Values.Any(d => d.Category == DeviceCategory.System
            && d.Connected && d.Find<Telemetry>() is { } t && !Missing(t.Source)
            && t.Metrics.Any(m => m.Key is "cpu.tctl" or "tctl" or "cpu.power" or "package" or "vrm" or "pch" || m.Key.StartsWith("fan.", StringComparison.Ordinal)));
    }

    internal static string Conflicts(Device d, HubSnapshot snapshot)
    {
        if (!d.Connected || d.Handle != HandleState.Acquired || string.IsNullOrWhiteSpace(d.VendorKey)) return "";
        bool locked = d.Find<Lighting>() is { CanTakeOver: true } or { SupportsEffects: true, EffectsWritable: false }
            || d.Find<DeckControls>()?.Connection == "VendorActive"
            || d.Capabilities.Count > 0 && d.Capabilities.Values.All(s => s.Access == Access.Read);
        return locked ? string.Join(", ", snapshot.Conflicts.Where(c => string.Equals(c.VendorKey, d.VendorKey, StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Process).Distinct(StringComparer.OrdinalIgnoreCase)) : "";
    }

    // Sandbox-only simulation. Re-evaluate the current inventory on every reload, without invoking live IPC.
    internal static ProtocolOverview Simulate(IEnumerable<Device> devices)
    {
        var inventory = devices.Where(d => d.Category != DeviceCategory.Session).ToArray();
        int exact = inventory.Count(d => !d.AvailableColorways.IsDefaultOrEmpty || d.DetectedColorway != null);
        int unknown = inventory.Count(d => d.AvailableColorways.IsDefaultOrEmpty && d.DetectedColorway == null && d.Capabilities.IsEmpty);
        int family = inventory.Length - exact - unknown;
        return new([new("mock.devices", false, inventory.Length, exact), new("mock.capabilities", true,
            inventory.SelectMany(d => d.Capabilities.Keys).Distinct().Count(), family)], [], exact, family, unknown, false);
    }
}
