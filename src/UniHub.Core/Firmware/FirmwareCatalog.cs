using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using UniHub.Core.Protocols;
using UniHub.Shared;

namespace UniHub.Core.Firmware;

public sealed partial class FirmwareCatalog
{
    // Trust policy is compiled separately from community data. Never accept a suffix or a redirect query.
    private static readonly HashSet<string> OfficialHosts = new(StringComparer.Ordinal)
    {
        "gearlink.asus.com", "mysupport.razer.com", "dl.razerzone.com", "www.sony.com", "www.msi.com",
        "www.nvidia.com", "www.gigabyte.com", "support.logi.com", "download01.logi.com", "usevia.app"
    };

    public static Uri ValidateUrl(string url)
    {
        if (url is not { Length: <= 512 } ||
            !Regex.IsMatch(url, @"\Ahttps://[a-z0-9.-]+(?:/[A-Za-z0-9._~-]+)*/?\z") ||
            url.Split('/').Any(segment => segment is "." or "..") ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            !OfficialHosts.Contains(uri.Host) || !url.StartsWith($"https://{uri.Host}/", StringComparison.Ordinal))
            throw new InvalidDataException("Expected a direct HTTPS link to an approved official host.");
        return uri;
    }

    private sealed record Document(string License, Row[] Entries);
    private sealed record Row(string Id, Selector Match, string ChannelKind, string Url, string TitleZh,
        string TitleEn, string StepsZh, string StepsEn, FirmwareDirectDownload? DirectDownload = null);
    private sealed record Selector(string? Category = null, string? Vid = null, string[]? Pid = null,
        string? Edid = null, string? Vendor = null, string[]? Prefix = null);
    private sealed record Rule(Selector Selector, FirmwareChannel Channel);
    private readonly ImmutableArray<Rule> rules;
    public ImmutableArray<FirmwareChannel> Channels { get; }

    private FirmwareCatalog(ImmutableArray<Rule> rules)
    {
        this.rules = rules;
        Channels = [.. rules.Select(r => r.Channel)];
    }

    public static FirmwareCatalog Load(string? applicationRoot = null)
    {
        var root = applicationRoot ?? AppContext.BaseDirectory;
        if (!Path.IsPathFullyQualified(root) || root.Replace('\\', '/').StartsWith("//", StringComparison.Ordinal) ||
            root[Path.GetPathRoot(root)!.Length..].Split(['/', '\\']).Any(p =>
                p.EndsWith('.') || p.EndsWith(' ') || p.Contains(':') || p.Any(char.IsControl)))
            throw new InvalidDataException("Expected an absolute local application directory.");

        var path = Path.GetFullPath(Path.Combine(root, "protocols", "firmware", "catalog.json"));
        void CheckPath()
        {
            var current = Path.GetPathRoot(path)!;
            foreach (var segment in path[current.Length..].Split(Path.DirectorySeparatorChar))
            {
                current = Path.Combine(current, segment);
                var attributes = File.GetAttributes(current);
                if (attributes.HasFlag(FileAttributes.ReparsePoint) ||
                    attributes.HasFlag(FileAttributes.Directory) != (current != path))
                    throw new InvalidDataException("Invalid catalog path or reparse point.");
            }
        }
        CheckPath();
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        CheckPath();
        if (file.Length is <= 0 or > 262144) throw new InvalidDataException("Invalid catalog size.");
        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        return Parse(bytes);
    }

    public static FirmwareCatalog Parse(ReadOnlySpan<byte> json)
    {
        var data = JsonSerializer.Deserialize<Document>(json, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase, MaxDepth = 8, AllowDuplicateProperties = false,
            RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        });
        if (data is not { License: "MIT", Entries.Length: >= 1 and <= 512 })
            throw new InvalidDataException("Expected a non-empty MIT catalog.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var rules = ImmutableArray.CreateBuilder<Rule>();
        foreach (var row in data.Entries)
        {
            if (row == null || !Regex.IsMatch(row.Id, @"\A[a-z0-9][a-z0-9-]{0,63}\z") || !ids.Add(row.Id) ||
                !Valid(row.Match) || !new[] { row.TitleZh, row.TitleEn, row.StepsZh, row.StepsEn }.All(Clean))
                throw new InvalidDataException("Invalid firmware entry, selector or duplicate id.");
            var kind = row.ChannelKind switch
            {
                "web-updater" => FirmwareChannelKind.WebUpdater,
                "standalone-tool" => FirmwareChannelKind.OfficialTool,
                "bios-flash" => FirmwareChannelKind.BiosFlash,
                "support-page" => FirmwareChannelKind.SupportPage,
                _ => throw new InvalidDataException("Unknown firmware channel.")
            };
            var direct = row.DirectDownload;
            if (direct != null)
            {
                if (kind != FirmwareChannelKind.OfficialTool)
                    throw new InvalidDataException("Direct downloads require a standalone tool channel.");
                ValidateDownload(direct);
                direct = direct with
                {
                    AllowedHosts = direct.AllowedHosts.ToImmutableArray(),
                    ExpectedSigners = direct.ExpectedSigners?.ToImmutableArray()
                };
            }
            rules.Add(new(row.Match, new(row.Id, kind, ValidateUrl(row.Url),
                row.TitleZh, row.TitleEn, row.StepsZh, row.StepsEn, direct)));
        }
        return new(rules.ToImmutable());
    }

    private static bool Clean(string? value) => value is { Length: > 0 and <= 256 } && value.Trim() == value &&
        !value.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) is UnicodeCategory.Format or
            UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator) &&
        !value.Contains("://") && !value.Contains('\\');

    private static bool Valid(Selector s)
    {
        static bool Hex(string? value) => value is { Length: 4 } && value.All(char.IsAsciiHexDigit);
        if (s.Category != null && !Enum.GetNames<DeviceCategory>().Contains(s.Category) ||
            s.Vid != null && !Hex(s.Vid) || s.Pid != null && (s.Vid == null || s.Pid.Length == 0 ||
                s.Pid.Any(p => !Hex(p) || ProtocolMatcher.Blocked(Convert.ToUInt16(s.Vid, 16), Convert.ToUInt16(p, 16)))) ||
            s.Edid != null && (s.Vid != null || !DevicePackParser.ValidEdid(s.Edid)) ||
            s.Vendor != null && !Clean(s.Vendor) ||
            s.Prefix != null && (s.Prefix.Length == 0 || !s.Prefix.All(Clean))) return false;
        return s.Vid != null || s.Edid != null || s.Vendor != null || s.Prefix != null;
    }

    // Host fingerprints take priority. Older snapshots and the sandbox also carry model and vendor names.
    public FirmwareChannel? Match(Device device, HardwareFingerprint? identity = null)
    {
        // Imported snapshots can carry a USB pair directly in the device id instead of a host lookup.
        var pair = Regex.Match(device.Id, @"(?i)\A(?:VID_)?([0-9A-F]{4})(?::|&PID_)([0-9A-F]{4})\z");
        if (pair.Success)
        {
            var fromId = new HardwareFingerprint(Convert.ToUInt16(pair.Groups[1].Value, 16),
                Convert.ToUInt16(pair.Groups[2].Value, 16));
            if (ProtocolMatcher.Blocked(fromId.Vid, fromId.Pid)) return null;
            identity ??= fromId;
        }
        if (ProtocolMatcher.Blocked(identity?.Vid, identity?.Pid)) return null;
        const StringComparison ignore = StringComparison.OrdinalIgnoreCase;
        int Score(Selector s)
        {
            if (s.Category != null && s.Category != device.Category.ToString()) return 0;
            if (s.Edid != null && identity?.DisplayEdid != null)
                return s.Edid.Equals(identity.DisplayEdid, ignore) ? 4 : 0;
            if (s.Vid != null && identity?.Vid is ushort vid)
            {
                if (!s.Vid.Equals(vid.ToString("X4"), ignore)) return 0;
                if (s.Pid != null) return s.Pid.Contains(identity.Pid?.ToString("X4"), StringComparer.OrdinalIgnoreCase) ? 4 : 0;
            }
            if (s.Prefix?.Any(p => device.Model.StartsWith(p, ignore) &&
                (device.Model.Length == p.Length || !char.IsLetterOrDigit(device.Model[p.Length]))) == true) return 3;
            if (s.Vendor?.Equals(device.VendorKey, ignore) == true) return 2;
            return s.Vid != null && identity?.Vid != null ? 1 : 0;
        }
        return rules.Select(r => (r.Channel, Score: Score(r.Selector)))
            .Where(x => x.Score > 0).OrderByDescending(x => x.Score).Select(x => x.Channel).FirstOrDefault();
    }
}
