namespace UniHub.UI;

public sealed partial class MainWindow
{
    static readonly uint[] Spectrum = ThemePalette.Spectrum;

    // Product photograph in its true finish, with the light confined to a 4 px channel below it.
    (Element View, Border Light) KeyboardStage(Device d, uint? color, int brightness, bool spectrum, double width = 440, double height = 172)
    {
        var asset = AssetFor(d);
        var art = Product(asset, width, height, () => KeyboardArt(color, brightness, height * .8));
        var (channel, light) = KeyboardChannel(color, brightness, spectrum);
        channel.Width = asset == null ? width * .9 : Math.Min(width, height * asset.Width / asset.Height);
        channel.HorizontalAlignment = HorizontalAlignment.Center;
        return (V(10, art, channel), light);
    }

    static (Border Channel, Border Light) KeyboardChannel(uint? color, int brightness, bool spectrum)
    {
        Brush fill = B(color ?? 0);
        if (spectrum)
        {
            var stops = new LinearGradientBrush { StartPoint = new(0, .5), EndPoint = new(1, .5) };
            for (int i = 0; i < Spectrum.Length; i++) stops.GradientStops.Add(new() { Color = ColorOf(Spectrum[i]), Offset = i / (Spectrum.Length - 1d) });
            fill = stops;
        }
        var light = new Border { Background = fill, CornerRadius = new(2), Opacity = spectrum ? brightness / 100d : ProductPreview.Intensity(color, brightness) };
        var channel = new Border
        {
            Height = 4, CornerRadius = new(2), Background = B(P.Track),
            VerticalAlignment = VerticalAlignment.Center, Child = light
        };
        return (channel, light);
    }

    static EffectBank? CurrentBank(KeyboardMatrix? matrix) => matrix?.Effects.FirstOrDefault(b => b.Effect == matrix.CurrentEffect);

    // Shared by the focus page and the lighting studio. The stage is returned apart so each page can place it.
    (Element Stage, StackPanel Controls) KeyboardEffects(Device d, KeyboardMatrix matrix, EffectBank bank, bool wide)
    {
        var body = d.Find<StaticBrightness>();
        bool stillLight = bank.Effect == KeyboardEffect.Static;
        bool spectrum = bank.Effect is KeyboardEffect.ColorCycle or KeyboardEffect.Rainbow || !stillLight && bank.Color == null;
        uint? color = stillLight ? body?.Color ?? bank.Color : bank.Color;
        int brightness = stillLight ? body?.Percent ?? bank.Brightness : bank.Brightness;
        var (stage, light) = KeyboardStage(d, color, brightness, spectrum, wide ? 560 : 440, wide ? 220 : 172);
        var caption = Pair(T(ConsoleLabels.Effect(bank.Effect), FBody, Ink, true),
            M((spectrum ? Loc.Multicolor.Text : color is uint c ? $"#{c:X6}" : Loc.ColorUnavailable.Text) + $"   ·   {brightness}%", Slate));
        var view = V(14, stage, caption);

        bool analog = matrix.Effects.Any(e => e.AnalogLight == true);
        var why = Blocked(d, matrix.Id);
        bool ready = why == null && !reads.Busy(d.Id);
        bool can = ready && !analog;
        void Set(SetKeyboardEffect change) => Put(d, change);
        var controls = V(16, OptionCells(5, ConsoleLabels.Effects.Where(e => matrix.Effects.Any(b => b.Effect == e))
            .Select(e => (ConsoleLabels.Effect(e), e == bank.Effect, (Action)(() => { if (e != bank.Effect) Set(new(e)); }))), can));
        var speeds = KeyMatrix.Speeds(bank);
        if (!speeds.IsEmpty)
            controls.Children.Add(Titled(Loc.Speed.Text, Segmented(speeds.Select(s => (s.Name, s.Code == bank.Speed, (Action)(() => Set(new(bank.Effect, Speed: s.Code))))), enabled: can), 72));
        if (KeyMatrix.HasDirection(bank))
        {
            byte[] codes = [0, 1, 2, 3, 4, 5, 6, 7, 8, 12];
            if (!codes.Contains(bank.Direction)) codes = [bank.Direction, .. codes];
            controls.Children.Add(Titled(Loc.KeyboardLightingDirection.Text, Picker(codes.Select(x => (x, ConsoleLabels.Direction(x))).ToArray(), x => x == bank.Direction,
                x => Set(new(bank.Effect, Direction: x)), can, Loc.EffectDirection.Text), 72));
        }
        if (color != null || stillLight)
        {
            void Paint(uint x)
            {
                if (stillLight && body != null) Put(d, new SetOnboard(OnboardField.Color, (int)x));
                else Set(new(bank.Effect, Color: x));
            }
            bool canPaint = can && (!stillLight || body == null || Blocked(d, body.Id) == null);
            controls.Children.Add(V(8, SwatchRow(color, canPaint, Paint), HexField(color, Paint, canPaint)));
        }
        else controls.Children.Add(M(Loc.FirmwareControlsThisPaletteSingleColorsAre.Text, P.Muted));
        void Dim(int n)
        {
            if (stillLight && body != null) Put(d, new SetStaticBrightness(n));
            else Set(new(bank.Effect, Brightness: (byte)n));
        }
        bool canDim = can && (!stillLight || body == null || Blocked(d, body.Id) == null);
        controls.Children.Add(Level(Loc.DisplayConsoleBrightness.Text, brightness, 0, 100, canDim, Dim, n => $"{n}%", n => light.Opacity = n / 100d, 72));
        if (bank.AnalogLight is bool pressLight)
            controls.Children.Add(SwitchRow(Loc.KeyboardLightingAnalogLighting.Text, stillLight ? Loc.BrightnessFollowsKeyDepthOtherEffectSettings.Text : Loc.OnlyStaticAnalogLightingIsVerifiedThis.Text,
                pressLight, on => Set(new(KeyboardEffect.Static, AnalogLight: on)), ready && stillLight));
        controls.Children.Add(Btn(Loc.KeyboardOff.Text, () => Dim(0), enabled: canDim && brightness > 0));
        if (why != null) controls.Children.Add(Note(why, true));
        else if (analog) controls.Children.Add(Note(Loc.AnalogLightingIsActiveTurnItOff.Text, true));
        return (view, controls);
    }

    Element BodyLightBench(Device d)
    {
        var id = d.Id;
        return Area(() => CurrentBank(Cap<KeyboardMatrix>(id)) != null, () =>
        {
            if (CurrentBank(Cap<KeyboardMatrix>(id)) == null)
                return Sheet(Fresh(() =>
                {
                    var now = Now(d) ?? d;
                    var rest = Top(V(16, Pair(Heading(Loc.Keyboard.Text, "LIGHT"), ResyncKeys(now))));
                    if (now.Find<StaticBrightness>() is { } sb) rest.Children.Add(KeyboardLight(now, sb));
                    rest.Children.Add(Note(reads.Busy(d.Id) ? Loc.ReadingEffects.Text : Loc.ReadAllKeysToSee10Built.Text, !reads.Busy(d.Id)));
                    return Box(rest);
                }, id));
            // Stage and controls come from one builder and share the live brightness preview, so they are rebuilt together.
            var left = new Border();
            var right = new Border();
            binder.Region(() => (epoch, state.Devices.GetValueOrDefault(id)), () =>
            {
                if (Now(d) is not { } now || now.Find<KeyboardMatrix>() is not { } matrix || CurrentBank(matrix) is not { } bank) return;
                var (stage, controls) = KeyboardEffects(now, matrix, bank, wide: true);
                left.Child = TopBox(V(18, Pair(Heading(Loc.Keyboard.Text, "LIGHT"), StatusOf(now, matrix.Id)), stage, M(Loc.TheStripPreviewsColorAndBrightnessOnly.Text, P.Muted)));
                right.Child = Top(V(16, T(Loc.BuiltInEffects.Text, 15, Ink, true), controls));
            }, (a, b) => a.epoch == b.epoch && SameDevice(a.Item2, b.Item2), id);
            return Bench(left, right);
        });
    }
}
