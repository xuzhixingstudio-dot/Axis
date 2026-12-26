using System.Collections.Immutable;

namespace UniHub.Shared;

// Local session only. Mint a fresh random key for the in-memory lookup table.
// Never use a device path, serial, persistent identifier or derived fingerprint.
public sealed record UnmatchedDevice(string Key, string LocalName, string Connection, int Interfaces, string? Summary)
{
    // Host issues Guid.NewGuid().ToString("N") and checks membership on every request.
    public string Key { get; } = Guid.TryParseExact(Key, "N", out var id) && id.Version == 4
        ? id.ToString("N") : throw new ArgumentException("Expected a random session key.", nameof(Key));
}

public sealed record IgnoredDevice(string Id, string LocalName)
{
    public static string FormatVidPid(ushort vid, ushort pid) => $"{vid:X4}:{pid:X4}";

    public static bool TryParseVidPid(string? id, out ushort vid, out ushort pid)
    {
        vid = pid = 0;
        if (id is not { Length: 9 } || id[4] != ':') return false;
        for (int i = 0; i < id.Length; i++)
            if (i != 4 && !char.IsAsciiHexDigit(id[i])) return false;
        vid = Convert.ToUInt16(id[..4], 16);
        if (vid == 0) return false;
        pid = Convert.ToUInt16(id[5..], 16);
        return true;
    }
}

public sealed record IgnoreUnmatchedDevices(ImmutableArray<string> Keys) : HubCommand;
public sealed record RestoreIgnoredDevices(ImmutableArray<string> DeviceIds) : HubCommand;

public sealed record PrepareHardwareReport(ImmutableArray<string> Keys, string? Model) : HubCommand;

// The blank form URL is constant. Never append report data to its path, query or fragment.
public sealed record HardwareReportDraft(string Json, string BlankIssueUrl, int DeviceCount);

public sealed record ProtocolPackImportPreview(bool Valid, string PackName, string? Version,
    ImmutableArray<string> RecognizedDevices, string? Error);

// Recognition only. Confirm the exact validated preview in this session, never
// reopen a caller-supplied path or grant the pack a command or driver binding.
public interface IProtocolPackImporter
{
    Task<ProtocolPackImportPreview> PickAndPreviewAsync(CancellationToken cancellationToken);
    Task<Outcome> ImportAsync(ProtocolPackImportPreview preview, CancellationToken cancellationToken);
}
