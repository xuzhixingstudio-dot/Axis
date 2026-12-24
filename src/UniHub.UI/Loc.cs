using System.Globalization;
using System.Text.Json;

namespace UniHub.UI;

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<Language>))]
internal enum Language { Zh, En }

internal sealed record UiSettings(Language? Language = null, bool SetupDismissed = false)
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

// Read at display time so the native tray follows the same language as the window.
public static class TrayLabels
{
    public static string Tip => Loc.ProductName.Text;
    public static string Open => Loc.TrayOpen.Text;
    public static string Battery => Loc.TrayBattery.Text;
    public static string Exit => Loc.TrayExit.Text;
}

internal static partial class Loc
{
    internal static Language Current { get; private set; } = Language.Zh;
    internal static Language Default(CultureInfo culture) =>
        culture.TwoLetterISOLanguageName == "zh" ? Language.Zh : Language.En;
    internal static void Select(UiSettings settings) => Current = settings.Language ?? Default(CultureInfo.CurrentUICulture);
    internal static bool English => Current == Language.En;
    internal static bool ShowPlate(string title, string plate) =>
        plate.Length > 0 && !(English && title.Any(char.IsAsciiLetter) && !title.Any(c => c is >= '\u3400' and <= '\u9fff')
            && plate.Any(char.IsAsciiLetter));

    internal readonly record struct Entry(string Zh, string En)
    {
        public string Text => English ? En : Zh;
        public string Format(params object?[] values) => string.Format(CultureInfo.CurrentCulture, Text, values);
    }
}
