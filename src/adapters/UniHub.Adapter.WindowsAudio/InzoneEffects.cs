using System.Collections.Immutable;
using System.Runtime.Versioning;
using System.Text.Json;
using Microsoft.Win32;
#if WINDOWS
using Windows.Media.Audio;
#endif

namespace UniHub.Adapter.WindowsAudio;

public sealed record InzoneEffects(bool StreamApo, bool EndpointApo, InzoneApoConfig? Configuration);
public sealed record InzoneSpatial(string ActiveFormat, string DefaultFormat, bool Supported,
    bool SonicSupported, bool DolbySupported)
{
    public static Uri SettingsUri { get; } = new("ms-settings:sound");
}

// Read the endpoint-specific game file, never ProgramData's installation template or the microphone EQ.
// These are configured values. Windows may bypass effects for a particular stream.
public sealed record InzoneApoConfig(bool? Equalizer, ImmutableArray<decimal> Gains, bool? Compression,
    bool? Virtualizer, string? Hki, bool? SystemEffectsDisabled)
{
    public static InzoneApoConfig Parse(IEnumerable<string> lines)
    {
        var values = new Dictionary<string, string>();
        string section = "", group = "";
        foreach (string line in lines)
        {
            int separator = line.IndexOf(':');
            if (separator <= 0) continue;
            var key = line[..separator].Trim().TrimStart('-', ' ');
            var value = line[(separator + 1)..].Trim();
            if (!char.IsWhiteSpace(line[0]))
            {
                section = value.Length == 0 ? key : "";
                group = "";
            }
            else if (section == "equalizer" && value.Length == 0) group = key;
            string path = $"{section}/{group}/{key}";
            if (path is not ("equalizer//enable" or "equalizer/params/fc" or "equalizer/params/gain"
                or "drc//enable" or "virtualizer//enable" or "virtualizer//cef_name_hki" or "//sysfx_disable")) continue;
            if (!values.TryAdd(path, value)) throw new InvalidDataException("Ambiguous APO setting.");
        }
        bool? Flag(string key) => values.GetValueOrDefault(key) switch
        {
            "true" or "yes" => true, "false" or "no" => false, _ => null
        };
        decimal[] Numbers(string key) =>
            values.TryGetValue($"equalizer/params/{key}", out var text)
                ? JsonSerializer.Deserialize<decimal[]>(text) ?? [] : [];
        var frequencies = Numbers("fc");
        var gains = Numbers("gain");
        if (!frequencies.Take(10).SequenceEqual(InzoneProfile.Frequencies) ||
            gains.Length != frequencies.Length || gains.Take(10).Any(v => v is < -12 or > 12) ||
            frequencies.Skip(10).Any(v => v != 0) || gains.Skip(10).Any(v => v != 0))
            throw new InvalidDataException("Unrecognized APO graphic EQ.");
        return new(Flag("equalizer//enable"), [.. gains.Take(10)], Flag("drc//enable"),
            Flag("virtualizer//enable"), values.GetValueOrDefault("virtualizer//cef_name_hki"),
            Flag("//sysfx_disable"));
    }
}

[SupportedOSPlatform("windows")]
public static class InzoneAudio
{
    private const string Fx = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d}";
    private const string StreamId = "{91E0E40B-B337-4FBA-B5D6-A2A6A5ECC93D}";
    private const string EndpointId = "{C3E23499-5356-4092-A10A-9821EF789E01}";

    public static InzoneEffects? ReadEffects()
    {
        var game = new Driver().ReadInzoneGame();
        if (game == null || !Guid.TryParseExact(game.Id.Split('.').Last(), "B", out var id)) return null;
        using var fx = Registry.LocalMachine.OpenSubKey(
            $@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{id:B}\FxProperties");
        if (fx == null) return null;
        bool Has(int key, string clsid) => fx.GetValue($"{Fx},{key}") switch
        {
            string s => s.Equals(clsid, StringComparison.OrdinalIgnoreCase),
            string[] ids => ids.Contains(clsid, StringComparer.OrdinalIgnoreCase),
            _ => false
        };
        var stream = Has(5, StreamId) || Has(13, StreamId);
        var endpoint = Has(7, EndpointId) || Has(15, EndpointId);
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Sony", "INZONE Hub", "APO", $"{id:B}.yaml");
        InzoneApoConfig? config = null;
        if (stream || endpoint)
        {
            try { config = InzoneApoConfig.Parse(File.ReadLines(path)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            {
                // Hub can replace this file while writing. No fallback to another endpoint.
            }
        }
        return new(stream, endpoint, config);
    }

#if WINDOWS
    // Windows restricts SetDefaultSpatialAudioFormatAsync to the provider that owns the format.
    [SupportedOSPlatform("windows10.0.17763")]
    public static InzoneSpatial? ReadSpatial()
    {
        var port = new Driver().ReadInzoneGame();
        if (port == null) return null;
        // WinRT expects the SWD interface path (DEVINTERFACE_AUDIO_RENDER), not IMMDevice.GetId.
        // Passing the bare endpoint ID can silently return a configuration with no supported formats.
        var id = $@"\\?\SWD#MMDEVAPI#{port.Id}#{{e6327cad-dcec-4949-ae8a-991e976a79d2}}";
        var device = SpatialAudioDeviceConfiguration.GetForDeviceId(id);
        if (device == null) return null;
        return new(device.ActiveSpatialAudioFormat, device.DefaultSpatialAudioFormat, device.IsSpatialAudioSupported,
            device.IsSpatialAudioFormatSupported(SpatialAudioFormatSubtype.WindowsSonic),
            device.IsSpatialAudioFormatSupported(SpatialAudioFormatSubtype.DolbyAtmosForHeadphones));
    }
#endif
}
