using System.Text.Json;
using System.Text.Json.Serialization;

namespace UniHub.UI;

internal sealed record UiSettings(Language? Language = null, bool SetupDismissed = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool AutoCheckUpdates = false)
{
    // The host security ledger rejects unknown fields. Keep presentation preferences in their own directory.
    internal static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "UniHub", "UI", "state.json");

    internal static UiSettings Load(string path)
    {
        try
        {
            var settings = JsonSerializer.Deserialize<UiSettings>(File.ReadAllText(path));
            return settings is { Language: null or UI.Language.Zh or UI.Language.En } ? settings : new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    internal bool Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var next = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(next, JsonSerializer.Serialize(this));
            File.Move(next, path, true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
