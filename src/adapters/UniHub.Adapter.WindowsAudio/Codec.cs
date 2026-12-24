using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.Adapter.WindowsAudio;

public enum EndpointKind { Other, MonitorSpeaker, ProfessionalInterface, GamingHeadset, Hdmi }
public enum Flow { Playback, Capture }
public enum Role { Console, Multimedia, Communications }

public sealed record AudioPort(string Id, string Label, Flow Flow, int Volume, bool Muted,
    bool Console, bool Multimedia, bool Communications)
{
    public bool HardwareVolume { get; init; }
    public bool HardwareMute { get; init; }

    public bool Monitor { get; init; }
    public EndpointKind Kind => Monitor ? EndpointKind.MonitorSpeaker : Codec.Classify(Label);
    public bool Protected => Flow == Flow.Playback && (Kind == EndpointKind.MonitorSpeaker ||
        Label.Contains("Neumann", StringComparison.OrdinalIgnoreCase) || Label.Contains("MT 48", StringComparison.OrdinalIgnoreCase));
    public Endpoint Endpoint => new(Id, Label, Volume, Muted, Protected ? 80 : null);

    public bool IsDefault(Role role) => role switch
    {
        Role.Console => Console,
        Role.Multimedia => Multimedia,
        Role.Communications => Communications,
        _ => false
    };
}

public static class Codec
{
    public static EndpointKind Classify(string label)
    {
        bool Has(string token) => label.Contains(token, StringComparison.OrdinalIgnoreCase);
        if (Has("Genelec") || Has("9320") || Has("监听音箱")) return EndpointKind.MonitorSpeaker;
        if (Has("Neumann") || Has("MT 48") || Has("Focusrite") || Has("RME "))
            return EndpointKind.ProfessionalInterface;
        if (Has("INZONE") || Has("Gaming Headset") || Has("游戏耳机")) return EndpointKind.GamingHeadset;
        if (Has("HDMI") || Has("NVIDIA High Definition Audio") || Has("AMD High Definition Audio")
            || Has("Display Audio")) return EndpointKind.Hdmi;
        return EndpointKind.Other;
    }

    public static AudioRouting Routing(IEnumerable<AudioPort> ports, bool policyEnabled)
    {
        var outputs = ports.Where(p => p.Flow == Flow.Playback).ToArray();
        return new(outputs.ToImmutableDictionary(p => p.Id, p => p.Endpoint),
            outputs.FirstOrDefault(p => p.Multimedia)?.Id ?? string.Empty, policyEnabled);
    }

    public static Outcome Validate(AudioPort port, PatchEndpoint patch, Role role, bool policyEnabled, bool allowCapture = false)
    {
        if (port.Flow != Flow.Playback && !(allowCapture && port.Flow == Flow.Capture && !patch.MakeDefault) || port.Id != patch.EndpointId) return Outcome.NotFound;
        if (!Enum.IsDefined(role) || patch.Volume is < 0 or > 100 ||
            patch is { Volume: null, Muted: null, MakeDefault: false }) return Outcome.Invalid;
        if (patch.MakeDefault && !policyEnabled) return Outcome.PolicyDisabled;
        int volume = patch.Volume ?? port.Volume;
        bool audible = !(patch.Muted ?? port.Muted);
        bool raises = volume > port.Volume || (audible && (port.Muted || patch.MakeDefault && !port.IsDefault(role)));
        return port.Endpoint.SoftLimit is int limit && volume > limit && raises && !patch.ConfirmLoud
            ? Outcome.ConfirmationRequired : Outcome.Applied;
    }
}
