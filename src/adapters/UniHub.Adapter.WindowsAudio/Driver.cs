using System.Runtime.Versioning;
using System.Collections.Immutable;
using UniHub.Shared;
using UniHub.Transport;

namespace UniHub.Adapter.WindowsAudio;

public interface IAudioSession
{
    IReadOnlyList<AudioPort> Enumerate();
    void SetVolume(string id, int percent);
    void SetMute(string id, bool muted);
}

public sealed class Driver(IAudioSession session, PolicyConfigGate gate) : IReadOnlySource<AudioRouting>
{
    [SupportedOSPlatform("windows")]
    public Driver() : this(new Probe.Session(), new PolicyConfigGate { Enabled = true }) { }

    public ImmutableHashSet<string> MonitorEndpoints { get; init; } = [];
    private IEnumerable<AudioPort> Ports() => session.Enumerate().Select(p =>
        MonitorEndpoints.Contains(p.Id) ? p with { Monitor = true } : p);

    public PolicyConfigGate Policy => gate;
    public AudioRouting Read() => Codec.Routing(Ports(), gate.Enabled);

    private static AudioPort? SelectInzone(IEnumerable<AudioPort> ports, Flow flow)
    {
        var matches = ports.Where(p => p.Flow == flow && p.Kind == EndpointKind.GamingHeadset &&
            p.Label.Contains(flow == Flow.Capture ? "INZONE H9 II - Chat" : "INZONE H9 II - Game",
                StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    public AudioPort? ReadInzoneMicrophone() => SelectInzone(session.Enumerate(), Flow.Capture);
    public AudioPort? ReadInzoneGame() => SelectInzone(session.Enumerate(), Flow.Playback);

    public Outcome SetInzoneMicrophone(string endpointId, int? gain = null, bool? muted = null)
    {
        var mic = ReadInzoneMicrophone();
        if (mic == null || mic.Id != endpointId) return Outcome.NotFound;
        return ApplyCore(new(endpointId, gain, muted), Role.Multimedia, true, mic);
    }

    public AudioRouting ReadSession() => ReadSession(Role.Multimedia);

    public AudioRouting ReadSession(Role role)
    {
        if (!Enum.IsDefined(role)) throw new ArgumentOutOfRangeException(nameof(role));
        var ports = Ports();
        return new(ports.ToImmutableDictionary(p => p.Id, p => p.Endpoint with
        {
            Capture = p.Flow == Flow.Capture,
            LinkedDevice = p.Label.Contains("INZONE H9 II", StringComparison.OrdinalIgnoreCase) ? "headset" : null
        }), ports.FirstOrDefault(p => p.Flow == Flow.Playback && p.IsDefault(role))?.Id ?? "", gate.Enabled)
        { CommunicationsEndpoint = ports.FirstOrDefault(p => p.Flow == Flow.Playback && p.Communications)?.Id };
    }

    public Outcome Apply(PatchEndpoint patch, Role role = Role.Multimedia) => ApplyCore(patch, role, false);
    public Outcome ApplySession(PatchEndpoint patch) => ApplyCore(patch, patch.Communications ? Role.Communications : Role.Multimedia, true);
    public Outcome ApplySession(PatchEndpoint patch, Role role) => ApplyCore(patch, role, true);

    private Outcome ApplyCore(PatchEndpoint patch, Role role, bool sessionMode, AudioPort? microphone = null)
    {
        AudioPort? Find()
        {
            var ports = Ports();
            return microphone == null ? ports.FirstOrDefault(p => p.Id == patch.EndpointId)
                : SelectInzone(ports, Flow.Capture) is { } mic && mic.Id == microphone.Id ? mic : null;
        }
        var port = Find();
        if (microphone != null && port != microphone) return Outcome.Locked;
        if (port is null) return Outcome.NotFound;
        if (gate.UsesSystemPolicy && patch.MakeDefault && port.Protected) return Outcome.Locked;
        var result = Codec.Validate(port, patch, role, gate.Enabled, sessionMode);
        if (result != Outcome.Applied) return result;

        // Mute before increasing gain, lower gain before unmuting.
        AudioPort? Refresh() => Find() is { } actual && actual.Flow == port.Flow ? actual : null;
        var current = port;
        if (patch.Muted == true && !port.Muted)
        {
            session.SetMute(port.Id, true);
            current = Refresh();
            if (current?.Muted != true) return Outcome.ReadbackMismatch;
        }
        if (patch.Volume is int volume && volume != current.Volume)
        {
            session.SetVolume(port.Id, volume);
            current = Refresh();
            if (current?.Volume != volume) return Outcome.ReadbackMismatch;
        }
        if (patch.Muted == false && current.Muted)
        {
            session.SetMute(port.Id, false);
            current = Refresh();
            if (current?.Muted != false) return Outcome.ReadbackMismatch;
        }
        if (patch.Volume is int level && level != current.Volume ||
            patch.Muted is bool mute && mute != current.Muted) return Outcome.ReadbackMismatch;
        if (!patch.MakeDefault || current.IsDefault(role)) return Outcome.Applied;
        if (Codec.Validate(current, patch, role, gate.Enabled, sessionMode) != Outcome.Applied)
            return Outcome.Partial;
        var switched = gate.Switch(port.Id, role);
        if (switched != Outcome.Applied)
            return current.Volume != port.Volume || current.Muted != port.Muted ? Outcome.Partial : switched;
        return Refresh()?.IsDefault(role) == true ? Outcome.Applied : Outcome.ReadbackMismatch;
    }
}
