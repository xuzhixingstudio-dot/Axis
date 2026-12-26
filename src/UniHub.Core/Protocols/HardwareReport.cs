using System.Text.Json;
using System.Text.RegularExpressions;
using UniHub.Shared;

namespace UniHub.Core.Protocols;

public static class HardwareReport
{
    private const string BlankIssueUrl =
        "https://github.com/xuzhixingstudio-dot/Axis/issues/new?template=device-fingerprint.yml";

    public static HardwareReportDraft Create(IReadOnlyList<HardwareFingerprint> devices,
        ProtocolMatcher matcher, string? model) =>
        Create([.. devices.Select(device => (device, matcher.Match(device)))], model);

    // No local labels, handles, grouping IDs or session keys enter this boundary.
    public static HardwareReportDraft Create(IReadOnlyList<(HardwareFingerprint Device, ProtocolMatch Match)> devices,
        string? model)
    {
        var json = HardwareFingerprintExporter.Export(devices);
        if (CleanName(model) is { } name)
        {
            using var document = JsonDocument.Parse(json);
            json = JsonSerializer.Serialize(new { model = name, devices = document.RootElement },
                new JsonSerializerOptions { WriteIndented = true });
        }
        return new(json, BlankIssueUrl, devices.Count);
    }

    // Reject suspicious descriptions wholesale. Never truncate a path or serial into a title.
    public static string? CleanName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 80 || value.Any(char.IsControl)) return null;
        var name = Regex.Replace(value.Trim(), @" +", " ");
        const string allowed = @"\A[\p{L}\p{Nd}][\p{L}\p{Nd} .()+™®-]*\z";
        const string identifiers = @"serial|序列号|\b(?:vid|pid)\b|\bs[ .-]?n(?:\b|(?=[a-z0-9]*\d))|" +
            @"\d{6}|[0-9a-f]{8,}|\b(?=\w*\d)\w{9,}\b|\b(?:[a-f0-9]{2}[ .-]){5}[a-f0-9]{2}\b|" +
            @"(?:\d{1,3}\.){3}\d{1,3}|(?:[a-f0-9]{4}\.){2}[a-f0-9]{4}";
        if (!Regex.IsMatch(name, allowed) || !name.Any(char.IsLetter) ||
            Regex.IsMatch(name, identifiers, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return null;
        return name;
    }
}
