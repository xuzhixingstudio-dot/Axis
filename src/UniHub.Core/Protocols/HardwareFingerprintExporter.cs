using System.Text.Json;

namespace UniHub.Core.Protocols;

public static class HardwareFingerprintExporter
{
    // Never serialize the input object, raw EDID, pack ID, model, file name or a free-form family name.
    public static string Export(IEnumerable<HardwareFingerprint> devices, ProtocolMatcher matcher) =>
        Export(devices.Select(device => (device, matcher.Match(device))));

    public static string Export(IEnumerable<(HardwareFingerprint Device, ProtocolMatch Match)> devices) =>
        JsonSerializer.Serialize(devices.Select(item =>
        {
            var (device, match) = item;
            var family = match.Rule?.ProtocolFamily;
            return new
            {
                vid = device.Vid?.ToString("X4"),
                pid = device.Pid?.ToString("X4"),
                @interface = device.Interface,
                usagePage = device.UsagePage?.ToString("X4"),
                reportLength = device.ReportLength,
                inputLength = device.InputLength,
                outputLength = device.OutputLength,
                featureLength = device.FeatureLength,
                displayEdid = device.DisplayEdid is { } id && DevicePackParser.ValidEdid(id) ? id.ToUpperInvariant() : null,
                chipId = device.ChipId?.ToString("X4"),
                matchStatus = match.Kind.ToString(),
                suggestedProtocolFamily = DevicePackParser.KnownFamily(family) ? family : null
            };
        }), new JsonSerializerOptions { WriteIndented = true });
}
