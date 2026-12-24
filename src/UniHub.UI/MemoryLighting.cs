namespace UniHub.UI;

public sealed partial class MainWindow
{
    int? memoryModule;
    uint? memoryColor;
    byte? memorySpeed;

    // Four independent sticks. A choice applies to the highlighted one, or to all of them.
    Element MemoryBench(Device board, Lighting light, MemoryLights ram)
    {
        bool can = Blocked(board, light.Id) == null && ram is { Count: > 0, Writable: true };
        var modules = ram.Modules.IsDefaultOrEmpty ? [.. Enumerable.Range(1, ram.Count).Select(i => new DimmLight(i, ram.Mode, ram.Color, 2))] : ram.Modules;
        if (memoryModule is int chosen && modules.All(m => m.Dimm != chosen)) memoryModule = null;
        var scope = memoryModule is int one ? modules.Where(m => m.Dimm == one).ToArray() : [.. modules];
        var panel = V(16);
        if (scope.Length > 0)
        {
            var mode = scope.All(m => m.Mode == scope[0].Mode) ? Appearance.Action(scope[0].Mode) : null;
            uint? color = scope.All(m => m.Color == scope[0].Color) ? scope[0].Color : null;
            byte speed = memorySpeed ?? scope[0].Speed;
            uint paint = memoryColor ?? (color is > 0 ? color.Value : masterColor);
            bool colored = mode is MemoryAction.Static or MemoryAction.Breathing, animated = mode is MemoryAction.Breathing or MemoryAction.Rainbow or MemoryAction.ColorCycle;
            void Apply(MemoryAction action, uint? rgb = null, byte? pace = null) => Put(board, new SetMemoryLight(action,
                action is MemoryAction.Static or MemoryAction.Breathing ? rgb ?? paint : 0,
                action is MemoryAction.Breathing or MemoryAction.Rainbow or MemoryAction.ColorCycle ? pace ?? speed : null, memoryModule));

            panel.Children.Add(Pair(T(memoryModule is int n ? $"DIMM {n}" : Loc.AllModules.Format(modules.Length), FBody, Ink, true),
                M((mode is { } effect ? ConsoleLabels.Memory(effect) : Loc.MixedModes.Text) + (colored && color is uint c ? $"   ·   #{c:X6}" : ""), Slate)));
            panel.Children.Add(Inner(Even(12, modules.Select(m => DimmBar(m, memoryModule == null || memoryModule == m.Dimm, () => { memoryModule = memoryModule == m.Dimm ? null : m.Dimm; Reset(); })).ToArray()), 16));
            panel.Children.Add(Segmented([(Loc.KeyboardConsoleAll.Text, memoryModule == null, () => { memoryModule = null; Reset(); }),
                .. modules.Select(m => ($"DIMM {m.Dimm}", memoryModule == m.Dimm, (Action)(() => { memoryModule = m.Dimm; Reset(); })))]));
            void Reset() { memoryColor = null; memorySpeed = null; Render(); }
            panel.Children.Add(Segmented(new[] { MemoryAction.Static, MemoryAction.Breathing, MemoryAction.Rainbow, MemoryAction.ColorCycle, MemoryAction.Off }
                .Select(a => (ConsoleLabels.Memory(a), a == mode, (Action)(() => Apply(a)))), enabled: can));
            // Wire order runs from 0, the fastest, to 4. Present it slow to fast.
            panel.Children.Add(Titled(Loc.Speed.Text, Segmented(new byte[] { 4, 3, 2, 1, 0 }.Select(s => (s switch { 4 => Loc.Slowest.Text, 3 => Loc.Slow.Text, 2 => Loc.Medium.Text, 1 => Loc.Fast.Text, _ => Loc.Fastest.Text }, animated && s == speed, (Action)(() =>
            {
                memorySpeed = s;
                Apply(mode ?? MemoryAction.ColorCycle, pace: s);
            }))), enabled: can && animated), 48));
            void Paint(uint x) { memoryColor = x; Apply(mode == MemoryAction.Breathing ? MemoryAction.Breathing : MemoryAction.Static, x); }
            panel.Children.Add(Pair(SwatchRow(colored ? color : null, can, Paint), HexField(colored ? color : null, Paint, can)));
            panel.Children.Add(Even(8, Btn(Loc.RestoreAllRam.Text, () => Put(board, new SetMemoryLight(MemoryAction.Restore)), enabled: can && ram.CanRestore),
                Btn(Loc.TurnSelectionOff.Text, () => Apply(MemoryAction.Off), enabled: can && mode != MemoryAction.Off)));
            panel.Children.Add(M(animated ? Loc.NumbersFollowControllerAddressesNotBoardSlot.Text : Loc.SpeedAppliesToBreathingRainbowAndColor.Text, P.Muted));
        }
        else panel.Children.Add(Inner(V(4, T(Loc.RAMLightingDisconnected.Text, FBody, Ink, true), Wrap(ram.Notice ?? Loc.WaitingForTheLightingService.Text, FSmall, Slate)), 14));
        if (ram.Notice != null && ram.Count > 0) panel.Children.Add(Note(ram.Notice, true));
        if (Blocked(board, light.Id) is { } why) panel.Children.Add(Note(why, true));
        else if (!can && ram.Count > 0) panel.Children.Add(Note(Loc.RAMLightingIsReadOnly.Text, true));
        if (Unified && (ram.Degraded || !can)) panel.Children.Add(Retry(board, light.Id));
        return panel;
    }

    // One stick: its diffuser carries the reported color. No glow outside the bar.
    static Element DimmBar(DimmLight dimm, bool selected, Action click)
    {
        bool lit = Appearance.Action(dimm.Mode) != MemoryAction.Off;
        Brush fill = B(P.GlassOff);
        if (lit && Appearance.Action(dimm.Mode) is MemoryAction.Rainbow or MemoryAction.ColorCycle)
        {
            var stops = new LinearGradientBrush { StartPoint = new(0, .5), EndPoint = new(1, .5) };
            for (int i = 0; i < Spectrum.Length; i++) stops.GradientStops.Add(new() { Color = ColorOf(Spectrum[i]), Offset = i / (Spectrum.Length - 1d) });
            fill = stops;
        }
        else if (lit && dimm.Color is > 0) fill = B(dimm.Color.Value);
        var bar = new Border { Height = 14, CornerRadius = new(4), Background = fill };
        var chips = Even(5, Enumerable.Range(0, 4).Select(_ => (Element)new Border { Height = 12, CornerRadius = new(2), Background = B(P.DimmChip) }).ToArray());
        var stick = new Border
        {
            Background = B(P.DimmStick), BorderBrush = Rim(selected ? Mint : P.ShellEdge), BorderThickness = new(1.5), CornerRadius = new(8),
            Padding = new(8), Child = V(10, bar, chips)
        };
        var name = T($"DIMM {dimm.Dimm}", FSmall, Ink, true);
        var mode = T(dimm.Mode, FCaption, Slate);
        name.HorizontalAlignment = mode.HorizontalAlignment = HorizontalAlignment.Center;
        var b = Btn(V(6, stick, name, mode), click, Inset, height: 104, pad: 0, tile: true);
        b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        b.CornerRadius = new(10);
        b.HoverFill = b.PressFill = Clear;
        NameOf(b, $"DIMM {dimm.Dimm}，{dimm.Mode}");
        return b;
    }
}
