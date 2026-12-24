using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using UniHub.Shared;

namespace UniHub.Core.Protocols;

// The schema is for contributors. Enforce the same closed vocabulary locally, without resolving $refs.
internal static class DevicePackParser
{
    private static readonly string[] Forbidden = ["firmware", "bootloader", "flash", "ota", "bios", "vbios"];
    private static readonly Dictionary<string, CapabilityId> Capabilities = Enum.GetValues<CapabilityId>()
        .Where(c => c is not (CapabilityId.DeclarativeControls or CapabilityId.FirmwareHealth or CapabilityId.StaticBrightness))
        .ToDictionary(c => JsonNamingPolicy.CamelCase.ConvertName(c.ToString()));

    internal static bool KnownFamily(string? family) => family is
        "hid-feature-90" or "hid-io-65" or "hid-ff04-64" or "hid-ff00-761" or "hidpp2" or
        "via-raw" or "mccs" or "nvml" or "pawnio" or "lamp-array" or "usb-audio";

    public static DevicePack Parse(byte[] bytes, PackSource source)
    {
        using var document = JsonDocument.Parse(bytes, new() { MaxDepth = 8, AllowDuplicateProperties = false });
        var pack = document.RootElement;
        Fields(pack, "version", "id", "license", "verifiedOnHardware", "forbiddenOpcodes", "rules");
        Require(Integer(pack, "version", 1, 1) == 1, "Expected version 1.");
        var id = Text(pack, "id");
        Require(Regex.IsMatch(id, @"\A[a-z0-9][a-z0-9-]{0,63}\z"), "Invalid pack id.");
        var license = Text(pack, "license");
        Require(license is "MIT" or "MPL-2.0" or "GPL-2.0-only" or "GPL-2.0-or-later" or
            "GPL-3.0-only" or "GPL-3.0-or-later", "Unsupported license.");
        var verified = Required(pack, "verifiedOnHardware");
        Require(verified.ValueKind is JsonValueKind.True or JsonValueKind.False, "Expected boolean verifiedOnHardware.");
        var forbidden = Strings(pack, "forbiddenOpcodes");
        Require(forbidden.Length == Forbidden.Length && Forbidden.All(forbidden.Contains),
            "forbiddenOpcodes must contain firmware, bootloader, flash, ota, bios and vbios.");
        var rules = Required(pack, "rules");
        Require(rules.ValueKind == JsonValueKind.Array && rules.GetArrayLength() is >= 1 and <= 128,
            "Expected 1..128 rules.");
        var result = ImmutableArray.CreateBuilder<DeviceRule>();
        foreach (var rule in rules.EnumerateArray())
        {
            try { result.Add(ParseRule(rule)); }
            catch (InvalidDataException e) { throw new InvalidDataException($"rules[{result.Count}]: {e.Message}", e); }
        }
        return new(id, source, license, verified.GetBoolean(), forbidden, result.ToImmutable());
    }

    private static DeviceRule ParseRule(JsonElement rule)
    {
        Fields(rule, "protocolFamily", "model", "vid", "pid", "interface", "usagePage", "usage",
            "reportLength", "reportId", "displayEdid", "chipId", "chipMask", "permission", "capabilities",
            "declarativeControls", "vcpCodes", "colorways", "defaultColorway");
        var family = Text(rule, "protocolFamily");
        Require(KnownFamily(family), "Unknown protocolFamily.");
        var model = OptionalText(rule, "model");
        Require(model == null || Regex.IsMatch(model, @"\A[A-Za-z0-9][A-Za-z0-9 .()+/_-]{0,79}\z"), "Invalid model.");
        var vid = Hex(rule, "vid");
        var pid = Hex(rule, "pid");
        Require(!ProtocolMatcher.Blocked(vid, pid), "Forbidden VID/PID.");
        Require(pid == null || vid != null, "pid requires vid.");
        var mi = (byte?)Integer(rule, "interface", 0, 255);
        var page = Hex(rule, "usagePage");
        var usage = Hex(rule, "usage");
        var length = (ushort?)Integer(rule, "reportLength", 1, 65535);
        var reportId = (byte?)Integer(rule, "reportId", 0, 255);
        var edid = OptionalText(rule, "displayEdid");
        Require(edid == null || ValidEdid(edid), "Expected EDID product ID such as ABC1234.");
        var chip = Hex(rule, "chipId");
        var mask = Hex(rule, "chipMask");
        bool hidFields = mi != null || page != null || usage != null || length != null || reportId != null;
        bool usbFields = vid != null || hidFields;
        Require(family switch
        {
            "mccs" => !usbFields && chip == null && mask == null,
            "pawnio" => !usbFields && edid == null && chip != null &&
                (mask == null || (mask == 0xFFF8 && (chip & 7) == 0)),
            "nvml" => vid != null && !hidFields && chip == null && mask == null && edid == null,
            "lamp-array" => page == 0x59 && usage == 1 && edid == null && chip == null && mask == null,
            _ => edid == null && chip == null && mask == null &&
                (pid != null || (length != null && (vid != null || (page != null && usage != null))))
        }, "Missing or incompatible fingerprint fields for protocolFamily.");

        var permission = Text(rule, "permission");
        Require(permission is "read" or "controlled-write", "Invalid permission.");
        var capabilities = Strings(rule, "capabilities").Select(name =>
            Capabilities.TryGetValue(name, out var capability) ? capability :
                throw new InvalidDataException("Unknown standard capability.")).ToImmutableArray();
        var controls = Strings(rule, "declarativeControls", optional: true);
        foreach (var control in controls)
        {
            Require(control is ControlPolicy.Calibration or ControlPolicy.DockLight or ControlPolicy.SleepLight or
                ControlPolicy.Brightness or ControlPolicy.Accent or ControlPolicy.LightingMode,
                "Unapproved declarativeControls operation.");
            Require(permission == "controlled-write" || control == ControlPolicy.Calibration,
                "Read-only rules can only bind readonly gauges.");
            Require(!capabilities.Contains(CapabilityId.Rgb) || control == ControlPolicy.Calibration,
                "Track 2 cannot shadow standard RGB controls.");
        }
        var codes = Strings(rule, "vcpCodes", optional: true);
        Require(codes.IsEmpty || (family == "mccs" && capabilities.Contains(CapabilityId.DisplayDdc)),
            "vcpCodes requires mccs and displayDdc.");
        Require(codes.All(c => c is "10" or "12" or "14" or "16" or "18" or "1A" or "60" or "62" or "D6" or "DC"),
            "Unknown or private VCP code.");
        return new(family, model, vid, pid, mi, page, usage, length, reportId, edid, chip, mask ?? ushort.MaxValue,
            permission, capabilities, controls, [.. codes.Select(c => Convert.ToByte(c, 16))])
        { Colorways = ParseColorways(rule, pid != null || edid != null) };
    }

    // Finishes belong to one exact product. A family rule cannot know them.
    private static ColorwaySet? ParseColorways(JsonElement rule, bool exact)
    {
        var chosen = OptionalText(rule, "defaultColorway");
        if (!rule.TryGetProperty("colorways", out var list))
        {
            Require(chosen == null, "defaultColorway requires colorways.");
            return null;
        }
        Require(exact, "colorways requires pid or displayEdid.");
        Require(list.ValueKind == JsonValueKind.Array && list.GetArrayLength() is >= 1 and <= 8, "Expected 1..8 colorways.");
        var options = ImmutableArray.CreateBuilder<ColorwayOption>();
        foreach (var item in list.EnumerateArray())
        {
            Fields(item, "key", "label", "labelEn", "swatch");
            var english = OptionalText(item, "labelEn");
            Require(english == null || english.Length is >= 1 and <= 16 && english == english.Trim() &&
                !english.Any(char.IsControl), "Invalid English colorway label.");
            var key = Text(item, "key");
            var label = Text(item, "label");
            var swatch = Text(item, "swatch");
            Require(Colorways.ValidKey(key) && options.All(o => o.Key != key), "Invalid or repeated colorway key.");
            Require(label.Length is >= 1 and <= 16 && label == label.Trim() && !label.Any(char.IsControl), "Invalid colorway label.");
            Require(Regex.IsMatch(swatch, @"\A#[0-9A-Fa-f]{6}\z"), "Expected swatch such as #C8282B.");
            options.Add(new(key, label, uint.Parse(swatch.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture))
                { LabelEn = english });
        }
        Require(chosen == null || options.Any(o => o.Key == chosen), "defaultColorway must be one of colorways.");
        return new(options.ToImmutable(), chosen);
    }

    internal static bool ValidEdid(string id) => Regex.IsMatch(id, @"\A[A-Za-z]{3}[0-9a-fA-F]{4}\z");

    private static void Fields(JsonElement obj, params string[] names)
    {
        Require(obj.ValueKind == JsonValueKind.Object, "Expected an object.");
        foreach (var field in obj.EnumerateObject())
            Require(names.Contains(field.Name), $"Unexpected field '{field.Name}'.");
    }

    private static JsonElement Required(JsonElement obj, string key) =>
        obj.TryGetProperty(key, out var value) ? value : throw new InvalidDataException($"Missing '{key}'.");

    private static string Text(JsonElement obj, string key) =>
        Required(obj, key) is { ValueKind: JsonValueKind.String } value ? value.GetString()! :
            throw new InvalidDataException($"Expected string '{key}'.");

    private static string? OptionalText(JsonElement obj, string key) =>
        obj.TryGetProperty(key, out _) ? Text(obj, key) : null;

    private static ushort? Hex(JsonElement obj, string key)
    {
        if (OptionalText(obj, key) is not { } text) return null;
        if (text.Length == 4 && text.All(char.IsAsciiHexDigit))
            return ushort.Parse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        throw new InvalidDataException($"Expected four hex digits for '{key}'.");
    }

    private static int? Integer(JsonElement obj, string key, int min, int max)
    {
        if (!obj.TryGetProperty(key, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int n) && n >= min && n <= max)
            return n;
        throw new InvalidDataException($"Expected integer '{key}' in {min}..{max}.");
    }

    private static ImmutableArray<string> Strings(JsonElement obj, string key, bool optional = false)
    {
        if (optional && !obj.TryGetProperty(key, out _)) return [];
        var value = Required(obj, key);
        Require(value.ValueKind == JsonValueKind.Array && value.GetArrayLength() is > 0 and <= 32,
            $"Expected 1..32 items in '{key}'.");
        var items = ImmutableArray.CreateBuilder<string>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || items.Contains(item.GetString()!))
                throw new InvalidDataException($"Expected distinct strings in '{key}'.");
            items.Add(item.GetString()!);
        }
        return items.ToImmutable();
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }
}
