using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Shapes;

namespace UniHub.UI;

// Shared parts of the professional consoles. Every control shows its real state or says why it is unavailable.
internal static partial class Kit
{
    public static void NameOf(Element e, string name) => AutomationProperties.SetName(e, Loc.Reported(name));

    // One quiet capsule for a console's sections. All tabs share the width of the longest name, so the thumb only slides.
    public static Segments SubNav(int selected, Action<int> open, params string[] names)
    {
        var nav = new Segments(names.Select(n => (Element)SegmentLabel(n)).ToArray(), selected, open, height: 40, mark: true);
        nav.View.Width = names.Length * names.Max(n => 34 + n.Sum(c => c >= '\u2E80' ? 13 : 7.5));
        nav.View.HorizontalAlignment = HorizontalAlignment.Left;
        nav.View.VerticalAlignment = VerticalAlignment.Center;
        return nav;
    }

    public static Button Switch(bool on, Action<bool> set, bool enabled, string name) => new Toggle(on, set, enabled, name).View;

    public static Element SwitchRow(string title, string? note, bool on, Action<bool> set, bool enabled) =>
        SwitchRow(title, note, Switch(on, set, enabled, title));
    public static Element SwitchRow(string title, string? note, Element control)
    {
        var label = T(title, FBody, Ink, true);
        label.TextWrapping = TextWrapping.Wrap;
        label.TextTrimming = TextTrimming.None;
        var text = V(1, label);
        if (note != null) text.Children.Add(Wrap(note, FCaption, Slate));
        return Columns(14, (1, text), (0, control));
    }

    // Why something is unavailable, next to the thing itself.
    public static Element Note(string text, bool attention = false)
    {
        var dot = Dot(attention ? Amber : P.Inactive, 6);
        dot.VerticalAlignment = VerticalAlignment.Top;
        dot.Margin = new(0, 6, 0, 0);
        return Columns(8, (0, dot), (1, Wrap(text, FCaption, attention ? Amber : Slate)));
    }

    public static Element Tile(string name, string value, string? color = null) =>
        Inner(V(4, T(name, FCaption, Slate), T(value, FBody, color ?? Ink, true)), 14, 14);

    public static StackPanel Top(StackPanel panel) { panel.VerticalAlignment = VerticalAlignment.Top; return panel; }
    public static Border TopBox(StackPanel panel, double pad = 22) { var box = Box(Top(panel), pad: pad); box.VerticalAlignment = VerticalAlignment.Top; return box; }

    public static Element Titled(string name, Element control, double width = 84)
    {
        var title = T(name, FBody, Ink);
        title.Width = Loc.English ? Math.Max(width, 96) : width;
        return Columns(14, (0, title), (1, control));
    }

    public static ScrollSafeComboBox Picker<T>(IReadOnlyList<(T Value, string Label)> items, Predicate<T> selected, Action<T> pick,
        bool enabled, string name, string? placeholder = null)
    {
        var box = new ScrollSafeComboBox
        {
            ItemsSource = items.Select(i => Loc.Reported(i.Label)).ToArray(), IsEnabled = enabled, PlaceholderText = placeholder ?? "",
            HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 120
        };
        int current = -1;
        for (int i = 0; i < items.Count && current < 0; i++) if (selected(items[i].Value)) current = i;
        box.SelectedIndex = current;
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex < 0 || box.SelectedIndex == current) return;
            current = box.SelectedIndex;
            pick(items[current].Value);
        };
        NameOf(box, name);
        return box;
    }

    public static TextBox Entry(string hint, string value, int max, bool enabled = true, bool mono = false)
    {
        var box = new TextBox { PlaceholderText = hint, Text = value, MaxLength = max, IsEnabled = enabled, CornerRadius = new(10), MinHeight = 34, RequestedTheme = WindowTheme.Requested };
        if (mono) box.FontFamily = new("Cascadia Mono, Consolas, Microsoft YaHei UI");
        NameOf(box, hint);
        return box;
    }

    // Equal cells in as many rows as needed. Short rows keep the column width.
    public static StackPanel Cells(int columns, double gap, IEnumerable<Element> items)
    {
        var rows = V(gap);
        foreach (var row in items.Chunk(columns))
            rows.Children.Add(Even(gap, [.. row, .. Enumerable.Range(0, columns - row.Length).Select(_ => (Element)new Border())]));
        return rows;
    }

    public static StackPanel OptionCells(int columns, IEnumerable<(string Label, bool Selected, Action Click)> items, bool enabled) =>
        Cells(columns, 6, items.Select(i =>
        {
            var b = Choice(i.Label, i.Selected, i.Click);
            // Five choices share a 358 DIP inspector. Reserve room for four full-width glyphs.
            if (columns >= 5) b.Padding = new(4, 0, 4, 0);
            b.IsEnabled = enabled;
            return (Element)b;
        }));

    // Hex entry beside a swatch row. Applies a complete value only.
    public static Element HexField(uint? current, Action<uint> set, bool enabled)
    {
        var box = Entry(Loc.HexColor.Text, current is uint c ? $"{c:X6}" : "", 6, enabled, mono: true);
        box.PlaceholderText = "RRGGBB";
        box.Width = 88;
        void Commit()
        {
            if (box.Text.Length == 6 && uint.TryParse(box.Text, System.Globalization.NumberStyles.HexNumber, null, out var rgb) && rgb != current) set(rgb);
        }
        box.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; Commit(); } };
        return H(8, T("#", FBody, Slate), box, Btn(Loc.ApplyColor.Text, Commit, enabled: enabled));
    }

    public static PathShape Stroke(IEnumerable<Point> points, string color, double thickness)
    {
        var figure = new PathFigure();
        bool first = true;
        foreach (var p in points)
        {
            if (first) figure.StartPoint = p; else figure.Segments.Add(new LineSegment { Point = p });
            first = false;
        }
        return new PathShape
        {
            Data = new PathGeometry { Figures = { figure } }, Stroke = B(color), StrokeThickness = thickness,
            StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
        };
    }
    public static Line Segment(double x1, double y1, double x2, double y2, string color, double thickness = 1, params double[] dash)
    {
        var line = new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = B(color), StrokeThickness = thickness };
        if (dash.Length > 0) { line.StrokeDashArray = []; foreach (var d in dash) line.StrokeDashArray.Add(d); }
        return line;
    }
    public static void Drop(Canvas c, Element e, double x, double y) => Put(c, e, x, y);

    /// <summary>Pointer drag on a drawing surface. Only capture edits, so the wheel keeps scrolling the page.</summary>
    public static void Draggable(Element canvas, Func<Point, bool> press, Action<Point> move, Action release, Action cancel)
    {
        bool dragging = false;
        canvas.PointerPressed += (_, e) =>
        {
            var p = e.GetCurrentPoint(canvas);
            if (!p.Properties.IsLeftButtonPressed || !press(p.Position)) return;
            dragging = canvas.CapturePointer(e.Pointer);
            if (dragging) { DragGuard.Enter(); move(p.Position); } else cancel();
            e.Handled = true;
        };
        canvas.PointerMoved += (_, e) => { if (dragging) move(e.GetCurrentPoint(canvas).Position); };
        canvas.PointerReleased += (_, e) =>
        {
            if (!dragging) return;
            move(e.GetCurrentPoint(canvas).Position);
            dragging = false;
            canvas.ReleasePointerCapture(e.Pointer);
            release();
            DragGuard.Exit();
        };
        canvas.PointerCaptureLost += (_, _) => { if (dragging) { dragging = false; cancel(); DragGuard.Exit(); } };
    }
}

/// <summary>Name, step keys, slider and reading in one row. Lives as long as its card and takes new values in place.</summary>
internal sealed class StepRow
{
    readonly Rail rail;
    readonly TextBlock label, title;
    readonly KitButton less, more;
    readonly Func<decimal, string> format;
    readonly decimal min, max, step;
    decimal value;
    public Element View { get; }

    public StepRow(string name, decimal value, decimal min, decimal max, decimal step, Func<decimal, string> format, Action<decimal> set,
        Action<decimal>? preview = null, double nameWidth = 84)
    {
        (this.value, this.min, this.max, this.step, this.format) = (value, min, max, step, format);
        label = Num("", FSmall);
        label.MinWidth = 62;
        label.TextAlignment = TextAlignment.Right;
        title = T(name, FBody, Ink);
        title.Width = Loc.English ? Math.Max(nameWidth, 94) : nameWidth;
        void To(decimal next)
        {
            this.value = Snap(next);
            label.Text = format(this.value);
            set(this.value);
        }
        rail = Track((double)Math.Clamp(value, min, max), (double)min, (double)max, (double)step, x => To((decimal)x),
            preview: x => { label.Text = format(Snap((decimal)x)); preview?.Invoke(Snap((decimal)x)); });
        NameOf(rail, name);
        less = Nudge("\uE738", () => To(this.value - step), true, name + Loc.Decrease.Text);
        more = Nudge("\uE710", () => To(this.value + step), true, name + Loc.Increase.Text);
        View = Columns(6, (0, title), (0, less), (1, rail), (0, more), (0, label));
    }

    decimal Snap(decimal v) => Math.Clamp(min + Math.Round((v - min) / step) * step, min, max);
    public bool Held => rail.Held;

    public void Show(decimal next, bool mixed, bool enabled, string? name = null)
    {
        if (rail.Held) return;
        value = next;
        rail.Show((double)Math.Clamp(next, min, max));
        rail.IsEnabled = enabled;
        less.IsEnabled = enabled && next > min;
        more.IsEnabled = enabled && next < max;
        label.Text = mixed ? Loc.Mixed.Text : format(next);
        label.Foreground = B(mixed ? Slate : Ink);
        if (name != null) title.Text = name;
    }
}
