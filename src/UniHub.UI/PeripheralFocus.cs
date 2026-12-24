namespace UniHub.UI;

public sealed partial class MainWindow
{
    static string OnOff(bool? on) => on == null ? "—" : on.Value ? Loc.On.Text : Loc.Off.Text;

    static Element Level(string name, int? value, int min, int max, bool enabled, Action<int> commit, Func<int, string> format,
        Action<int>? live = null, double nameWidth = 0, int step = 1)
    {
        var label = Num(value is int n ? format(n) : "—", FSmall);
        label.MinWidth = 64;
        label.TextAlignment = TextAlignment.Right;
        var track = Track(Math.Clamp(value ?? min, min, max), min, max, step, x => commit((int)x),
            preview: x => { label.Text = format((int)x); live?.Invoke((int)x); });
        EnableTrack(track, enabled && value != null);
        var title = T(name, FBody, Ink);
        if (nameWidth > 0) title.Width = nameWidth;
        return Columns(14, (0, title), (1, track), (0, label));
    }

    // Wheel-safe numeric field. SmallChange 0 turns wheel and arrow stepping into no-ops.
    static NumberBox Field(int value, Dpi dpi, bool enabled)
    {
        var box = new NumberBox
        {
            Value = value, Minimum = (double)dpi.Range.Min, Maximum = (double)dpi.Range.Max, SmallChange = 0, LargeChange = 0,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden, IsEnabled = enabled, MinWidth = 60, CornerRadius = new(10), RequestedTheme = WindowTheme.Requested
        };
        return box;
    }
}
