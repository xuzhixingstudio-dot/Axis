using System.Reflection;
using System.Text.RegularExpressions;

namespace UniHub.UI;

/// <summary>
/// The embedded control templates. Colors and durations are written as {{Name}} and filled from the palette, so a template
/// never carries its own hex value and both themes share one file. Text only, so it is checked without WinUI.
/// </summary>
internal static class StyleSheet
{
    public const string Resource = "UniHub.UI.Styles.Controls";

    public static string Read()
    {
        using var stream = typeof(StyleSheet).Assembly.GetManifestResourceStream(Resource)
            ?? throw new InvalidOperationException("Missing embedded control styles.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static IReadOnlyDictionary<string, string> Tokens(ThemePalette p, bool quiet)
    {
        static string Color(string hex) => "#" + (hex.Length == 6 ? "FF" + hex : hex);
        string Time(double ms) => quiet ? "0:0:0" : FormattableString.Invariant($"0:0:{ms / 1000:0.###}");
        return new Dictionary<string, string>
        {
            ["Quick"] = Time(MotionSpec.QuickMs), ["Settle"] = Time(MotionSpec.FadeMs),
            ["Text"] = Color(p.Text), ["Muted"] = Color(p.Muted), ["Disabled"] = Color(p.DisabledText(false)),
            ["Popup"] = Color(p.Popup), ["PopupEdge"] = Color(p.PopupEdge), ["ItemHover"] = Color(p.Hover(p.Popup)),
            ["ItemSelected"] = Color(p.ItemSelected), ["Mark"] = Color(ThemePalette.Mint), ["Pine"] = Color(ThemePalette.Pine), ["Veil"] = Color(p.Veil), ["Sink"] = Color(p.Sink)
        };
    }

    public static string Fill(string template, IReadOnlyDictionary<string, string> tokens) =>
        Regex.Replace(template, @"\{\{(\w+)\}\}", m => tokens.TryGetValue(m.Groups[1].Value, out var value) ? value
            : throw new InvalidOperationException("Unknown style token " + m.Value));
}
