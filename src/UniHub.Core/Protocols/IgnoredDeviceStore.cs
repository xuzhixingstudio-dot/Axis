using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using UniHub.Shared;

namespace UniHub.Core.Protocols;

public static class HidExclusion
{
    // WindowsHid also checks the full ancestor chain before opening a device.
    public static bool Blocked(ushort vid, ushort pid) => ProtocolMatcher.Blocked(vid, pid) ||
        (vid, pid) is (0x1781, 0x0E3A) or (0x5E2A, 0x71B4);

    public static bool NonControl(ushort vid, ushort pid) =>
        (vid, pid) is (0x0DB0, 0xE5C3) or (0x2188, 0x7112);

    public static bool Excluded(ushort vid, ushort pid) => Blocked(vid, pid) || NonControl(vid, pid);

    public static bool Virtual(string? value) =>
        value?.Contains("ViGEm", StringComparison.OrdinalIgnoreCase) == true ||
        value?.Contains("UUYCInput", StringComparison.OrdinalIgnoreCase) == true;
}

public sealed class IgnoredDeviceStore
{
    public const int MaxBytes = 64 * 1024, MaxEntries = 256;
    private sealed record Document(int Version, ImmutableArray<IgnoredDevice> Devices);
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false, RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    private readonly string directory, file, guard;

    public IgnoredDeviceStore() : this(Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "UniHub")) { }

    public IgnoredDeviceStore(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        if (!Path.IsPathFullyQualified(directory) ||
            directory.Replace('\\', '/').StartsWith("//", StringComparison.Ordinal))
            throw new ArgumentException("Expected a local absolute directory.", nameof(directory));
        var parts = directory[Path.GetPathRoot(directory)!.Length..].Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Any(p => p.EndsWith('.') || p.EndsWith(' ') ||
            p.Contains(':') || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            throw new ArgumentException("Invalid ignore list directory.", nameof(directory));
        this.directory = Path.GetFullPath(directory);
        file = Path.Combine(this.directory, "ignored-devices.json");
        guard = Path.Combine(this.directory, "ignored-devices.lock");
    }

    private static void Check(string path)
    {
        for (FileSystemInfo? item = new FileInfo(path); item != null;
             item = item is FileInfo f ? f.Directory : ((DirectoryInfo)item).Parent)
        {
            try
            {
                if ((File.GetAttributes(item.FullName) & FileAttributes.ReparsePoint) != 0)
                    throw new UnauthorizedAccessException("Ignore list path contains a link.");
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { }
        }
    }

    private static string Id(string? id)
    {
        if (!IgnoredDevice.TryParseVidPid(id, out var vid, out var pid) || HidExclusion.Excluded(vid, pid))
            throw new InvalidDataException("Invalid device ID.");
        return IgnoredDevice.FormatVidPid(vid, pid);
    }

    private static IgnoredDevice Normalize(IgnoredDevice? device)
    {
        if (device == null || HidExclusion.Virtual(device.LocalName))
            throw new InvalidDataException("Invalid device.");
        return new(Id(device.Id), HardwareReport.CleanName(device.LocalName) ?? "HID");
    }

    // Only absence is an empty list. Readers may retain their last good snapshot on failure.
    public ImmutableArray<IgnoredDevice> Load()
    {
        Check(file);
        try
        {
            using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (input.Length > MaxBytes) throw new InvalidDataException("Ignore list too large.");
            var bytes = new byte[input.Length];
            input.ReadExactly(bytes);
            if (input.ReadByte() != -1) throw new InvalidDataException("Ignore list changed.");
            var data = JsonSerializer.Deserialize<Document>(bytes, Json);
            if (data is not { Version: 1, Devices.IsDefault: false } || data.Devices.Length > MaxEntries)
                throw new InvalidDataException("Invalid ignore list.");
            var devices = data.Devices.Select(Normalize).OrderBy(d => d.Id, StringComparer.Ordinal).ToImmutableArray();
            if (devices.DistinctBy(d => d.Id).Count() != devices.Length)
                throw new InvalidDataException("Duplicate device ID.");
            return devices;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return []; }
        catch (JsonException e) { throw new InvalidDataException("Invalid ignore list.", e); }
    }

    public ImmutableArray<IgnoredDevice> Update(IEnumerable<IgnoredDevice> additions, IEnumerable<string> removals,
        out ImmutableArray<string> addedIds)
    {
        Check(guard);
        Directory.CreateDirectory(directory);
        Check(guard);
        using var exclusive = new FileStream(guard, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        var devices = Load().ToDictionary(d => d.Id, StringComparer.Ordinal);
        foreach (var id in removals) devices.Remove(Id(id));
        var added = ImmutableArray.CreateBuilder<string>();
        foreach (var entry in additions)
        {
            var device = Normalize(entry);
            if (devices.TryAdd(device.Id, device)) added.Add(device.Id);
        }
        if (devices.Count > MaxEntries) throw new InvalidDataException("Too many ignored devices.");
        var result = devices.Values.OrderBy(d => d.Id, StringComparer.Ordinal).ToImmutableArray();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new Document(1, result), Json);
        if (bytes.Length > MaxBytes) throw new InvalidDataException("Ignore list too large.");
        var temp = Path.Combine(directory, $".ignored-devices-{Guid.NewGuid():N}.tmp");
        Check(temp);
        var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (output)
            {
                output.Write(bytes);
                output.Flush(true);
            }
            Check(guard);
            Check(file);
            Check(temp);
            File.Move(temp, file, overwrite: true);
        }
        catch { File.Delete(temp); throw; }
        addedIds = added.ToImmutable();
        return result;
    }
}
