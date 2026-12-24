using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using UniHub.Shared;

namespace UniHub.Adapter.MagneticKeyboard;

public sealed record Binding(int Layer, Key From, Key To);
public sealed record Profile(TriggerSettings Trigger, ImmutableArray<Binding> Bindings, bool LockWin,
    ImmutableDictionary<Zone, uint> Colors, int Brightness);
public sealed record Snapshot(Profile Profile, bool SocdEnabled);

/// <summary>Strict offline DTOs, not a vendor HID protocol. SOCD state is only accepted on observation.</summary>
public static class Codec
{
    // Windows report ID 0, 12/00 GetVersion. Only decode the documented profile fields.
    public static (int Count, int Current)? DecodeProfileStatus(ReadOnlySpan<byte> report) =>
        report.Length == 65 && report[..4].SequenceEqual((ReadOnlySpan<byte>)[0, 0x12, 0, 0]) &&
        report[9] is >= 1 and <= 16 && report[11] >= 1 && report[11] <= report[9]
            ? (report[9], report[11]) : null;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        IgnoreReadOnlyProperties = true,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    public static Snapshot DecodeSnapshot(ReadOnlySpan<byte> json)
    {
        var snapshot = JsonSerializer.Deserialize<Snapshot>(json, Options) ?? throw new JsonException();
        Validate(snapshot.Profile);
        return snapshot;
    }

    public static Profile DecodeProfile(ReadOnlySpan<byte> json)
    {
        var profile = JsonSerializer.Deserialize<Profile>(json, Options) ?? throw new JsonException();
        Validate(profile);
        return profile;
    }

    public static byte[] EncodeProfile(Profile profile)
    {
        Validate(profile);
        return JsonSerializer.SerializeToUtf8Bytes(profile, Options);
    }

    public static byte[] EncodeSocdReset(DisableSocd reset)
    {
        ArgumentNullException.ThrowIfNull(reset);
        return """{"socdEnabled":false}"""u8.ToArray();
    }

    private static void Validate(Profile profile)
    {
        if (profile.Trigger.Zones.Values.Any(v => v is null) || profile.Trigger.Keys.Values.Any(v => v is null)
            || !profile.Trigger.Valid || profile.Brightness is < 0 or > 100 ||
            profile.Colors.Any(p => !Enum.IsDefined(p.Key) || p.Value > 0xFFFFFF) ||
            profile.Bindings.IsDefault)
            throw new InvalidDataException("Invalid trigger or lighting profile.");

        var assigned = new HashSet<LayerKey>();
        foreach (var key in profile.Bindings)
        {
            if (key is null || key.Layer is not (0 or 1) || !Enum.IsDefined(key.From) ||
                !Enum.IsDefined(key.To) || !assigned.Add(new(key.Layer, key.From)))
                throw new InvalidDataException("Only one onboard key per layer and source is allowed.");
        }
    }
}
