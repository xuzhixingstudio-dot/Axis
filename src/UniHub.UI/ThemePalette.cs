using UniHub.Shared;

namespace UniHub.UI;

// Neutral OLED surfaces and gallery whites. The workbench shares the card surface.
internal sealed class ThemePalette(string id)
{
    public bool Dark { get; } = ThemeIds.Normalize(id) == ThemeIds.Dark;
    // Surface ladder: canvas → card → inset slot → raised control.
    public string Canvas => Dark ? "060606" : "F4F5F6";
    public string Card => Dark ? "111111" : "FFFFFF";
    public string Inset => Dark ? "1A1A1A" : "F1F3F6";
    // The trough of segmented capsules. In the gallery it is a shade deeper than any slot, so a white capsule floats in it.
    public string Well => Dark ? Inset : "EAEDF1";
    public string Edge => Dark ? "242424" : "E4E7EC";
    public string InsetEdge => Dark ? "2E2E2E" : "E6E9EE";
    public string Text => Dark ? "F5F5F5" : "111315";
    public string Secondary => Dark ? "A8A8A8" : "4E5663";
    // Small print. At least 4.5 : 1 on every surface it is used on, including the capsule trough.
    public string Muted => Dark ? "888888" : "626C7B";
    public string Accent => Dark ? IslandAction : Text;
    public string OnAccent => White;
    public string Selected => Dark ? IslandAction : Card;
    public string OnSelected => Text;
    public string SelectedDetail => Secondary;
    public (string Top, string Bottom) SelectedRim => Dark ? ("444444", "262626") : ("F4F6F8", "C3CAD3");
    // Three faint layers under a raised capsule: contact, body and air.
    public string ShadowNear => Dark ? "40000000" : "0E101318";
    public string ShadowBody => Dark ? "26000000" : "0A101318";
    public string ShadowAir => Dark ? "14000000" : "06101318";
    // Selected key caps sit among white caps, so they are tinted instead of raised.
    public string KeySelected => Dark ? Selected : "E3F4ED";
    public string OnKeySelected => Text;
    public string KeySelectedEdge => HeroMark;
    // Slider and fader knobs.
    public string Knob => Dark ? "D4D4D4" : "FFFFFF";
    public (string Top, string Bottom) KnobRim => Dark ? ("F5F5F5", "8C8C8C") : SelectedRim;
    public string KnobLine => Dark ? "565656" : "9AA3B0";
    public string HeroFill => Card;
    public string Hero => HeroFill;
    public string HeroEdge => Edge;
    public string HeroInsetEdge => InsetEdge;
    public string HeroText => Text;
    public string HeroSecondary => Dark ? Secondary : Muted;
    public string HeroAction => Dark ? "262626" : Card;
    public string OnHeroAction => Dark ? White : Text;
    public string HeroInset => Dark ? Inset : "F4F5F7";
    public string OnHeroInset => HeroText;
    public string HeroRule => HeroEdge;
    public string HeroTrack => Dark ? Track : "CBD2DC";
    public string HeroMark => Dark ? Mint : Pine;
    // The rail has to stay readable on a card and inside an inset slot, so it sits above both on the ladder.
    public string Track => Dark ? "333333" : "D9DEE5";
    public string Fill => Dark ? "E8E8E8" : Mint;
    public string Graph => Dark ? "E6E6E6" : Pine;
    public string Standby => Dark ? "2E2E2E" : "D5DAE1";
    public string MouseShell => Dark ? "E8E8E8" : "202428";
    public string MouseEdge => Dark ? HeroSecondary : "707980";
    public string MouseSeam => Dark ? "9A9A9A" : "62686D";
    public string MouseSide => Dark ? "0D0D0D" : "92999F";
    public string KeyFace => Dark ? Inset : "EEF2F5";
    public string KeyText => Dark ? Text : Pine;
    public string KeyEdge => Dark ? InsetEdge : Pine;
    public string KeyEdited => Dark ? "B4B4B4" : Pine;
    public string OnKeyEdited => Dark ? Card : White;
    public string DeadZone => Dark ? "444444" : "CCD2D8";
    public string RailTick => Dark ? Muted : "BCC3CB";
    public string Housing => Dark ? "242424" : "F0F3F5";
    public string Guide => Dark ? "383838" : "DCE2E6";
    public string Stem => Dark ? "8A8A8A" : "A7F3D0";
    public string StemCore => Dark ? "DCDCDC" : Mint;
    public string StemFoot => Dark ? "ADADAD" : Pine;
    public string Cap => Dark ? "4A4A4A" : Text;
    public string CapTop => Dark ? "666666" : "393E43";
    public string Spring => Dark ? "B0B0B0" : "9BA6AF";
    public string Base => Dark ? "3C3C3C" : "25282C";
    public string CapMark => Dark ? Text : "F7F8FA";
    public string Tone => Dark ? Text : Pine;
    public string Inactive => Dark ? Muted : "CDD1D5";
    public string SceneOff => Dark ? Muted : "C9CFD1";
    public string ProcessDot => Dark ? Muted : "B2B9BF";
    // Instrument glass: the dark window behind light bars, LEDs and screens, in both themes.
    public string Glass => Dark ? "0C0C0C" : "101216";
    public string GlassEdge => Dark ? "2E2E2E" : "1F2329";
    public string GlassOff => Dark ? "2E2E2E" : "2E343E";
    // Vector product shells (keyboard, screens, DIMMs) on cards.
    public string Shell => Dark ? "1C1C1C" : "E3E7EC";
    public string ShellEdge => Dark ? "333333" : "CDD3DA";
    public string Warning => Dark ? "F59E0B" : "B45309";
    public string OnWarning => Dark ? "0D0D0D" : "FFFFFF";
    public string WarningBand => Dark ? "40F59E0B" : "40D97706";
    public string WarningPanel => Dark ? "30261A" : "FEF3C7";
    public string MissingPanel => Dark ? WarningPanel : "FFF3DA";
    public string Fault => Dark ? "EF4444" : "DC2626";
    public string FaultPanel => Dark ? "351F24" : "FEF2F2";
    public string FaultEdge => Dark ? "5A2A2E" : "FBC8C8";
    public string Forbidden => Dark ? FaultPanel : "FEE2E2";
    // Workbench. A deeper trough separates the raised thumb from the card.
    public string Island => Hero;
    public string IslandEdge => Edge;
    public string IslandText => HeroText;
    public string IslandSecondary => HeroSecondary;
    public string IslandCaption => IslandSecondary;
    public string IslandUnit => HeroSecondary;
    public string IslandInset => HeroInset;
    public string IslandInsetEdge => HeroInsetEdge;
    public string OnIslandInset => OnHeroInset;
    public string IslandWell => Well;
    public (string Top, string Bottom) IslandRim => SelectedRim;
    public string IslandAction => HeroAction;
    public string OnIslandAction => OnHeroAction;
    public string IslandTrack => HeroTrack;
    public string IslandFill => Dark ? Text : Pine;
    public string IslandTick => Dark ? Muted : KnobLine;
    public string IslandRule => HeroRule;
    public string Core => Dark ? "171717" : HeroInset;
    public string CoreEdge => Dark ? "232323" : HeroInsetEdge;
    // Floating surfaces: drop-downs, menus, toasts.
    public string Popup => Dark ? "181818" : "FFFFFF";
    public string PopupEdge => Dark ? "333333" : "DDE1E7";
    public string ItemSelected => Dark ? "2A2A2A" : "EEF1F5";
    // Hover and press are washes over whatever fill a button has.
    public string Veil => Dark ? "14FFFFFF" : "0A000000";
    public string Sink => Dark ? "24FFFFFF" : "17000000";

    /// <summary>One-pixel light: the upper and lower end of an edge. Null for colors that are not an edge, such as a green outline.</summary>
    public (string Top, string Bottom)? Bevel(string edge) =>
        Dark && edge == CoreEdge ? ("2E2E2E", "1C1C1C") :
        edge == Edge ? Dark ? ("333333", "1E1E1E") : ("E9ECF0", "D5DAE1") :
        // Slots melt into the card above them and are only drawn at the bottom, so a box in a box is no second frame.
        edge == InsetEdge ? Dark ? ("2A2A2A", "1F1F1F") : ("F1F3F6", "DDE2E8") :
        edge == HeroEdge || edge == HeroInsetEdge || edge == CoreEdge || edge == PopupEdge || edge == GlassEdge || edge == ShellEdge || edge == ShellPartEdge || edge == KeyCapEdge || edge is GlassKeyEdge or GlassSlotEdge
            ? (Shade(edge, Dark ? 14 : 8), Shade(edge, Dark ? -8 : -12)) : null;

    /// <summary>The lit upper lip and the shaded lower lip of a button, matched to its own fill.</summary>
    public (string Top, string Bottom) Lip(string fill) => Bright(fill) ? ("CCFFFFFF", Dark ? "38000000" : "1F0F1318") : ("33FFFFFF", "0DFFFFFF");
    static bool Bright(string rgb) => rgb.Length == 6 && Enumerable.Range(0, 3).Sum(i => Convert.ToInt32(rgb.Substring(i * 2, 2), 16)) > 384;
    static string Shade(string rgb, int by) => string.Concat(Enumerable.Range(0, 3).Select(i => Math.Clamp(Convert.ToInt32(rgb.Substring(i * 2, 2), 16) + by, 0, 255).ToString("X2")));

    public string SwitchOff => Dark ? "3A3A3A" : "C9CFD7";
    public (string Top, string Bottom) SwitchRim => Dark ? ("33000000", "1FFFFFFF") : ("1F0F1318", "0A0F1318");
    public string SwitchKnob(bool on) => on || !Dark ? "FFFFFF" : "C8C8C8";
    public const string Mint = "10B981", Pine = "059669", TravelBand = "5510B981", Clear = "00000000", White = "FFFFFF";

    // ---- Key caps ----
    public string KeyCapFace => Dark ? "1E1E1E" : Card;
    public string KeyCapEdge => Dark ? "323232" : "CDD3DA";
    // The dished top of a cap: light from above that is gone half way down.
    public string KeyCapGloss => Dark ? "12FFFFFF" : "00FFFFFF";
    public string KeyCapFoot => Dark ? "00FFFFFF" : "0D0F1318";

    // ---- Plots: fan curve, sensitivity, equalizer, trend ----
    public string PlotGrid => Dark ? "292929" : "E0E4EA";
    public string PlotLane => Dark ? "161616" : "E9ECF0";
    public string PlotBar => "4010B981";
    public string PlotBarHot => "8010B981";
    public string PlotArea => Dark ? "4A10B981" : "3810B981";
    public string PlotAreaIdle => "1810B981";
    public string PlotAreaEnd => "0010B981";
    public string PlotProbe => Dark ? "8A8A8A" : "7B8494";
    public string ZoneFill => Dark ? "1AEF4444" : "12DC2626";
    public string ZoneHatch => Dark ? "40EF4444" : "33DC2626";
    public string BrandMark => Dark ? "F6F6F6" : "111315";
    public string Tip => BrandMark;
    public string TipText => Dark ? "0D0D0D" : "F7F8FA";
    public string TrendArea => Dark ? "24FFFFFF" : "2410B981";
    public string TrendAreaEnd => Dark ? "00FFFFFF" : "0010B981";

    // ---- Product stage and drawn hardware ----
    public string DialArc => Dark ? "3A3A3A" : "C9CFD7";
    public string DialMinor => Dark ? "2A2A2A" : "D8DDE3";
    public string DialFace => Dark ? Glass : Inset;
    public string DialPuck => Dark ? "1E1E1E" : "FFFFFF";
    public string DialPuckEdge => Dark ? "4A4A4A" : "B9C1CB";
    public string Desk => Dark ? "2A2A2A" : "CDD3DA";
    public string ShellPart => Dark ? "2A2A2A" : "FFFFFF";
    public string ShellPartEdge => Dark ? "4A4A4A" : "C1C9D2";
    public string ShellSeam => Dark ? "3A3A3A" : "C1C9D2";
    public string ShellFoot => Dark ? "2A2A2A" : "D3D9E0";
    public string ShellWell => Dark ? "0E0E0E" : "BFC7D0";
    public string DimmStick => Dark ? "262626" : "DDE2E8";
    public string DimmChip => Dark ? "161616" : "C5CBD3";
    public string DimmBoard => Dark ? "2D6A55" : "9FD8C2";
    public string StandEdge => Dark ? "2A2A2A" : "C9CFD6";
    public string StandCore => Dark ? "3A3A3A" : "E3E7EC";
    public string LampCore => Dark ? "F2FFFFFF" : "E6FFFFFF";
    public string SwatchEdge => Dark ? "40FFFFFF" : "26000000";
    public string Smoke => Dark ? "99000000" : "4D101318";
    public const string Contact = "C9A227", Gloss = "2EFFFFFF", GlossEnd = "00FFFFFF";

    // ---- Instrument glass. Screens, key pads and the remote are black hardware in both themes. ----
    public const string GlassPanel = "0A0A0A", GlassKey = "0E0E0E", GlassKeyHover = "1A1A1A", GlassKeyPressed = "242424", GlassKeyEdge = "2E2E2E", GlassSlot = "1A1A1A", GlassSlotEdge = "242424",
        GlassSlotHover = "262626", GlassSlotPressed = "323232", GlassDisabled = "121212", GlassRail = "2A2A2A", GlassText = "F5F5F5", GlassSecondary = "A8A8A8", GlassMuted = "8A8A8A", GlassFaint = "5A5A5A";
    public string GlassLit => Dark ? "1E1E1E" : "2A2F37";
    public const string PictureFar = "CC161616", PictureNear = "F0070707", PictureTag = "8C000000", PictureTagText = "E6FFFFFF", PictureOff = "F0060606";

    // ---- Light and channel colors. Data that is shown as itself, not interface colors. ----
    public const string Ice = "A9C9FF", Honey = "FBBF24", Violet = "A78BFA", ChannelRed = "EF4444", ChannelYellow = "EAB308", ChannelCyan = "06B6D4", ChannelBlue = "3B82F6", ChannelMagenta = "D946EF";
    public const uint MintRgb = 0x10B981;
    public static (string Name, uint Rgb)[] Lights =>
        [(Loc.ThemePalettePineGreen.Text, MintRgb), (Loc.GlacierBlue.Text, 0xA9C9FF), (Loc.PureWhite.Text, 0xFFFFFF), (Loc.WarmAmber.Text, 0xFBBF24), (Loc.CoralRed.Text, 0xF87171), (Loc.DuskViolet.Text, 0xA78BFA)];
    public static readonly uint[] Spectrum = [0xEF4444, 0xF59E0B, MintRgb, 0x38BDF8, 0x6366F1, 0xD946EF, 0xEF4444];
    public static readonly uint[] Finishes = [0xEEE9DF, 0x9EB2BD, 0x7F9084, 0xB58D70, 0x313840];

    public string Hover(string fill) => Dark && fill == IslandAction ? "323232" : Dark
        ? fill == KeyEdited ? "D9D9D9" : fill == Card ? "1E1E1E" : fill == Popup ? "242424" : "2A2A2A"
        : fill == Accent ? "373B40" : fill == Mint ? Pine : fill == Card || fill == Popup ? "F4F6F8" : "E6E9EE";
    public string Pressed(string fill) => Dark && fill == IslandAction ? "202020" : Dark ? fill == KeyEdited ? "C2C2C2" : "363636" : fill == Accent ? "2B2F34" : "DADFE5";
    public string DisabledText(bool island) => Dark ? "757575" : island ? Muted : "828B99";
    public string DisabledFill(bool island) => Dark ? Inset : island ? HeroInset : "EEF0F2";
}
