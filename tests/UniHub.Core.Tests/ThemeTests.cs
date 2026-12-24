using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using UniHub.UI;

namespace UniHub.Core.Tests;

public sealed class ThemeTests : IDisposable
{
    readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("UniHub-theme-");
    StatePersistence Store => new(directory.FullName);
    public void Dispose() => directory.Delete(true);

    [Fact]
    public void ThemeChangesMergeWithLocksAndHudPosition()
    {
        Assert.Equal("3a3", Store.Load().State.Theme);
        Assert.True(Store.TryRecord(new("pointer", CapabilityId.Dpi)));
        Assert.True(Store.TrySaveTheme("3a2"));
        Assert.True(Store.TrySavePosition(new(4, 5)));
        Assert.Equal("3a2", Store.Load().State.Theme);
        Assert.True(Store.TrySaveTheme("invalid"));
        var (state, diagnostic) = Store.Load();
        Assert.Null(diagnostic);
        Assert.Equal("3a3", state.Theme);
        Assert.Equal(new FloatingHudPosition(4, 5), state.FloatingHudPosition);
        Assert.Contains(new CapabilityLock("pointer", CapabilityId.Dpi), state.DegradedCapabilities);
    }

    [Theory]
    [InlineData("")]
    [InlineData(",\"Theme\":\"unknown\"")]
    [InlineData(",\"Theme\":null")]
    [InlineData(",\"Theme\":5")]
    [InlineData(",\"Theme\":{\"invalid\":true}")]
    public void MissingOrMalformedPreferenceDoesNotInvalidateLocks(string preference)
    {
        File.WriteAllText(Path.Combine(directory.FullName, "state.json"),
            """{"Version":1,"DegradedCapabilities":[],"DegradedVcps":[{"DeviceId":"display","Code":16}]""" + preference + "}");
        var (state, diagnostic) = Store.Load();
        Assert.Null(diagnostic);
        Assert.Equal("3a3", state.Theme);
        Assert.Contains(new VcpLock("display", 16), state.DegradedVcps);
    }

    [Theory]
    [InlineData("3a3", "light", "111315")]
    [InlineData("3a2", "dark", "F6F6F6")]
    public void HorizonMatchesTheApprovedMark(string id, string theme, string color)
    {
        static string Root([CallerFilePath] string file = "") => Path.GetFullPath("../..", Path.GetDirectoryName(file)!);
        var svg = System.Xml.Linq.XElement.Load(Path.Combine(Root(), "assets/brand", $"axis-mark-{theme}.svg"));
        var path = Assert.Single(svg.Elements(svg.Name.Namespace + "path"));
        Assert.Equal("0 0 64 64", svg.Attribute("viewBox")!.Value);
        Assert.Equal("#" + color, path.Attribute("fill")!.Value);
        Assert.Equal(color, new ThemePalette(id).BrandMark);
        Assert.Contains(path.Attribute("d")!.Value, File.ReadAllText(Path.Combine(Root(), "src/UniHub.UI/MainWindow.cs")));
    }

    [Theory]
    [InlineData("3a3", "F4F5F6", "FFFFFF")]
    [InlineData("3a2", "060606", "111111")]
    public void IslandSharesTheCardSurfaceAndKeepsHighContrastType(string id, string canvas, string card)
    {
        var p = new ThemePalette(id);
        Assert.Equal(canvas, p.Canvas);
        Assert.Equal(card, p.Card);
        Assert.Equal(card, p.HeroFill);
        Assert.Equal(card, p.Island);
        Assert.Equal(p.Bevel(p.Edge), p.Bevel(p.IslandEdge));
        Assert.True(Contrast(p.Canvas, p.Text) > 15);
        Assert.True(Contrast(p.HeroText, p.Hero) > 15);
        Assert.True(Contrast(p.Text, p.Card) > Contrast(p.Secondary, p.Card));
        Assert.True(Contrast(p.Secondary, p.Card) >= 4.5);
        Assert.True(Contrast(p.HeroText, p.Hero) > Contrast(p.HeroSecondary, p.Hero));
        Assert.True(Contrast(p.HeroSecondary, p.Hero) >= 4.5);
        Assert.True(Contrast(p.Accent, p.OnAccent) > 15);
        Assert.True(Contrast(p.HeroAction, p.OnHeroAction) > 15);
        Assert.True(Contrast(p.HeroInset, p.OnHeroInset) > 10);
    }

    [Fact]
    public void ThemeCannotReplaceUnreadableSafetyState()
    {
        var path = Path.Combine(directory.FullName, "state.json");
        File.WriteAllText(path, "{");
        Assert.False(Store.TrySaveTheme("3a2"));
        Assert.True(Store.Load().State.RequiresVerification);
        Assert.Equal("{", File.ReadAllText(path));
    }

    [Fact]
    public void GraphiteUsesCharcoalControlsAndBrightReadings()
    {
        var p = new ThemePalette(ThemeIds.Dark);
        Assert.Equal("262626", p.Accent);
        Assert.Equal("F5F5F5", p.HeroText);
        Assert.Equal("262626", p.HeroAction);
        Assert.Equal("FFFFFF", p.OnHeroAction);
        Assert.Equal("1A1A1A", p.HeroInset);
        Assert.Equal("333333", p.HeroTrack);
        Assert.Equal(ThemePalette.Mint, p.HeroMark);
        Assert.Equal("E6E6E6", p.Graph);
        Assert.True(Contrast(p.IslandFill, p.HeroTrack) > 10);
        Assert.True(Contrast(p.Fill, p.Track) > 8);
        Assert.True(Contrast(ThemePalette.Mint, p.Track) >= 4.5);
        Assert.True(Contrast(p.Knob, p.Track) > 8);
        Assert.True(Light(p.KnobRim.Top) > Light(p.Knob) && Light(p.Knob) > Light(p.KnobRim.Bottom));
    }

    [Fact]
    public void OledSurfacesAndTypeAreNeutral()
    {
        var p = new ThemePalette("3a2");
        Assert.Equal("1A1A1A", p.Inset);
        // An empty rail must stay visible on a card and inside a slot.
        Assert.Equal("333333", p.Track);
        Assert.Equal("242424", p.Edge);
        Assert.Equal("2E2E2E", p.InsetEdge);
        Assert.Equal("F5F5F5", p.Text);
        Assert.Equal("A8A8A8", p.Secondary);
        Assert.Equal("888888", p.Muted);
        Assert.Equal("A8A8A8", p.HeroSecondary);
        Assert.Equal("2E2E2E", p.HeroInsetEdge);
        foreach (var color in new[] { p.Canvas, p.Card, p.Inset, p.Hero, p.HeroInset, p.HeroInsetEdge,
            p.Island, p.IslandEdge, p.IslandInset, p.IslandTrack, p.IslandFill, p.Core, p.Popup, p.PopupEdge, p.ItemSelected, p.SwitchOff,
            p.Shell, p.ShellEdge, p.Glass, p.GlassEdge, p.GlassOff, p.Track, p.Fill, p.Housing, p.Stem,
            p.Hover(p.Card), p.Pressed(p.Inset), p.DisabledFill(false), p.DisabledText(true) })
        {
            Assert.Equal(color[..2], color[2..4]);
            Assert.Equal(color[..2], color[4..]);
        }
    }

    [Fact]
    public void GalleryReadingsAndControlsStayLegibleOnWhiteAndInsideSlots()
    {
        var p = new ThemePalette(ThemeIds.Light);
        Assert.Equal(("FFFFFF", "111315", "626C7B"), (p.Island, p.HeroText, p.HeroSecondary));
        Assert.Equal(("F4F5F7", "F4F5F7", "E6E9EE"), (p.Core, p.IslandInset, p.HeroInsetEdge));
        Assert.Equal(("EAEDF1", "FFFFFF", "111315"), (p.IslandWell, p.IslandAction, p.OnIslandAction));
        Assert.Equal(("CBD2DC", "059669", "059669"), (p.IslandTrack, p.IslandFill, p.HeroMark));
        Assert.True(Light(p.IslandTick) < Light(p.IslandTrack));
        foreach (var surface in new[] { p.Island, p.Core, p.IslandInset, p.IslandWell, p.IslandAction })
            foreach (var ink in new[] { p.IslandText, p.IslandSecondary, p.IslandUnit })
                Assert.True(Contrast(ink, surface) >= 4.5, $"{ink} on {surface}");
        foreach (var surface in new[] { p.IslandInset, p.IslandAction })
            foreach (var fill in new[] { surface, p.Hover(surface), p.Pressed(surface) })
                Assert.True(Contrast(p.OnIslandInset, fill) >= 4.5, $"{p.OnIslandInset} on {fill}");
        Assert.True(Contrast(p.DisabledText(true), p.DisabledFill(true)) >= 4.5);
    }

    [Theory]
    [InlineData("3a3")]
    [InlineData("3a2")]
    public void RailsAndFloatingSurfacesStandOutFromWhatTheyLieOn(string id)
    {
        var p = new ThemePalette(id);
        foreach (var under in new[] { p.Card, p.Inset }) Assert.True(Contrast(p.Track, under) > 1.2, $"{p.Track} on {under}");
        Assert.True(Contrast(p.IslandTrack, p.Island) > 1.2);
        Assert.True(Contrast(p.Fill, p.Track) > 1.8);
        Assert.True(Contrast(p.IslandText, p.Island) > 12);
        Assert.True(Contrast(p.IslandSecondary, p.Island) >= 4.5);
        Assert.True(Contrast(p.IslandAction, p.OnIslandAction) > 12);
        Assert.True(Contrast(p.OnIslandInset, p.IslandInset) > 10);
        Assert.True(Contrast(p.HeroText, p.Core) > 10);
        Assert.True(Contrast(p.HeroSecondary, p.Core) >= 4.5);
        Assert.True(Contrast(p.Text, p.Popup) > 12);
        Assert.NotEqual(p.ItemSelected, p.Popup);
        foreach (var fill in new[] { p.Inset, p.Card, p.Accent, p.Popup })
            Assert.Equal(3, new[] { fill, p.Hover(fill), p.Pressed(fill) }.Distinct().Count());
    }

    [Theory]
    [InlineData("3a3")]
    [InlineData("3a2")]
    public void SmallPrintIsReadableOnEverySurface(string id)
    {
        var p = new ThemePalette(id);
        foreach (var under in new[] { p.Canvas, p.Card, p.Inset, p.Well, p.Popup })
            foreach (var ink in new[] { p.Muted, p.Secondary })
                Assert.True(Contrast(ink, under) >= 4.5, $"{ink} on {under}: {Contrast(ink, under):F2}");
        // Attention text sits on cards and on its own panel.
        foreach (var under in new[] { p.Card, p.Inset, p.WarningPanel }) Assert.True(Contrast(p.Warning, under) >= 4.5, $"{p.Warning} on {under}");
        Assert.True(Contrast(p.OnWarning, p.Warning) >= 4.5);
        Assert.True(Contrast(p.IslandTick, p.Island) >= 2);
        // Labels on instrument glass, which is black in both themes.
        Assert.True(Contrast(ThemePalette.GlassMuted, ThemePalette.GlassKey) >= 4.5);
        // Muted stays the quietest of the three.
        Assert.True(Contrast(p.Text, p.Card) > Contrast(p.Secondary, p.Card) && Contrast(p.Secondary, p.Card) > Contrast(p.Muted, p.Card));
    }

    [Fact]
    public void ChosenCapsulesInTheGalleryAreWhiteRaisedAndNeverBlack()
    {
        var p = new ThemePalette(ThemeIds.Light);
        Assert.Equal(("FFFFFF", "111315", "059669"), (p.Selected, p.OnSelected, ThemePalette.Pine));
        Assert.True(Contrast(p.OnSelected, p.Selected) > 15);
        Assert.True(Contrast(p.SelectedDetail, p.Selected) >= 4.5);
        // Lit above, shaded below, and the lower edge is what separates it from a white card.
        Assert.True(Light(p.SelectedRim.Top) > Light(p.SelectedRim.Bottom));
        Assert.True(Contrast(p.SelectedRim.Bottom, p.Card) > 1.5);
        Assert.True(Light(p.Well) < Light(p.Inset) && Light(p.Well) < Light(p.Selected));
        // A shadow you notice only when it is gone: three layers, together below a tenth of black.
        int[] layers = [.. new[] { p.ShadowNear, p.ShadowBody, p.ShadowAir }.Select(c => Convert.ToInt32(c[..2], 16))];
        Assert.True(layers[0] > layers[1] && layers[1] > layers[2] && layers[2] > 0);
        Assert.InRange(layers.Sum() / 255d, .03, .13);
        // The same goes for slider knobs, and selected key caps are tinted, not filled with ink.
        Assert.Equal("FFFFFF", p.Knob);
        Assert.True(Contrast(p.OnKeySelected, p.KeySelected) > 12 && Light(p.KeySelected) > .75);
        var dark = new ThemePalette(ThemeIds.Dark);
        Assert.Equal(("262626", "F5F5F5"), (dark.Selected, dark.OnSelected));
        Assert.True(Contrast(dark.Selected, dark.OnSelected) > 13);
        Assert.True(Contrast(dark.SelectedDetail, dark.Selected) >= 4.5);
        Assert.Equal(ThemePalette.Mint, dark.KeySelectedEdge);
        Assert.True(Contrast(dark.OnKeySelected, dark.KeySelected) > 12);
    }

    [Theory]
    [InlineData("3a2")]
    [InlineData("3a3")]
    public void IslandCapsulesStayRaisedDuringInteraction(string id)
    {
        var p = new ThemePalette(id);
        Assert.Equal(p.Dark ? ("444444", "262626") : ("F4F6F8", "C3CAD3"), p.IslandRim);
        Assert.True(Light(p.IslandWell) < Light(p.IslandAction));
        Assert.True(Contrast(p.Accent, p.OnAccent) > 15);
        foreach (var fill in new[] { p.IslandAction, p.Hover(p.IslandAction), p.Pressed(p.IslandAction) })
        {
            Assert.True(p.Dark ? Light(fill) < .04 : Light(fill) > .65);
            Assert.True(Contrast(p.IslandText, fill) > 11);
        }
    }

    [Theory]
    [InlineData("3a3", "E9ECF0", "D5DAE1")]
    [InlineData("3a2", "333333", "1E1E1E")]
    public void EdgesAreLitFromAbove(string id, string top, string bottom)
    {
        var p = new ThemePalette(id);
        Assert.Equal((top, bottom), p.Bevel(p.Edge));
        foreach (var edge in new[] { p.Edge, p.InsetEdge, p.CoreEdge, p.PopupEdge, p.GlassEdge, p.ShellEdge, p.KeyCapEdge })
        {
            var (upper, lower) = p.Bevel(edge)!.Value;
            Assert.True(Light(upper) > Light(lower), $"{edge}: {upper} {lower}");
            if (p.Dark) Assert.All([upper, lower], c => Assert.True(c[..2] == c[2..4] && c[..2] == c[4..]));
        }
        // Colors that carry a state are never blended.
        Assert.All([ThemePalette.Mint, ThemePalette.Pine, ThemePalette.Clear, p.Fault], c => Assert.Null(p.Bevel(c)));
        // Every button has a lit lip and a darker foot, on bright and on dark fills.
        static int Alpha(string c) => Convert.ToInt32(c[..2], 16);
        Assert.StartsWith("CCFFFFFF", p.Lip(ThemePalette.White).Top);
        Assert.EndsWith(p.Dark ? "000000" : "0F1318", p.Lip(ThemePalette.White).Bottom);
        Assert.True(Light(p.SelectedRim.Top) > Light(p.SelectedRim.Bottom));
        Assert.True(Alpha(p.Lip("111315").Top) > Alpha(p.Lip("111315").Bottom));
    }

    [Fact]
    public void EveryDarkSurfaceTokenIsNeutralAndEveryTokenIsAColor()
    {
        string[] tinted = ["Warning", "WarningPanel", "WarningBand", "MissingPanel", "Fault", "FaultPanel", "FaultEdge", "Forbidden", "DimmBoard", "PlotBar", "PlotBarHot",
            "PlotArea", "PlotAreaIdle", "PlotAreaEnd", "ZoneFill", "ZoneHatch", "ShadowNear", "ShadowBody", "ShadowAir", "KeySelectedEdge", "HeroMark"];
        foreach (var id in new[] { ThemeIds.Dark, ThemeIds.Light })
            foreach (var token in typeof(ThemePalette).GetProperties().Where(x => x.PropertyType == typeof(string)))
            {
                var color = (string)token.GetValue(new ThemePalette(id))!;
                Assert.Matches("^([0-9A-F]{6}|[0-9A-F]{8})$", color);
                if (id == ThemeIds.Dark && !tinted.Contains(token.Name)) Assert.True(color[^6..^4] == color[^4..^2] && color[^4..^2] == color[^2..], $"{token.Name} {color}");
            }
    }

    [Fact]
    public void NoColorIsWrittenOutsideThePalette()
    {
        static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
        var files = Directory.GetFiles(Path.Combine(Here(), "../../src/UniHub.UI"), "*.cs");
        Assert.True(files.Length > 40);
        foreach (var file in files.Where(f => Path.GetFileName(f) != "ThemePalette.cs"))
            foreach (var line in File.ReadLines(file))
                Assert.False(Regex.IsMatch(line, @"""(?:[0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})""|\b0x[0-9A-Fa-f]{6}(?:[0-9A-Fa-f]{2})?\b|(?<![\w.])Colors\.[A-Z]"), $"{Path.GetFileName(file)}: {line.Trim()}");
    }

    [Fact]
    public void ButtonsAndTypeFollowOneScale()
    {
        double[] heights = [ControlDisplay.Small, ControlDisplay.Regular, ControlDisplay.Large];
        Assert.Equal([12, 15, 18], heights.Select(ControlDisplay.Padding));
        // Side padding stays just inside the radius of the capsule at every size.
        Assert.All(heights, h => Assert.InRange(ControlDisplay.Padding(h) / (h / 2), .85, .95));
        Assert.Equal([13, 13, 14], heights.Select(ControlDisplay.Label));
        // Large readings use the display cut and tighten with size, engineering values are left alone.
        Assert.False(ControlDisplay.IsDisplay(24));
        Assert.Equal(0, ControlDisplay.Tracking(13));
        int[] tracking = [.. new[] { 28d, 46, 64, 76 }.Select(ControlDisplay.Tracking)];
        Assert.All(tracking, t => Assert.InRange(t, -40, -1));
        Assert.Equal(tracking.OrderDescending(), tracking);
        Assert.InRange(LayoutPlan.For(1440).Hero, 46, 76);
        Assert.InRange(LayoutPlan.For(2560).Hero, 46, 76);
    }

    [Fact]
    public void OnlyTheTypeIsBrightInsideTheOledReadout()
    {
        var dark = new ThemePalette(ThemeIds.Dark);
        Assert.Equal(dark.Card, dark.Island);
        Assert.Equal("171717", dark.Core);
        Assert.Equal(("2E2E2E", "1C1C1C"), dark.Bevel(dark.CoreEdge));
        Assert.True(Contrast(dark.HeroText, dark.Core) > 15);
        Assert.True(Light(dark.Island) < Light(dark.Core) && Light(dark.Core) < Light(dark.Inset));
        var light = new ThemePalette(ThemeIds.Light);
        Assert.Equal(light.Hero, light.Island);
    }

    static double Light(string rgb)
    {
        double Linear(int offset)
        {
            double x = Convert.ToInt32(rgb.Substring(offset, 2), 16) / 255d;
            return x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4);
        }
        return .2126 * Linear(0) + .7152 * Linear(2) + .0722 * Linear(4);
    }
    static double Contrast(string a, string b)
    {
        var x = Light(a);
        var y = Light(b);
        return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
    }

    [Fact]
    public void LockedTracksAndRpmSeparatorsAreUnambiguous()
    {
        Assert.Equal(.45, ControlDisplay.Opacity(false));
        Assert.Equal(1, ControlDisplay.Opacity(true));
        Assert.Equal("风扇 1 · 0 RPM", ControlDisplay.FanLabel("风扇 1") + " 0 RPM");
    }
}
