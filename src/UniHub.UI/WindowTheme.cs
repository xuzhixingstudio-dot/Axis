using System.Runtime.InteropServices;

namespace UniHub.UI;

public static class WindowTheme
{
    internal static ThemePalette Current { get; private set; } = new(ThemeIds.Light);
    internal static ElementTheme Requested => Current.Dark ? ElementTheme.Dark : ElementTheme.Light;
    public static string Next => Current.Dark ? ThemeIds.Light : ThemeIds.Dark;
    public static void Select(string id) => Current = new(id);

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    public static void Apply(Window window)
    {
        if (window.Content is Element root) root.RequestedTheme = Requested;
        if (window.Content is Grid grid) { grid.Background = B(Current.Canvas); Dress(grid); }
        const int immersiveDarkMode = 20;
        int dark = Current.Dark ? 1 : 0;
        DwmSetWindowAttribute(WinRT.Interop.WindowNative.GetWindowHandle(window), immersiveDarkMode, ref dark, sizeof(int));
        if (window is MainWindow)
        {
            var bar = window.AppWindow.TitleBar;
            bar.ButtonBackgroundColor = ColorOf(Clear);
            bar.ButtonForegroundColor = ColorOf(Ink);
            bar.ButtonInactiveForegroundColor = ColorOf(Slate);
            bar.ButtonInactiveBackgroundColor = ColorOf(Clear);
            bar.ButtonHoverBackgroundColor = ColorOf(Current.Hover(CardFill));
            bar.ButtonHoverForegroundColor = ColorOf(Ink);
            bar.ButtonPressedBackgroundColor = ColorOf(Current.Pressed(CardFill));
            bar.ButtonPressedForegroundColor = ColorOf(Ink);
        }
    }

    // All four states in both themes. Whatever is missing here falls back to the system accent, which is blue.
    static IEnumerable<(string Key, string Color)> Brushes()
    {
        var p = Current;
        static IEnumerable<(string, string)> States(string key, string normal, string over, string pressed, string disabled) =>
            [(key, normal), (key + "PointerOver", over), (key + "Pressed", pressed), (key + "Disabled", disabled)];
        IEnumerable<(string, string)>[] sets =
        [
            States("ButtonBackground", p.Inset, p.Hover(p.Inset), p.Pressed(p.Inset), p.DisabledFill(false)),
            States("ButtonForeground", p.Text, p.Text, p.Text, p.DisabledText(false)),
            States("ButtonBorderBrush", p.InsetEdge, p.InsetEdge, p.InsetEdge, p.InsetEdge),
            States("AccentButtonBackground", p.Accent, p.Hover(p.Accent), p.Pressed(p.Accent), p.DisabledFill(false)),
            States("AccentButtonForeground", p.OnAccent, p.OnAccent, p.OnAccent, p.DisabledText(false)),
            States("AccentButtonBorderBrush", Clear, Clear, Clear, Clear),
            States("ComboBoxBackground", p.Inset, p.Hover(p.Inset), p.Pressed(p.Inset), p.DisabledFill(false)),
            States("ComboBoxForeground", p.Text, p.Text, p.Text, p.DisabledText(false)),
            States("ComboBoxBorderBrush", p.InsetEdge, p.PopupEdge, p.PopupEdge, p.InsetEdge),
            States("ComboBoxPlaceHolderForeground", p.Muted, p.Muted, p.Muted, p.DisabledText(false)),
            States("RadioButtonForeground", p.Text, p.Text, p.Text, p.DisabledText(false)),
            States("RadioButtonOuterEllipseFill", p.Inset, p.Hover(p.Inset), p.Pressed(p.Inset), p.DisabledFill(false)),
            States("RadioButtonOuterEllipseStroke", p.Muted, p.Secondary, p.Secondary, p.InsetEdge),
            States("RadioButtonOuterEllipseCheckedFill", Pine, Mint, Pine, p.DisabledFill(false)),
            States("RadioButtonOuterEllipseCheckedStroke", Pine, Mint, Pine, p.InsetEdge),
            States("TextControlButtonBackground", Clear, p.Veil, p.Sink, Clear),
            States("TextControlButtonForeground", p.Secondary, p.Text, p.Text, p.DisabledText(false)),
            [("TextControlBackground", p.Inset), ("TextControlBackgroundPointerOver", p.Hover(p.Inset)), ("TextControlBackgroundFocused", p.Inset), ("TextControlBackgroundDisabled", p.DisabledFill(false)),
             ("TextControlForeground", p.Text), ("TextControlForegroundPointerOver", p.Text), ("TextControlForegroundFocused", p.Text), ("TextControlForegroundDisabled", p.DisabledText(false)),
             ("TextControlBorderBrush", p.InsetEdge), ("TextControlBorderBrushPointerOver", p.PopupEdge), ("TextControlBorderBrushFocused", Mint), ("TextControlBorderBrushDisabled", p.InsetEdge),
             ("TextControlPlaceholderForeground", p.Muted), ("TextControlPlaceholderForegroundPointerOver", p.Muted), ("TextControlPlaceholderForegroundFocused", p.Muted), ("TextControlPlaceholderForegroundDisabled", p.DisabledText(false)),
             ("ComboBoxBackgroundFocused", p.Inset), ("ComboBoxForegroundFocused", p.Text), ("ComboBoxForegroundFocusedPressed", p.Text), ("ComboBoxBackgroundBorderBrushFocused", Mint),
             ("ComboBoxDropDownBackground", p.Popup), ("ComboBoxDropDownBorderBrush", p.PopupEdge), ("ComboBoxDropDownForeground", p.Text),
             ("ComboBoxDropDownGlyphForeground", p.Secondary), ("ComboBoxDropDownGlyphForegroundFocused", p.Secondary), ("ComboBoxDropDownGlyphForegroundFocusedPressed", p.Text), ("ComboBoxDropDownGlyphForegroundDisabled", p.DisabledText(false)),
             ("ComboBoxItemPillFillBrush", Mint), ("ProgressBarForeground", Mint), ("ProgressBarBackground", p.Track), ("RadioButtonCheckGlyphFill", ThemePalette.White),
             ("ToolTipBackgroundBrush", p.Popup), ("ToolTipBorderBrush", p.PopupEdge), ("ToolTipForegroundBrush", p.Text),
             ("ContentDialogBackground", p.Card), ("ContentDialogTopOverlay", p.Card), ("ContentDialogForeground", p.Text), ("ContentDialogBorderBrush", p.PopupEdge),
             ("ContentDialogSeparatorBorderBrush", p.Edge), ("ContentDialogSmokeFill", p.Smoke)]
        ];
        return sets.SelectMany(x => x);
    }

    /// <summary>Puts the palette on a control and everything it opens. Popups resolve their colors through their owner.</summary>
    internal static void Dress(Element owner)
    {
        foreach (var (key, color) in Brushes()) owner.Resources[key] = key.Contains("BorderBrush") ? Rim(color) : B(color);
        owner.Resources["TextControlSelectionHighlightColor"] = B(Pine);
    }

    internal static void StyleDialog(ContentDialog dialog)
    {
        dialog.RequestedTheme = Requested;
        dialog.Background = B(CardFill);
        dialog.Foreground = B(Ink);
        dialog.BorderBrush = Rim(Current.PopupEdge);
        Dress(dialog);
        if (Application.Current.Resources.TryGetValue("AccentButtonStyle", out var accent) && accent is Style style) dialog.PrimaryButtonStyle = style;
    }
}
