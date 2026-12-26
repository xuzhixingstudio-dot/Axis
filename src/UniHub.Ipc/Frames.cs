using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using UniHub.Shared;

namespace UniHub.Ipc;

public static class Frames
{
    public const int MaxBytes = 4 * 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { Configure } },
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new LayerKeyConverter() }
    };

    // These commands depend on the interactive process's device identity and local state.
    internal static bool IsLocalOnlyCommand(Type type) =>
        type == typeof(PrepareHardwareReport) ||
        type == typeof(IgnoreUnmatchedDevices) || type == typeof(RestoreIgnoredDevices) ||
        type == typeof(GrantExperimentalConsent) || type == typeof(RevokeExperimentalConsent) ||
        type == typeof(ConfirmExperimentalChange) || type == typeof(RevertExperimentalChange) ||
        type == typeof(RecoverExperimentalChange) || type == typeof(DismissExperimentalRecovery);

    private static void Configure(JsonTypeInfo info)
    {
        // Also reject a direct frame that bypasses the HubCommand envelope.
        if (IsLocalOnlyCommand(info.Type) || info.Type == typeof(HardwareReportDraft) ||
            info.Type == typeof(UnmatchedDevice) || info.Type == typeof(IgnoredDevice))
            throw new NotSupportedException("Local contract only.");
        if (info.Type == typeof(HubCommand) || info.Type == typeof(Patch) || info.Type == typeof(MatrixEdit) ||
            info.Type == typeof(Capability) || info.Type == typeof(ControlValue))
        {
            // Only concrete records from the host's Shared contract can appear on the wire.
            info.PolymorphismOptions = new();
            foreach (var type in typeof(HubCommand).Assembly.GetExportedTypes())
                if (type.IsSealed && info.Type.IsAssignableFrom(type) && !IsLocalOnlyCommand(type))
                    info.PolymorphismOptions.DerivedTypes.Add(new(type, type.Name));
        }
        foreach (var property in info.Properties.ToArray())
        {
            // Derived patches and capabilities determine Id. It cannot be supplied by a peer.
            if (property.Set is null || property.Name == "Id" &&
                (typeof(Patch).IsAssignableFrom(info.Type) || typeof(Capability).IsAssignableFrom(info.Type)))
                info.Properties.Remove(property);
            // Keep sending the legacy wire shape for unchanged V1 requests.
            if (info.Type == typeof(Screen) && property.Name == nameof(Screen.Virtual))
                property.ShouldSerialize = (_, value) => value is true;
            if (info.Type == typeof(ColorwayOption) && property.Name == nameof(ColorwayOption.LabelEn) ||
                info.Type == typeof(LightsOff) && property.Name == nameof(LightsOff.Zone) ||
                info.Type == typeof(Device) && property.Name == nameof(Device.HeadsetConnected) ||
                info.Type == typeof(MemoryRequest) && property.Name is "Speed" or "Dimm" ||
                info.Type == typeof(SetMemoryLight) && property.Name is "Speed" or "Dimm" ||
                info.Type == typeof(ControlScreen) && property.Name == "Text" ||
                info.Type == typeof(FollowTemperature) && property.Name == "Timing" ||
                info.Type == typeof(HubSnapshot) && property.Name == "SizePreviewDevice")
                property.ShouldSerialize = (_, value) => value != null;
            if (property.Name == "Options" && (info.Type == typeof(Control) || info.Type == typeof(Vcp)))
                property.ShouldSerialize = (_, value) => value is ImmutableArray<int> { IsDefault: false }
                    or ImmutableArray<string> { IsDefault: false };
        }
        // Nullable annotations do not apply to elements of generic collections.
        if (info.Type == typeof(TriggerSettings) || info.Type == typeof(Layout))
            info.OnDeserialized = value =>
            {
                if (value is TriggerSettings t && (t.Zones.Values.Contains(null) || t.Keys.Values.Contains(null)) ||
                    value is Layout layout && layout.Screens.Values.Contains(null))
                    throw new JsonException("Null dictionary value.");
            };
    }

    public static async ValueTask WriteAsync<T>(Stream stream, T message, CancellationToken token = default)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(message, Options);
        if (body.Length > MaxBytes) throw new InvalidDataException("Frame too large.");
        byte[] header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, body.Length);
        await stream.WriteAsync(header, token).ConfigureAwait(false);
        await stream.WriteAsync(body, token).ConfigureAwait(false);
    }

    public static async ValueTask<T> ReadAsync<T>(Stream stream, CancellationToken token = default)
    {
        byte[] header = new byte[4];
        await stream.ReadExactlyAsync(header, token).ConfigureAwait(false);
        int size = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (size is <= 0 or > MaxBytes) throw new InvalidDataException("Invalid frame size.");
        byte[] body = new byte[size];
        await stream.ReadExactlyAsync(body, token).ConfigureAwait(false);
        return JsonSerializer.Deserialize<T>(body, Options) ?? throw new JsonException();
    }

    private sealed class LayerKeyConverter : JsonConverter<LayerKey>
    {
        public override LayerKey ReadAsPropertyName(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            var parts = reader.GetString()!.Split(':');
            if (parts.Length != 2 || !int.TryParse(parts[0], CultureInfo.InvariantCulture, out int layer) ||
                !Enum.TryParse<Key>(parts[1], out var key) || !Enum.IsDefined(key))
                throw new JsonException();
            return new(layer, key);
        }

        public override void WriteAsPropertyName(Utf8JsonWriter writer, LayerKey value, JsonSerializerOptions options) =>
            writer.WritePropertyName(FormattableString.Invariant($"{value.Layer}:{value.Key}"));

        public override LayerKey Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            throw new JsonException();
        public override void Write(Utf8JsonWriter writer, LayerKey value, JsonSerializerOptions options) =>
            throw new JsonException();
    }
}
