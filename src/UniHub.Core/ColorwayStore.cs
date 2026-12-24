using System.Collections.Immutable;
using System.Text.Json;
using UniHub.Shared;

namespace UniHub.Core;

// Per-user appearance choices, separate from the safety ledger in state.json. A damaged file only loses colours.
public sealed class ColorwayStore
{
    private const int MaxBytes = 64 * 1024, MaxChoices = 256, MaxIdLength = 512;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        WriteIndented = true
    };
    private readonly string directory;
    private readonly string file;

    private sealed record Document(int Version, Dictionary<string, string>? Choices);

    /// <param name="directory">Chosen by the host, never by a pack or an IPC peer.</param>
    public ColorwayStore(string? directory = null)
    {
        this.directory = Path.GetFullPath(directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UniHub"));
        file = Path.Combine(this.directory, "device-colorways.json");
    }

    public ImmutableDictionary<string, string> Load()
    {
        var none = ImmutableDictionary<string, string>.Empty;
        try
        {
            RejectLinks();
            using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (input.Length > MaxBytes) return none;
            return JsonSerializer.Deserialize<Document>(input, Json) is { Version: 1, Choices: { Count: <= MaxChoices } saved }
                ? saved.Where(c => Valid(c.Key, c.Value)).ToImmutableDictionary() : none;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return none; }
    }

    /// <summary>Returns false when the choice could not be stored. The previous file is then intact.</summary>
    public bool TrySave(ImmutableDictionary<string, string> choices)
    {
        if (choices.Count > MaxChoices || !choices.All(c => Valid(c.Key, c.Value))) return false;
        string temp = Path.Combine(directory, $".{Guid.NewGuid():N}.tmp");
        bool created = false;
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new Document(1,
                choices.OrderBy(c => c.Key, StringComparer.Ordinal).ToDictionary()), Json);
            if (bytes.Length > MaxBytes) return false;
            RejectLinks();
            Directory.CreateDirectory(directory);
            RejectLinks();
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                output.Write(bytes);
                output.Flush(flushToDisk: true);
            }
            RejectLinks();
            File.Move(temp, file, overwrite: true);
            created = false;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceError("Cannot persist colorways: {0}", e.Message);
            return false;
        }
        finally
        {
            if (created)
                try { File.Delete(temp); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static bool Valid(string id, string? key) =>
        id.Length is > 0 and <= MaxIdLength && !id.Any(char.IsControl) && Colorways.ValidKey(key);

    // No reparse point on the file or on any folder above it.
    private void RejectLinks()
    {
        for (var path = file; path != null; path = Path.GetDirectoryName(path))
        {
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new UnauthorizedAccessException("Reparse points are prohibited in the colorway path.");
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { }
        }
    }
}
