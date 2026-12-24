using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using UniHub.Shared;

namespace UniHub.Core;

// Store numbers, never parse the translated summaries shown to the user.
public sealed record ExperimentalChange(ExperimentalDeviceFingerprint Fingerprint, string Name,
    ExperimentalOperation Operation, int Previous, int Applied);
public sealed record ExperimentalRecord(string DeviceId, ExperimentalConsentRecord? Consent,
    string? Connection, ExperimentalChange? Change, ExperimentalOperation? Fault);

public sealed class ExperimentalConsentStore
{
    private sealed record Ledger(int Version, ImmutableArray<ExperimentalRecord> Records);
    private static readonly JsonSerializerOptions Json = new()
    {
        AllowDuplicateProperties = false, RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<ExperimentalOperation>(allowIntegerValues: false) }
    };
    private readonly string directory, file;

    public ExperimentalConsentStore(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        if (!Path.IsPathFullyQualified(directory) ||
            directory.Replace('\\', '/').StartsWith("//", StringComparison.Ordinal))
            throw new ArgumentException("Expected a local absolute directory.", nameof(directory));
        var parts = directory[Path.GetPathRoot(directory)!.Length..].Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Any(p => p.EndsWith('.') || p.EndsWith(' ') ||
            p.Contains(':') || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            throw new ArgumentException("Invalid experimental state directory.", nameof(directory));
        this.directory = Path.GetFullPath(directory);
        file = Path.Combine(this.directory, "experimental.json");
    }

    private static void Check(string path)
    {
        for (FileSystemInfo? item = new FileInfo(path); item != null;
             item = item is FileInfo f ? f.Directory : ((DirectoryInfo)item).Parent)
        {
            try
            {
                if ((File.GetAttributes(item.FullName) & FileAttributes.ReparsePoint) != 0)
                    throw new UnauthorizedAccessException("Experimental state path contains a link.");
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { }
        }
    }

    private static bool Valid(ExperimentalDeviceFingerprint? f) =>
        f is { VendorId: 0x046D, ProductId: > 0, DeviceIdentityHash.Length: 64 } &&
        f.DeviceIdentityHash.All(char.IsAsciiHexDigit) && !string.IsNullOrWhiteSpace(f.FirmwareVersion)
        && !string.IsNullOrWhiteSpace(f.AppVersion);

    private static void Validate(Ledger? data)
    {
        HashSet<string> seen = [];
        if (data is not { Version: 1, Records.IsDefault: false })
            throw new InvalidDataException("Invalid experimental state.");
        foreach (var r in data.Records)
        {
            if (r == null || string.IsNullOrWhiteSpace(r.DeviceId) || !seen.Add(r.DeviceId) ||
                r.Consent is { } g && (g.DeviceId != r.DeviceId || !Valid(g.Fingerprint) ||
                    g.GrantedAtUtc == default || g.GrantedAtUtc.Offset != TimeSpan.Zero ||
                    string.IsNullOrWhiteSpace(r.Connection) || g.Operations.IsDefaultOrEmpty ||
                    g.Operations.Any(op => !Enum.IsDefined(op)) || g.Operations.Distinct().Count() != g.Operations.Length) ||
                r.Change is { } c && (!Valid(c.Fingerprint) || !Enum.IsDefined(c.Operation) ||
                    string.IsNullOrWhiteSpace(c.Name) || c.Previous <= 0 || c.Applied <= 0 || c.Previous == c.Applied) ||
                r.Fault is { } fault && !Enum.IsDefined(fault))
                throw new InvalidDataException("Invalid experimental device record.");
        }
    }

    public ImmutableArray<ExperimentalRecord> Load()
    {
        Check(file);
        try
        {
            using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var data = JsonSerializer.Deserialize<Ledger>(input, Json);
            Validate(data);
            return data!.Records;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return []; }
    }

    // One hardware owner. Merge each device separately, and never replace a damaged file.
    public void Save(ExperimentalRecord record)
    {
        string guard = Path.Combine(directory, "experimental.lock");
        Check(guard);
        Directory.CreateDirectory(directory);
        Check(guard);
        using var exclusive = new FileStream(guard, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        var data = new Ledger(1, [.. Load().Where(r => r.DeviceId != record.DeviceId), record]);
        Validate(data);
        var temp = Path.Combine(directory, $".experimental-{Guid.NewGuid():N}.tmp");
        using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(output, data, Json);
            output.Flush(true);
        }
        Check(file);
        Check(temp);
        File.Move(temp, file, overwrite: true);
    }
}
