using System.Collections.Immutable;
using System.Text.Json;

namespace UniHub.SessionAgent;

internal sealed record SceneRule(string ProcessName, string SceneId);

internal sealed class SceneRuleStore
{
    internal static readonly ImmutableArray<SceneRule> Defaults =
    [
        new("cs2.exe", "competitive"), new("VALORANT-Win64-Shipping.exe", "competitive"),
        new("cod.exe", "competitive"), new("r5apex.exe", "competitive"), new("Overwatch.exe", "competitive")
    ];

    private const int MaxBytes = 64 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly string directory;
    private readonly string file;
    private readonly ImmutableArray<SceneRule> fallback;

    internal SceneRuleStore(string? directory = null, bool gameProfiles = false)
    {
        this.directory = Path.GetFullPath(directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UniHub"));
        file = Path.Combine(this.directory, gameProfiles ? "game-profiles.json" : "scene-rules.json");
        fallback = gameProfiles ? [] : Defaults;
    }

    internal ImmutableArray<SceneRule> Load()
    {
        CheckPath();
        try
        {
            using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (input.Length > MaxBytes) throw new InvalidDataException("Scene rules exceed 64 KiB.");
            var rules = JsonSerializer.Deserialize<ImmutableArray<SceneRule>>(input, Json);
            Validate(rules);
            return rules;
        }
        catch (FileNotFoundException) { return fallback; }
        catch (DirectoryNotFoundException) { return fallback; }
    }

    internal void Save(ImmutableArray<SceneRule> rules)
    {
        Validate(rules);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(rules, Json);
        if (bytes.Length > MaxBytes) throw new InvalidDataException("Scene rules exceed 64 KiB.");
        CheckPath();
        Directory.CreateDirectory(directory);
        CheckPath();
        string temp = Path.Combine(directory, $".{Guid.NewGuid():N}.tmp");
        bool created = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            CheckPath();
            RejectLink(temp);
            if (File.Exists(file)) File.Replace(temp, file, null);
            else File.Move(temp, file);
            created = false;
        }
        finally
        {
            if (created)
            {
                CheckPath();
                RejectLink(temp);
                File.Delete(temp);
            }
        }
    }

    internal static string Normalize(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;

    private static void Validate(ImmutableArray<SceneRule> rules)
    {
        if (rules.IsDefault) throw new InvalidDataException("Missing scene rules.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in rules)
        {
            if (rule == null || string.IsNullOrWhiteSpace(rule.ProcessName) ||
                rule.ProcessName != rule.ProcessName.Trim() || rule.ProcessName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                Normalize(rule.ProcessName) is "" or "." or ".." || !names.Add(Normalize(rule.ProcessName)) ||
                string.IsNullOrWhiteSpace(rule.SceneId) || rule.SceneId.Any(char.IsControl) || rule.SceneId != rule.SceneId.Trim())
                throw new InvalidDataException("Invalid or duplicate process-to-scene rule.");
        }
    }

    private void CheckPath()
    {
        var chain = new Stack<string>();
        for (var dir = new DirectoryInfo(directory); dir != null; dir = dir.Parent) chain.Push(dir.FullName);
        foreach (string path in chain) RejectLink(path);
        RejectLink(file);
    }

    private static void RejectLink(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new UnauthorizedAccessException("Reparse points are prohibited in the scene rule path.");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }
}
