using System.Globalization;

namespace UniHub.UI;

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<Language>))]
internal enum Language { Zh, En }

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
