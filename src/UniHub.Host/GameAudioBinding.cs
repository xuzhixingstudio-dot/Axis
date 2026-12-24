using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using UniHub.SessionAgent;
using UniHub.Shared;
using Audio = UniHub.Adapter.WindowsAudio;

namespace UniHub.Host;

internal sealed class GameAudioBinding(Audio.Driver driver, string? directory = null)
{
    private readonly SceneRuleStore store = new(directory, gameProfiles: true);
    private static EqProfile Convert(Audio.InzoneProfile p) =>
        new(p.Name, (EqPreset)p.Preset, p.Gains, (CompressionLevel)p.Compression, p.Surround);

    private static Audio.InzoneProfile Validate(EqProfile p)
    {
        if (p.Name is not { Length: > 0 and <= 128 } || !Enum.IsDefined(p.Preset) || !Enum.IsDefined(p.Compression)
            || p.Gains.IsDefault || p.Gains.Length != 10) throw new InvalidDataException();
        var result = Audio.InzoneProfile.Create(p.Name, (Audio.InzonePreset)p.Preset,
            (Audio.InzoneDrc)p.Compression, p.Surround, p.Gains);
        if (!result.Gains.SequenceEqual(p.Gains)) throw new InvalidDataException();
        return result;
    }

    private static readonly ImmutableArray<EqProfile> presets = [.. Enum.GetValues<Audio.InzonePreset>()
        .Where(p => p != Audio.InzonePreset.Custom).Select(p => Convert(Audio.InzoneProfile.Create(p.ToString(), p)))];
    private EqProfile selected = presets[0];
    private string? exported;
    private ImmutableArray<GameProfile>? rules;
    private Audio.InzoneEffects? effects;
    private Audio.InzoneSpatial? spatial;
    private long nextDiagnostics;

    private static GameProfile Check(GameProfile? rule)
    {
        if (rule == null || string.IsNullOrWhiteSpace(rule.ProcessName) ||
            rule.Picture is { } p && !Enum.IsDefined(p) || rule.Anc is { } a && !Enum.IsDefined(a) ||
            rule.GameChat is int mix && !HardwareReads.ValidGameChat(mix) || rule is { Picture: null, Anc: null, GameChat: null, Profile: null })
            throw new InvalidDataException();
        if (rule.Profile != null) Validate(rule.Profile);
        return rule with { ProcessName = SceneRuleStore.Normalize(rule.ProcessName) };
    }

    private ImmutableArray<GameProfile> Load() => rules ??= [.. store.Load().Select(r =>
        Check(JsonSerializer.Deserialize<GameProfile>(r.SceneId)))];

    private static T? Optional<T>(Func<T?> read) where T : class
    {
        try { return read(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException
            or System.Runtime.InteropServices.COMException or ArgumentException) { return null; }
    }

    internal GameAudio Read()
    {
        var mic = driver.ReadInzoneMicrophone();
        if (Environment.TickCount64 >= nextDiagnostics)
        {
            nextDiagnostics = Environment.TickCount64 + 15000;
            effects = Optional(Audio.InzoneAudio.ReadEffects);
            spatial = Optional(Audio.InzoneAudio.ReadSpatial);
        }
        return new(mic?.Id, mic?.Volume, mic?.Muted, effects?.StreamApo, effects?.EndpointApo,
            spatial?.ActiveFormat, Audio.InzoneProfile.Frequencies, presets, selected, Load(), exported);
    }

    internal Outcome Apply(Patch patch)
    {
        try
        {
            switch (patch)
            {
                case SetInzoneMicrophone m: return driver.SetInzoneMicrophone(m.EndpointId, m.Gain, m.Muted);
                case SetEqProfile p:
                    selected = Convert(Validate(p.Profile));
                    exported = null;
                    break;
                case ImportEqProfile { Json.Length: <= 65536 } input:
                    using (var source = new MemoryStream(Encoding.UTF8.GetBytes(input.Json)))
                    {
                        var profiles = Audio.InzoneProfile.Import(source);
                        if (profiles.Length != 1) return Outcome.Invalid;
                        selected = Convert(Validate(Convert(profiles[0])));
                        exported = null;
                    }
                    break;
                case ExportEqProfile:
                    using (var output = new MemoryStream())
                    {
                        Audio.InzoneProfile.Export(output, [Validate(selected)]);
                        exported = Encoding.UTF8.GetString(output.ToArray());
                    }
                    break;
                case SaveInzoneGameRule change:
                    var key = SceneRuleStore.Normalize(change.Rule.ProcessName);
                    var next = Load().RemoveAll(r => r.ProcessName.Equals(key, StringComparison.OrdinalIgnoreCase));
                    if (!change.Remove) next = next.Add(Check(change.Rule));
                    store.Save([.. next.Select(r => new SceneRule(r.ProcessName, JsonSerializer.Serialize(r)))]);
                    rules = null;
                    Load();
                    break;
                default: return Outcome.Invalid;
            }
            return Outcome.Applied;
        }
        catch (Exception e) when (patch is not SetInzoneMicrophone && e is JsonException or InvalidDataException
            or ArgumentException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException)
        { return Outcome.Invalid; }
        catch (Exception e) when (patch is not SetInzoneMicrophone && e is IOException or UnauthorizedAccessException)
        { return Outcome.Locked; }
    }
}
