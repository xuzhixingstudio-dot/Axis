using System.Text.RegularExpressions;
using UniHub.Shared;

namespace UniHub.UI;

internal enum Accessory { Other, Lighting, Keys, Cooler, Panel }

[Flags]
internal enum BoardSensorPresence { None = 0, Cpu = 1, Board = 2, Fan = 4, Pump = 8 }
internal enum BoardSource { None, Service, Connected, Local, Stale, Disconnected }
internal readonly record struct BoardTelemetryState(BoardSource Source, BoardSensorPresence Fresh, bool ServiceWarning)
{
    internal bool HasReadings => Fresh != BoardSensorPresence.None;
    internal bool Warning => Source is BoardSource.Stale or BoardSource.Disconnected;
}

internal static class UiPolicy
{
    // Match complete channel IDs, never translated labels or the first value with a matching unit.
    // Anchoring also excludes limits, drive sensors and GPU channels nested under a board prefix.
    const RegexOptions SensorOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    static readonly Regex CpuTemperature = new(
        @"\A(?:(?:cpu\.)?(?:tctl|tdie|ccd\.?[0-9]+(?:\.tdie)?)|cpu\.(?:pkg|package|core)|board\.cpu\.(?:tdie|package|core))\z", SensorOptions);
    static readonly Regex BoardTemperature = new(
        @"\A(?:board\.(?:temp(?:erature)?|ite\.temp|cpu|aux|auxtin|peci)|" +
        @"(?:board\.(?:temp\.)?)?(?:motherboard|vrm(?:\.mos)?|pch|chipset|system)(?:\.?temp(?:erature)?)?)(?:\.?[0-9]+)?\z", SensorOptions);
    static readonly Regex BoardSpeed = new(
        @"\A(?:(?:board|cpu|system|chassis)\.)?(fan|pump)(?:\.?[0-9]+|\.chipset|\.ez)?(?:\.?rpm)?\z", SensorOptions);

    static BoardSensorPresence Sensor(Metric metric)
    {
        if (metric.Unit is "°C" or "C" && metric.Value is > -30 and < 125 && string.IsNullOrEmpty(metric.Status))
        {
            if (CpuTemperature.IsMatch(metric.Key)) return BoardSensorPresence.Cpu;
            if (BoardTemperature.IsMatch(metric.Key)) return BoardSensorPresence.Board;
        }
        // Zero is a measured speed too. Some adapters annotate it with a stopped-fan status.
        if (string.Equals(metric.Unit, "RPM", StringComparison.OrdinalIgnoreCase) && metric.Value is >= 0 and < 65535 &&
            (string.IsNullOrEmpty(metric.Status) || metric.Value == 0 && metric.Status.StartsWith("0 RPM", StringComparison.Ordinal)) &&
            BoardSpeed.Match(metric.Key) is { Success: true } match)
            return match.Groups[1].Value.Equals("pump", StringComparison.OrdinalIgnoreCase) ? BoardSensorPresence.Pump : BoardSensorPresence.Fan;
        return BoardSensorPresence.None;
    }

    // Only the background collector stamps Samples with a monotonic timestamp.
    // Local adapters and the sandbox use a sample counter instead.
    static bool Stale(Device device, Telemetry data, LiveStatus? live, long now) =>
        !device.Connected || device.Handle != HandleState.Acquired || live?.StaleSince != null ||
        live?.DaemonConnected == true && (data.Samples <= 0 || data.Samples > now ||
            TimeProvider.System.GetElapsedTime(data.Samples, now) >= TimeSpan.FromSeconds(3));

    internal static BoardTelemetryState BoardTelemetry(HubSnapshot snapshot, long now)
    {
        var live = snapshot.Live;
        bool warning = live != null && Loc.SetupAttention(live.ServiceState, live.DaemonConnected);
        var fresh = BoardSensorPresence.None;
        bool cached = false;
        foreach (var device in snapshot.Devices.Values)
        {
            if (device.Category != DeviceCategory.System || device.Find<Telemetry>() is not { Metrics.IsDefaultOrEmpty: false } data) continue;
            // A failed probe can degrade the entire slot while another sensor still reports valid data.
            var found = BoardSensorPresence.None;
            foreach (var metric in data.Metrics) found |= Sensor(metric);
            if (Stale(device, data, live, now)) cached |= found != BoardSensorPresence.None;
            else fresh |= found;
        }
        var source = fresh != BoardSensorPresence.None ? live switch
        {
            { DaemonConnected: true, ServiceState: DaemonServiceState.Running } => BoardSource.Service,
            { DaemonConnected: true } => BoardSource.Connected,
            _ => BoardSource.Local
        } : cached ? BoardSource.Stale : warning ? BoardSource.Disconnected : BoardSource.None;
        return new(source, fresh, warning);
    }

    internal static Metric? SummaryTemperature(Device device, LiveStatus? live, long now)
    {
        if (device.Find<Telemetry>() is not { Metrics.IsDefaultOrEmpty: false } data) return null;
        if (device.Category != DeviceCategory.System) return data.Metrics.FirstOrDefault(m => m.Unit == "°C");
        if (Stale(device, data, live, now)) return null;
        Metric? cpu = null, board = null;
        foreach (var metric in data.Metrics)
        {
            switch (Sensor(metric))
            {
                case BoardSensorPresence.Cpu:
                    if (metric.Key is "cpu.tctl" or "tctl") return metric;
                    cpu ??= metric;
                    break;
                case BoardSensorPresence.Board:
                    board ??= metric;
                    break;
            }
        }
        return cpu ?? board;
    }

    internal static bool TelemetryOnlyGpu(Device d) => d.Category == DeviceCategory.Gpu &&
        d.Find<Telemetry>() != null && d.Find<FanCurve>() == null && d.Find<GpuPowerLimit>() == null;

    // Select from one device at a time. Relative power and board watts are distinct readings.
    internal static Metric? Temperature(Device? d) => d?.Category switch
    {
        DeviceCategory.Gpu => MetricFor(d, "core", "temperature"),
        DeviceCategory.System => MetricFor(d, "cpu.tctl", "tctl"),
        _ => null
    };

    internal static Metric? PowerReading(Device? d) => d?.Category switch
    {
        DeviceCategory.Gpu => MetricFor(d, "board", "powerPercent"),
        DeviceCategory.System => MetricFor(d, "cpu.power", "package"),
        _ => null
    };

    static Metric? MetricFor(Device d, string preferred, string fallback) =>
        d.Find<Telemetry>() is { } t ? t.Metrics.FirstOrDefault(m => m.Key == preferred)
            ?? t.Metrics.FirstOrDefault(m => m.Key == fallback) : null;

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

    // Optional sensors and service availability belong in diagnostics, never a setup prompt.
    internal static bool NeedsSetup(HubSnapshot snapshot, bool dismissed) => false;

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

// Kept with the other portable rules: the test project links UiPolicy.cs without loading WinUI.
internal sealed record FirstScreenPolicy(Device[] Primary, Device[] Discovered, Device[] Other, bool AddTv)
{
    // The simulator has a working TV but intentionally stores no network address.
    internal static bool HiddenTv(HubSnapshot state, Device d) => d.Find<DisplayNetworkControl>() is { } tv &&
        (!d.Connected || tv.NeedsPairing || string.IsNullOrWhiteSpace(tv.Ip) &&
            (state.Live != null || tv.Input == null && tv.Volume == null));

    internal static bool IdentificationOnly(Device d) => d.Connected && d.Handle == HandleState.Acquired &&
        d.HeadsetConnected != false && d.Capabilities.Values.All(s => s.Value is HidSummary);

    internal static string Name(Device d)
    {
        if (!string.IsNullOrWhiteSpace(d.FriendlyName)) return Loc.DeviceLabel(d.FriendlyName.Trim());
        if (!IdentificationOnly(d) || !System.Text.RegularExpressions.Regex.IsMatch(d.Model, @"[\da-fA-F]{4}:[\da-fA-F]{4}$"))
            return Loc.Reported(d.Model);
        return d.Category switch
        {
            DeviceCategory.Pointer => Loc.Mouse.Text,
            DeviceCategory.Keyboard => Loc.KeyboardRail.Text,
            _ => Loc.DesktopAccessory.Text
        };
    }

    internal static bool ValidDpi(Dpi dpi) =>
        !dpi.Stages.IsDefaultOrEmpty && dpi.ActiveIndex >= 0 && dpi.ActiveIndex < dpi.Stages.Length;

    static bool Usable(Slot slot, bool write)
    {
        if (slot.Health != Health.Healthy || slot.Value is HidSummary) return false;
        if (write && (slot.Access != Access.ReadWrite || slot.Tier > 1 && slot.Value is not (FanCurve or GpuPowerLimit))) return false;
        return slot.Value switch
        {
            DisplayDdc dd => dd.Items.Values.Any(v => v.Health == Health.Healthy && (!write || v.Access == Access.ReadWrite)),
            Telemetry t => !t.Metrics.IsDefaultOrEmpty,
            AudioRouting a => a.Endpoints.Values.Any(e => !e.ReadbackFailed),
            Dpi dpi => ValidDpi(dpi),
            _ => true
        };
    }

    internal static bool CanAdjust(HubSnapshot state, Device d, CapabilityId id) =>
        d.CanControlNow && state.Live?.ReadOnly != true && !state.GlobalMaintenance && !state.MaintenanceVendors.Contains(d.VendorKey)
        && !UiPolicy.SleepingPointer(d) && d.Capabilities.TryGetValue(id, out var slot) && Usable(slot, true);

    internal static bool CanView(HubSnapshot state, Device d) => d.CanReadNow && !UiPolicy.SleepingPointer(d) &&
        d.Capabilities.Values.Any(s => Usable(s, false) && !(s.Value is Telemetry && state.Live?.StaleSince != null));

    internal static FirstScreenPolicy Create(HubSnapshot state)
    {
        var devices = state.Devices.Values.Where(d => d.Category != DeviceCategory.Session).ToArray();
        var visible = devices.Where(d => !HiddenTv(state, d)).OrderBy(d => d.Category).ThenBy(d => d.Id, StringComparer.Ordinal).ToArray();
        var ready = visible.Where(d => CanView(state, d))
            .OrderByDescending(d => d.Capabilities.Keys.Any(id => CanAdjust(state, d, id))).ToArray();
        // Never infer physical identity from a vendor, a translated name or two equal model numbers.
        static (bool Grouped, string Key) Key(Device d) =>
            string.IsNullOrWhiteSpace(d.PhysicalGroupKey) ? (false, d.Id) : (true, d.PhysicalGroupKey);
        var primary = ready.DistinctBy(Key).ToArray();
        var groups = primary.Select(Key).ToHashSet();
        var discovered = visible.Where(d => IdentificationOnly(d) && !groups.Contains(Key(d))).DistinctBy(Key).ToArray();
        // Keep alternate interfaces and released devices reachable for manual recovery.
        var other = visible.Where(d => !IdentificationOnly(d) && !primary.Contains(d)).ToArray();
        return new(primary, discovered, other, devices.Length != visible.Length);
    }

    internal static string Select(HubSnapshot state, string? requested = null)
    {
        if (requested != null && state.Devices.TryGetValue(requested, out var d) && d.Category != DeviceCategory.Session &&
            !HiddenTv(state, d) && !IdentificationOnly(d)) return d.Id;
        return Create(state).Primary.FirstOrDefault()?.Id ?? "";
    }

    internal static string Readiness(HubSnapshot state, bool volume, bool brightness, bool readOnly)
    {
        if (readOnly || state.Live?.ReadOnly == true) return Loc.ViewingOnly.Text;
        if (state.Live == null) return Loc.TrySimulation.Text;
        if (state.GlobalMaintenance) return Loc.AllDevicesUnderMaintenance.Text;
        if (volume || brightness)
            return Loc.ReadyToAdjust.Format(volume && brightness ? Loc.VolumeAndBrightness.Text :
                volume ? Loc.Volume.Text : Loc.DesktopBrightnessLabel.Text);
        var screen = Create(state);
        if (screen.Primary.Any(d => d.Capabilities.Keys.Any(id => id is not (CapabilityId.DisplayDdc or CapabilityId.AudioRouting)
            && CanAdjust(state, d, id)))) return Loc.ReadySettings.Text;
        if (screen.Primary.Length > 0) return Loc.ReadyReadings.Text;
        return screen.Discovered.Length > 0 ? Loc.DiscoveryHint.Text : Loc.WaitingForHardware.Text;
    }
}
