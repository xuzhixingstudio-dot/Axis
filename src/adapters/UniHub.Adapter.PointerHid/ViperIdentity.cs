using System.Text;
using System.Text.RegularExpressions;

namespace UniHub.Adapter.PointerHid;

// Finish of the mouse from its published product number. The identity text never leaves this class:
// callers get a colour key or nothing, so a serial number cannot reach a log, a snapshot or an export.
internal static partial class ViperIdentity
{
    // Product RZ01-0563. The next two digits are the finish on the vendor's own store pages:
    // 01 black, 02 white. Other finishes exist (03, 05) but have no declared colorway yet.
    [GeneratedRegex(@"(?<![0-9A-Z])RZ01-0563(?<finish>[0-9]{2})00(?![0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex Product();

    internal static string? Colorway(string? identity) =>
        identity != null && Product().Match(identity) is { Success: true } match
            ? match.Groups["finish"].Value switch { "01" => "black", "02" => "white", _ => null } : null;

    internal static string? Decode(byte[] request, byte[] reply) => ViperV4.Success(request, reply)
        ? Colorway(Encoding.ASCII.GetString(reply, 9, request[6]).TrimEnd('\0')) : null;
}
