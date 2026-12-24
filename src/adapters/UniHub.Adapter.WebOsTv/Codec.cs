using System.Text.Json;
using System.Text.Json.Serialization;

namespace UniHub.Adapter.WebOsTv;

public enum Command { Power, Input, ScreenOff, ScreenOn, Standby, SwitchInput, Volume, AudioStatus, ExternalInputs }

public static class Codec
{
    private const string PowerService = "ssap://com.webos.service.tvpower/power/";
    public const string RegistrationId = "register_0";
    private static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        MaxDepth = 12,
        AllowDuplicateProperties = false
    };

    internal static string ValidateKey(string key) =>
        !string.IsNullOrWhiteSpace(key) && key.Length <= 256 && !key.Any(char.IsControl)
            ? key : throw new ArgumentException("无效的电视配对密钥");

    private sealed record Registration(bool forcePairing, string pairingType, object manifest,
        [property: JsonPropertyName("client-key")] string? Key);

    public static byte[] Register(string? key = null)
    {
        var manifest = new
        {
            manifestVersion = 1, appVersion = "1.0",
            permissions = new[] { "READ_RUNNING_APPS", "READ_APP_STATUS", "READ_POWER_STATE",
                "CONTROL_POWER", "CONTROL_TV_SCREEN", "CONTROL_INPUT_TV", "READ_INPUT_DEVICE_LIST",
                "CONTROL_AUDIO", "LAUNCH", "WRITE_NOTIFICATION_TOAST" }
        };
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            id = RegistrationId, type = "register",
            payload = new Registration(false, "PROMPT", manifest, key is null ? null : ValidateKey(key))
        }, Json);
    }

    public static byte[] Request(string id, Command command, int? hdmi = null)
    {
        if (string.IsNullOrWhiteSpace(id) || id == RegistrationId ||
            (command == Command.SwitchInput ? hdmi is not (>= 1 and <= 4) : hdmi != null))
            throw new ArgumentException("Invalid SSAP request.");
        var uri = command switch
        {
            Command.Power => PowerService + "getPowerState",
            Command.Input => "ssap://com.webos.applicationManager/getForegroundAppInfo",
            Command.ScreenOff => PowerService + "turnOffScreen",
            Command.ScreenOn => PowerService + "turnOnScreen",
            Command.Standby => "ssap://system/turnOff",
            Command.SwitchInput => "ssap://tv/switchInput",
            Command.Volume => "ssap://audio/getVolume",
            Command.AudioStatus => "ssap://audio/getStatus",
            Command.ExternalInputs => "ssap://tv/getExternalInputList",
            _ => throw new ArgumentOutOfRangeException(nameof(command))
        };
        object payload = command switch
        {
            Command.SwitchInput => new { inputId = $"HDMI_{hdmi}" },
            Command.ScreenOff or Command.ScreenOn => new { standbyMode = "active" },
            _ => new { }
        };
        return Envelope(id, uri, payload);
    }

    private static byte[] Envelope(string id, string uri, object payload) =>
        JsonSerializer.SerializeToUtf8Bytes(new { id, type = "request", uri, payload }, Json);

    internal static byte[] Volume(string id, int volume) =>
        Envelope(id, "ssap://audio/setVolume", new { volume });
    internal static byte[] Mute(string id, bool mute) =>
        Envelope(id, "ssap://audio/setMute", new { mute });
    internal static byte[] Switch(string id, string inputId) =>
        Envelope(id, "ssap://tv/switchInput", new { inputId });
    internal static byte[] Launch(string id, string appId) =>
        Envelope(id, "ssap://system.launcher/launch", new { id = appId });
    internal static byte[] Toast(string id, string message) =>
        Envelope(id, "ssap://system.notifications/createToast", new { message });

    internal static string Field(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v) &&
        v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 and <= 256 } s
            ? s : throw new InvalidDataException("Invalid SSAP field.");

    public static JsonElement Response(ReadOnlySpan<byte> frame, string id)
    {
        var root = JsonSerializer.Deserialize<JsonElement>(frame, Json);
        if (Field(root, "id") != id || !root.TryGetProperty("payload", out var payload) ||
            payload.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Unmatched SSAP response.");
        var type = Field(root, "type");
        if (id == RegistrationId)
        {
            if (type == "registered") return payload;
            if (type == "response" && Field(payload, "pairingType") == "PROMPT" &&
                (!payload.TryGetProperty("returnValue", out var ok) || ok.ValueKind == JsonValueKind.True))
                return default;
        }
        else if (type == "response" && payload.TryGetProperty("returnValue", out var result) &&
                 result.ValueKind == JsonValueKind.True) return payload;
        throw new InvalidDataException("TV rejected SSAP request.");
    }
}
