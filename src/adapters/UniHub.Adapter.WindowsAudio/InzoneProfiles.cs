using System.Collections.Immutable;
using System.Text.Json;

namespace UniHub.Adapter.WindowsAudio;

public enum InzonePreset { Flat, Fps1, Fps2, BassBoost, Custom }
public enum InzoneDrc { Off, Low, High }

// An editable profile is a request, never a measurement or a successful DSP write.
public sealed record InzoneProfile(string Name, InzonePreset Preset, ImmutableArray<int> Gains,
    InzoneDrc Compression, bool Surround)
{
    public static ImmutableArray<decimal> Frequencies { get; } =
        [31.5m, 63, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];

    // Hub 1.0.21.0, SoundQualitySettingsViewModel.EQPresetItem, standard EQ axis.
    public static InzoneProfile Create(string name, InzonePreset preset, InzoneDrc compression = InzoneDrc.Off,
        bool surround = false, IEnumerable<int>? custom = null)
    {
        ImmutableArray<int> gains = preset switch
        {
            InzonePreset.Flat => [0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
            InzonePreset.Fps1 => [-6, -2, 2, 3, 2, 0, 2, 3, 1, -2],
            InzonePreset.Fps2 => [-6, -3, -1, 0, 1, 2, 3, 1, -1, -3],
            InzonePreset.BassBoost => [12, 12, 8, 0, 0, 0, 0, 0, 0, 0],
            InzonePreset.Custom when custom != null => [.. custom],
            _ => throw new ArgumentOutOfRangeException(nameof(preset))
        };
        if (string.IsNullOrWhiteSpace(name) || !Enum.IsDefined(compression) ||
            gains.Length != 10 || gains.Any(g => g is < -12 or > 12))
            throw new InvalidDataException("Invalid INZONE profile.");
        return new(name, preset, gains, compression, surround);
    }

    private static readonly string[] Bands = ["31_5", "63", "125", "250", "500", "1k", "2k", "4k", "8k", "16k"];

    // Imports and exports standalone Sony-format profile arrays. The running Hub owns its files.
    public static ImmutableArray<InzoneProfile> Import(Stream input)
    {
        using var json = JsonDocument.Parse(input);
        var result = ImmutableArray.CreateBuilder<InzoneProfile>();
        foreach (var item in json.RootElement.EnumerateArray())
        {
            if (item.GetProperty("EQAxis").GetString() != "STANDARD")
                throw new InvalidDataException("Unsupported EQ axis.");
            var preset = item.GetProperty("EQPreset").GetString() switch
            {
                "FLAT" => InzonePreset.Flat, "FPS1" => InzonePreset.Fps1, "FPS2" => InzonePreset.Fps2,
                "BASS_BOOST" => InzonePreset.BassBoost, "CUSTOM" => InzonePreset.Custom,
                _ => throw new InvalidDataException("Unknown preset.")
            };
            var drc = item.GetProperty("DynamicRangeCompression").GetString() switch
            {
                "OFF" => InzoneDrc.Off, "LOW" => InzoneDrc.Low, "HIGH" => InzoneDrc.High,
                _ => throw new InvalidDataException("Unknown compression setting.")
            };
            var gains = Bands.Select(b => item.GetProperty($"EQGain_{b}Hz").GetInt32()).ToArray();
            var profile = Create(item.GetProperty("ProfileName").GetString()!, preset, drc,
                item.GetProperty("Surround").GetBoolean(), gains);
            if (!profile.Gains.SequenceEqual(gains))
                profile = Create(profile.Name, InzonePreset.Custom, drc, profile.Surround, gains);
            result.Add(profile);
        }
        return result.ToImmutable();
    }

    public static void Export(Stream output, IEnumerable<InzoneProfile> profiles)
    {
        using var json = new Utf8JsonWriter(output, new() { Indented = true });
        json.WriteStartArray();
        foreach (var p in profiles)
        {
            var normalized = Create(p.Name, p.Preset, p.Compression, p.Surround, p.Gains);
            if (!normalized.Gains.SequenceEqual(p.Gains)) throw new InvalidDataException("Preset gains differ.");
            json.WriteStartObject();
            json.WriteString("ProfileID", Guid.NewGuid());
            json.WriteString("ProfileName", p.Name);
            json.WriteString("EQPreset", p.Preset == InzonePreset.BassBoost ? "BASS_BOOST" : p.Preset.ToString().ToUpperInvariant());
            json.WriteString("EQAxis", "STANDARD");
            for (int i = 0; i < Bands.Length; i++) json.WriteNumber($"EQGain_{Bands[i]}Hz", p.Gains[i]);
            json.WriteBoolean("Surround", p.Surround);
            json.WriteString("DynamicRangeCompression", p.Compression.ToString().ToUpperInvariant());
            json.WriteEndObject();
        }
        json.WriteEndArray();
    }
}
