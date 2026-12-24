namespace UniHub.UI;

// Glue between the page tree and Binder. Area rebuilds one card, the bound controls below take new values in place.
public sealed partial class MainWindow
{
    Binder binder = new();
    // Local interface state (tabs, drafts, selections) that has no value of its own to compare.
    int epoch;

    T? Cap<T>(string id) where T : Capability => state.Devices.GetValueOrDefault(id)?.Find<T>();

    void Refresh(string? settled = null)
    {
        if (closed) return;
        if (Motion.Competitive != state.Competitive) { Build(); return; }
        binder.Refresh(!DragGuard.Active, queue.Pending, settled);
    }
    // Local state changed. Areas that depend on it are built again, everything bound stays.
    void Render() { epoch++; Refresh(); }
    // Let the control that was released commit first.
    void AfterDrag() => DispatcherQueue.TryEnqueue(() => { Refresh(); Replan(); });

    Border Area<T>(Func<T> key, Func<Element> build, Func<T, T, bool>? eq = null, string? lane = null)
    {
        var host = new Border();
        binder.Region(key, () => host.Child = build(), eq, lane);
        return host;
    }

    // For cards whose controls carry no bindings of their own: rebuilt when a listed device really changed, or on local edits.
    Border Fresh(Func<Element> build, params string[] ids)
    {
        (int, Device?[]) Key() => (epoch, ids.Select(id => state.Devices.GetValueOrDefault(id)).ToArray());
        // A local edit shows at once. A new hardware value waits until the device has worked through everything that was asked of it.
        return Area(Key, build, (a, b) => a.Item1 == b.Item1 && (ids.Any(queue.Pending) || a.Item2.Zip(b.Item2).All(p => SameDevice(p.First, p.Second))));
    }
    // The same for cards that span every device.
    Border Whole(Func<Element> build) => Area(() => (epoch, state), build, (a, b) => a.epoch == b.epoch && SameWorld(a.state, b.state));

    // What decides which controls exist. Values are left out on purpose.
    string Shape(string id)
    {
        if (state.Devices.GetValueOrDefault(id) is not { } d) return "";
        var slots = d.Capabilities.Values.OrderBy(s => s.Value.Id).Select(s => $"{s.Value.Id}{(int)s.Access}{(int)s.Health}{s.Tier}{s.Value.GetType().Name}");
        return $"{ReadOnly}|{d.Connected}|{d.Handle}|{d.Model}|{string.Join(",", slots)}";
    }
    Border Card(string id, Func<Element> build) => Area(() => Shape(id), build, lane: id);

    // ---- Controls that follow the hardware ----

    // Values without a reading keep the control visible but locked.
    Element Level(string id, string name, Func<int?> read, int min, int max, bool enabled, Action<int> commit, Func<int, string> format,
        Action<int>? live = null, double nameWidth = 0, int step = 1, string? fill = null, double? center = null, double? warning = null, bool island = false, string? spoken = null)
    {
        var label = Num("—", FSmall, island ? P.IslandText : Ink);
        label.MinWidth = 60;
        label.TextAlignment = TextAlignment.Right;
        var rail = Track(read() ?? min, min, max, step, x => commit((int)x), island,
            preview: x => { label.Text = format((int)x); live?.Invoke((int)x); }, fill: fill, center: center, warning: warning);
        NameOf(rail, spoken ?? name);
        binder.Bind(read, v =>
        {
            rail.IsEnabled = enabled && v != null;
            label.Text = v is int n ? format(n) : "—";
            if (v is not int value) return;
            rail.Show(value);
            live?.Invoke(value);
        }, lane: id, held: () => rail.Held);
        if (name == "") return Columns(12, (1, rail), (0, label));
        var title = T(name, FBody, island ? P.IslandText : Ink);
        if (nameWidth > 0) title.Width = Loc.English ? Math.Max(nameWidth, 98) : nameWidth;
        return Columns(14, (0, title), (1, rail), (0, label));
    }

    Button Flip(string id, string name, Func<bool> on, Action<bool> set, bool enabled)
    {
        var toggle = new Toggle(on(), set, enabled, name);
        binder.Bind(on, toggle.Show, lane: id);
        return toggle.View;
    }
    Element FlipRow(string id, string title, string? note, Func<bool> on, Action<bool> set, bool enabled) => SwitchRow(title, note, Flip(id, title, on, set, enabled));

    // Segmented capsule over a fixed list of values.
    Border Strip<T>(string id, IReadOnlyList<(T Value, string Label)> options, Func<T?> current, Action<T> pick, bool enabled = true, bool island = false) where T : struct
    {
        int Here() => current() is { } v ? options.ToList().FindIndex(o => EqualityComparer<T>.Default.Equals(o.Value, v)) : -1;
        var strip = new Segments(options.Select(o => (Element)SegmentLabel(o.Label)).ToArray(), Here(), i => pick(options[i].Value), island, enabled);
        binder.Bind(Here, strip.Select, lane: id);
        return strip.View;
    }

    // Choice cells in rows. Selecting one repaints two keys.
    StackPanel Options<T>(string id, int columns, IReadOnlyList<(T Value, string Label)> options, Func<T?> current, Action<T> pick, bool enabled) where T : struct
    {
        var keys = new List<(T Value, KitButton Key)>();
        void Mark(T? now)
        {
            foreach (var (value, key) in keys) key.Choose(now is { } v && EqualityComparer<T>.Default.Equals(value, v));
        }
        foreach (var (value, label) in options)
        {
            var key = Choice(label, false, () => { if (current() is { } v && EqualityComparer<T>.Default.Equals(value, v) && !queue.Pending(id)) return; Mark(value); pick(value); });
            key.IsEnabled = enabled;
            keys.Add((value, key));
        }
        binder.Bind(current, Mark, lane: id);
        return Cells(columns, 6, keys.Select(k => (Element)k.Key));
    }

    // Color chips. The halo moves, the chips stay.
    Element Colors(string id, Func<uint?> current, bool enabled, Action<uint> pick)
    {
        var chips = new List<(uint Rgb, KitButton Chip)>();
        void Mark(uint? now) { foreach (var (rgb, chip) in chips) ((Element)chip.Tag).Visibility = rgb == now ? Visibility.Visible : Visibility.Collapsed; }
        foreach (var (name, rgb) in LightPalette) chips.Add((rgb, Swatch(rgb, false, () => { Mark(rgb); pick(rgb); }, enabled, name)));
        binder.Bind(current, Mark, lane: id);
        return H(2, chips.Select(c => (Element)c.Chip).ToArray());
    }

    TextBlock Reading(Func<string> read, double size = FSmall, string? color = null, bool bold = true, bool mono = false)
    {
        var text = T("", size, color ?? Ink, bold, mono);
        binder.Bind(read, value => text.Text = Loc.Reported(value));
        return text;
    }
    Border LiveStatus(Func<(string Text, string Color)> read)
    {
        var dot = Dot(P.Muted, 6);
        var text = T("", FCaption, Slate);
        binder.Bind(read, x => { dot.Background = B(x.Color); text.Text = Loc.Reported(x.Text); });
        return new Border { Child = H(7, dot, text), VerticalAlignment = VerticalAlignment.Center };
    }
    Border StatusOf(Device d, CapabilityId id, string? ok = null) => LiveStatus(() =>
        state.Devices.GetValueOrDefault(d.Id) is not { } now || !now.Capabilities.ContainsKey(id) ? (Loc.MainWindowUnavailable.Text, P.Muted)
            : Blocked(now, id) is { } reason ? (reason, Amber) : (ok ?? Loc.LiveReadback.Text, Mint));
}
