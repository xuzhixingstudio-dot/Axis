namespace UniHub.UI;

// Neutral silhouettes use only the active palette. A missing photo never removes the instrument.
internal static partial class Kit
{
    public static Element HeadsetArt()
    {
        var c = new Canvas { Width = 190, Height = 224 };
        var band = Disc(166, B(Clear));
        band.Stroke = B(P.MouseShell);
        band.StrokeThickness = 12;
        Put(c, band, 12, 14);
        Put(c, Slab(138, 84, P.Island, 40), 26, 96);
        foreach (var x in new[] { 4, 132 })
        {
            var cup = Slab(54, 100, P.MouseShell, 25, P.MouseEdge);
            cup.RenderTransform = new RotateTransform { CenterX = 27, CenterY = 50, Angle = x == 4 ? -14 : 14 };
            cup.Child = Slab(32, 76, P.GlassLit, 16, P.MouseSeam);
            Put(c, cup, x, 104);
        }
        Put(c, Slab(4, 16, Mint, 2), 146, 142);
        return c;
    }

    public static Element GpuArt()
    {
        var c = new Canvas { Width = 420, Height = 154 };
        Put(c, Slab(190, 12, P.MouseEdge, 2), 42, 132);
        Put(c, Slab(6, 146, Slate, 2), 4, 2);
        Put(c, Slab(398, 126, P.GlassLit, 14, P.MouseEdge), 10, 12);
        foreach (var x in new[] { 80, 210, 340 })
        {
            Put(c, Disc(112, B(ThemePalette.GlassPanel)), x - 56, 19);
            for (int i = 0; i < 11; i++)
            {
                var blade = Slab(16, 45, ThemePalette.GlassFaint, 8);
                blade.RenderTransform = new RotateTransform { CenterX = -4, CenterY = 49, Angle = i * 360d / 11 };
                Put(c, blade, x + 4, 26);
            }
            Put(c, Disc(34, B(P.GlassOff)), x - 17, 58);
            Put(c, Disc(8, B(Mint)), x - 4, 71);
        }
        return c;
    }

    public static Element BoardArt()
    {
        var c = new Canvas { Width = 140, Height = 108 };
        Put(c, Slab(136, 104, P.GlassLit, 8, P.MouseEdge), 2, 2);
        Put(c, Slab(22, 54, ThemePalette.GlassFaint, 4), 8, 10);
        Put(c, Slab(44, 44, ThemePalette.GlassPanel, 5, ThemePalette.GlassMuted), 42, 16);
        Put(c, Slab(30, 30, ThemePalette.GlassSecondary, 3), 49, 23);
        for (int i = 0; i < 4; i++) Put(c, Slab(4, 56, i % 2 == 0 ? Mint : P.MouseEdge, 2), 98 + 8 * i, 9);
        for (int i = 0; i < 3; i++) Put(c, Slab(78, 4, ThemePalette.GlassMuted, 2), 12, 70 + 11 * i);
        Put(c, Slab(28, 26, ThemePalette.GlassFaint, 4), 98, 70);
        return c;
    }
}
