using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using UniHub.Shared;

namespace UniHub.Core;

[method: JsonConstructor]
public readonly record struct CapabilityLock(string DeviceId, CapabilityId Capability);
[method: JsonConstructor]
public readonly record struct VcpLock(string DeviceId, byte Code);

public sealed record PersistedState
{
    [JsonRequired] public int Version { get; init; } = 1;
    [JsonRequired] public ImmutableHashSet<CapabilityLock> DegradedCapabilities { get; init; } = [];
    [JsonRequired] public ImmutableHashSet<VcpLock> DegradedVcps { get; init; } = [];
    // Opaque summaries by stable setting path. They never grant access or trigger a write.
    public ImmutableDictionary<string, string> BaselineOverrides { get; init; } = ImmutableDictionary<string, string>.Empty;
    public string? FirstBaselineSummary { get; init; }
    public FloatingHudPosition? FloatingHudPosition { get; init; }

    [JsonConverter(typeof(ThemeConverter))]
    public string Theme { get; init => field = ThemeIds.Normalize(value); } = ThemeIds.Light;

    // Ignore an unknown preference without discarding the safety ledger.
    private sealed class ThemeConverter : JsonConverter<string>
    {
        public override bool HandleNull => true;
        public override string Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String) return ThemeIds.Normalize(reader.GetString());
            reader.Skip();
            return ThemeIds.Light;
        }

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
            => writer.WriteStringValue(value);
    }

    [JsonIgnore] public bool RequiresVerification { get; internal init; }

    // A healthy Pull, an absent device or an empty DDC inventory cannot clear a previous fault.
    public PersistedState CaptureLocks(HubSnapshot snapshot)
    {
        var capabilities = DegradedCapabilities.ToBuilder();
        var vcps = DegradedVcps.ToBuilder();
        foreach (var device in snapshot.Devices.Values)
        foreach (var slot in device.Capabilities.Values)
        {
            if (slot.Health == Health.Degraded) capabilities.Add(new(device.Id, slot.Value.Id));
            if (slot.Value is DisplayDdc ddc)
                foreach (var vcp in ddc.Items.Values)
                    if (vcp.Health == Health.Degraded) vcps.Add(new(device.Id, vcp.Code));
        }
        return this with { DegradedCapabilities = capabilities.ToImmutable(), DegradedVcps = vcps.ToImmutable() };
    }

    // Apply before handing the initial snapshot to a writer. Never upgrade an existing permission.
    public HubSnapshot ApplyLocks(HubSnapshot snapshot)
    {
        var devices = snapshot.Devices.ToBuilder();
        foreach (var device in snapshot.Devices.Values)
        {
            var slots = device.Capabilities.ToBuilder();
            foreach (var (id, original) in device.Capabilities)
            {
                var slot = original;
                if (RequiresVerification || DegradedCapabilities.Contains(new(device.Id, id)))
                    slot = slot with { Access = Access.Read, Health = Health.Degraded };
                if (slot.Value is DisplayDdc ddc)
                {
                    var items = ddc.Items.ToBuilder();
                    foreach (var (code, vcp) in ddc.Items)
                    {
                        if (DegradedVcps.Contains(new(device.Id, code)))
                            items[code] = vcp with { Access = Access.Read, Health = Health.Degraded };
                        else if (slot.Access == Access.Read && vcp.Access != Access.Read)
                            items[code] = vcp with { Access = Access.Read };
                    }
                    slot = slot with { Value = new DisplayDdc(items.ToImmutable()) };
                }
                slots[id] = slot;
            }
            devices[device.Id] = device with { Capabilities = slots.ToImmutable() };
        }
        return snapshot with { Devices = devices.ToImmutable() };
    }
}

public readonly record struct ScreenBounds(int Left, int Top, int Right, int Bottom)
{
    public bool IsValid => Left < Right && Top < Bottom;
}

[method: JsonConstructor]
public readonly record struct FloatingHudPosition(int X, int Y)
{
    public static FloatingHudPosition ClampToWorkArea(int x, int y, int width, int height, ScreenBounds workArea)
    {
        if (!workArea.IsValid) throw new ArgumentException("Empty work area.", nameof(workArea));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        static int Clamp(int value, int start, int end, int size) =>
            (int)Math.Clamp((long)value, start, Math.Max(start, (long)end - size));
        return new(Clamp(x, workArea.Left, workArea.Right, width), Clamp(y, workArea.Top, workArea.Bottom, height));
    }
}

public static class HudGeometry
{
    public static bool IsFullscreenCoverage(ScreenBounds window, ScreenBounds monitor, string className, bool ownWindow) =>
        !ownWindow && !string.IsNullOrEmpty(className) &&
        !className.Equals("Progman", StringComparison.OrdinalIgnoreCase) &&
        !className.Equals("WorkerW", StringComparison.OrdinalIgnoreCase) &&
        monitor.IsValid && window.Left <= monitor.Left && window.Top <= monitor.Top &&
        window.Right >= monitor.Right && window.Bottom >= monitor.Bottom;
}
