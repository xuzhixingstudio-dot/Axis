using System.Collections.Immutable;

namespace UniHub.Shared;

/// <summary>One finish a product ships in. The key also names its photograph, the swatch is 0xRRGGBB.</summary>
public sealed record ColorwayOption(string Key, string Label, uint Swatch)
{
    public string? LabelEn { get; init; }
}

/// <summary>The finishes a device pack declares, with the one to show when nothing more specific is known.</summary>
public sealed record ColorwaySet(ImmutableArray<ColorwayOption> Options, string? Default);

public static class ColorwaySources
{
    public const string Hardware = "hardware", User = "user", Pack = "pack";
}

// Appearance only. Never sent to a device and never a write permission. Null restores automatic selection.
public sealed record SetColorway(string DeviceId, string? Colorway) : HubCommand;

/// <summary>Implemented by the interactive host's composition. Decorate is idempotent.</summary>
public interface IDeviceAppearance
{
    HubSnapshot Decorate(HubSnapshot snapshot);
    Outcome Choose(Device device, string? colorway);
    void Reload();
}

public static class Colorways
{
    public const int MaxKeyLength = 32;

    public static bool ValidKey(string? key) => key is { Length: > 0 and <= MaxKeyLength } &&
        key[0] != '-' && key[^1] != '-' && key.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-');

    /// <summary>Record what the device itself reported. Unknown or missing codes leave the device untouched.</summary>
    public static Device WithDetectedColorway(this Device device, string? key) => ValidKey(key)
        ? device with { DetectedColorway = key, Colorway = key, ColorwaySource = ColorwaySources.Hardware }
        : device;

    /// <summary>Order: the user's choice, the hardware report, then the pack default. Undeclared keys never win.</summary>
    public static Device Resolve(Device device, ColorwaySet? declared, string? preference)
    {
        var options = declared?.Options ?? device.AvailableColorways;
        bool Known(string? key) => key != null && options.Any(o => o.Key == key);
        var (key, source) = Known(preference) ? (preference, ColorwaySources.User) :
            Known(device.DetectedColorway) || options.IsEmpty && device.DetectedColorway != null ? (device.DetectedColorway, ColorwaySources.Hardware) :
            Known(declared?.Default) ? (declared!.Default, ColorwaySources.Pack) : ((string?)null, (string?)null);
        return device with { AvailableColorways = options, Colorway = key, ColorwaySource = source };
    }
}
