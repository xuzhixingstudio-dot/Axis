using System.Text.RegularExpressions;
using UniHub.Shared;

namespace UniHub.Core.Firmware;

public sealed partial class FirmwareCatalog
{
    internal static Uri ValidateDownload(FirmwareDirectDownload tool)
    {
        if (tool.AllowedHosts is not { Count: > 0 and <= 32 } || tool.AllowedHosts.Any(h => !OfficialHosts.Contains(h)) ||
            tool.Kind is not ("exe" or "msi" or "zip") ||
            tool.FileName is not { Length: <= 128 } ||
            !Regex.IsMatch(tool.FileName, @"\A[A-Za-z0-9][A-Za-z0-9._() -]*\.[A-Za-z]+\z") ||
            tool.FileName.Contains("..") || !tool.FileName.EndsWith("." + tool.Kind, StringComparison.OrdinalIgnoreCase) ||
            Regex.IsMatch(tool.FileName, @"\A(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9]) *\.", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
            tool.CanLaunch && tool.ExpectedSigners is not { Count: > 0 } ||
            tool.ExpectedSigners?.All(Clean) == false || tool.MaxBytes is <= 0 or > 1L << 30 ||
            tool.ExpectedSha256 is { } hash && (hash.Length != 64 || !hash.All(char.IsAsciiHexDigit)) ||
            !Uri.TryCreate(tool.Url, UriKind.Absolute, out var uri) || !AllowedDownloadUri(uri, tool))
            throw new InvalidDataException("Invalid official download metadata.");
        return uri;
    }

    internal static bool AllowedDownloadUri(Uri uri, FirmwareDirectDownload tool) =>
        uri.IsAbsoluteUri && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort &&
        uri.UserInfo.Length == 0 && uri.Fragment.Length == 0 &&
        uri.OriginalString.Length <= 4096 && !uri.OriginalString.Any(c => char.IsControl(c) || c == '\\') &&
        OfficialHosts.Contains(uri.Host) && tool.AllowedHosts.Contains(uri.Host, StringComparer.Ordinal);

    // The sandbox supplies a local callback. Its demo metadata never enters the on-disk catalog.
    public FirmwareCatalog WithSimulatedDownloads() => new([.. rules.Select(rule =>
        rule.Channel.Kind != FirmwareChannelKind.OfficialTool ? rule : rule with
        {
            Channel = rule.Channel with
            {
                DirectDownload = new(rule.Channel.Url.AbsoluteUri, [rule.Channel.Url.Host],
                    "Demo-Updater.exe", "exe", ["Axis Demo"])
            }
        })]);
}
