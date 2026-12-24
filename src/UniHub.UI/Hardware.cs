namespace UniHub.UI;

// What counts as a change. Every pull builds new immutable collections, so records are compared by content, and readings that
// move with each sample are left to the live values.
public sealed partial class MainWindow
{
    static bool SameWorld(HubSnapshot a, HubSnapshot b) => ReferenceEquals(a, b) ||
        a.ActiveScene == b.ActiveScene && a.Competitive == b.Competitive && a.GlobalMaintenance == b.GlobalMaintenance &&
        a.SizePreviewDevice == b.SizePreviewDevice && a.DisplayConfirmationDeadline == null == (b.DisplayConfirmationDeadline == null) &&
        a.MaintenanceVendors.SetEquals(b.MaintenanceVendors) && a.Conflicts.SequenceEqual(b.Conflicts) && a.Scenes.Length == b.Scenes.Length &&
        SameLive(a.Live, b.Live) && a.Devices.Count == b.Devices.Count &&
        a.Devices.All(p => b.Devices.TryGetValue(p.Key, out var other) && SameDevice(p.Value, other));

    static bool SameLive(LiveStatus? a, LiveStatus? b) => a is null || b is null ? a is null && b is null :
        a.ServiceState == b.ServiceState && a.DaemonConnected == b.DaemonConnected && a.ReadOnly == b.ReadOnly && a.DisplayRollbackFailed == b.DisplayRollbackFailed && a.RuleError == b.RuleError &&
        a.Protocols == b.Protocols && a.Unavailable.SequenceEqual(b.Unavailable) && a.Rules.SequenceEqual(b.Rules) && a.Diagnostics.SequenceEqual(b.Diagnostics);

    static bool SameDevice(Device? a, Device? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null || a.Handle != b.Handle || a.Connected != b.Connected || a.Model != b.Model || a.Label != b.Label ||
            a.Colorway != b.Colorway || a.ColorwaySource != b.ColorwaySource || !a.AvailableColorways.SequenceEqual(b.AvailableColorways) ||
            !a.Details.SequenceEqual(b.Details) || a.Capabilities.Count != b.Capabilities.Count) return false;
        foreach (var (key, slot) in b.Capabilities)
            if (!a.Capabilities.TryGetValue(key, out var before) || slot.Access != before.Access || slot.Health != before.Health || slot.Tier != before.Tier ||
                !SameCapability(before.Value, slot.Value)) return false;
        return true;
    }

    static bool SameCapability(Capability before, Capability after) => ReferenceEquals(before, after) || (before, after) switch
    {
        (Telemetry a, Telemetry b) => a.Source == b.Source && a.Metrics.FirstOrDefault(m => m.Key == "limit") == b.Metrics.FirstOrDefault(m => m.Key == "limit") &&
            a.Metrics.Select(m => (m.Key, m.Status)).SequenceEqual(b.Metrics.Select(m => (m.Key, m.Status))),
        (AudioRouting a, AudioRouting b) => a.DefaultEndpoint == b.DefaultEndpoint && a.CommunicationsEndpoint == b.CommunicationsEndpoint &&
            a.PolicyConfigEnabled == b.PolicyConfigEnabled && EqualMap(a.Endpoints, b.Endpoints),
        (DisplayTopology a, DisplayTopology b) => SameValues(a, b) && a.Outputs.SequenceEqual(b.Outputs),
        (DisplayDdc a, DisplayDdc b) => a.ReadError == b.ReadError && a.Diagnostics.SequenceEqual(b.Diagnostics) && a.Items.Count == b.Items.Count &&
            a.Items.Values.All(v => b.Items.TryGetValue(v.Code, out var x) && x with { Options = v.Options } == v),
        (PlatformNetwork a, PlatformNetwork b) => a with { Links = b.Links } == b && a.Links.SequenceEqual(b.Links),
        (FanCurve a, FanCurve b) => SameFans(a, b),
        (RapidTrigger a, RapidTrigger b) => a.SocdEnabled == b.SocdEnabled && a.Settings.SameValues(b.Settings),
        (PollingRate a, PollingRate b) => a.Hz == b.Hz && a.Options.SequenceEqual(b.Options),
        (DeclarativeControls a, DeclarativeControls b) => a.Items.Length == b.Items.Length && a.Items.Zip(b.Items).All(p => p.First with { Options = p.Second.Options } == p.Second),
        _ => before == after || SameValues(before, after)
    };

    static bool SameFans(FanCurve a, FanCurve b) => a.Warning == b.Warning && a.TemperatureRange == b.TemperatureRange && a.TemperatureTarget == b.TemperatureTarget &&
        a.Channels.Length == b.Channels.Length && a.Channels.Zip(b.Channels).All(p => SameChannel(p.First, p.Second));
    static bool SameChannel(FanChannel? a, FanChannel? b) => a is null || b is null ? a is null && b is null :
        a with { Curve = b.Curve } == b && (a.Curve.IsDefaultOrEmpty ? b.Curve.IsDefaultOrEmpty : !b.Curve.IsDefaultOrEmpty && a.Curve.SequenceEqual(b.Curve));
}
