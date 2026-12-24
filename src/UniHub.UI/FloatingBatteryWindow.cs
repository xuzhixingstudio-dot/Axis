using Microsoft.UI.Windowing;
namespace UniHub.UI;

public sealed class FloatingBatteryWindow : Window
{
    Language language;
    readonly OverlappedPresenter presenter;
    readonly StackPanel rows = V(12);
    readonly TextBlock empty = T(Loc.NoBatteryData.Text, 13, Slate);
    readonly Dictionary<string, TextBlock> readings = [];
    readonly Microsoft.UI.Dispatching.DispatcherQueue queue;
    public void UpdateSnapshot(HubSnapshot snapshot)
    {
        if (!queue.HasThreadAccess) { queue.TryEnqueue(() => UpdateSnapshot(snapshot)); return; }
        if (closed) return;
        if (language != Loc.Current) { RefreshTheme(snapshot); return; }
        int previousCount = readings.Count;
        foreach (var d in snapshot.Devices.Values.Where(d => d.Find<Battery>() != null).OrderBy(d => d.Id))
        {
            var b = d.Find<Battery>()!;
            if (!readings.TryGetValue(d.Id, out var value))
            {
                readings.Add(d.Id, value = M("", P.Tone, 14));
                rows.Children.Add(Pair(H(8, Icon(Symbol(d)), T(ShortName(d))), value));
            }
            value.Text = d.Connected ? (b.Charging ? Loc.FloatingBatteryWindowCharging.Text : "") + b.Percent + "%" : Loc.Offline.Text;
            value.Foreground = B(d.Connected ? P.Tone : Slate);
        }
        foreach (var id in readings.Keys.Where(id => snapshot.Devices.GetValueOrDefault(id)?.Find<Battery>() == null).ToArray())
        {
            rows.Children.Remove((Grid)readings[id].Parent);
            readings.Remove(id);
        }
        if (!initialized || previousCount != readings.Count)
        {
            initialized = true;
            empty.Visibility = readings.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            var scale = MainWindow.GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96d;
            AppWindow.ResizeClient(new((int)(300 * scale), (int)((120 + Math.Max(1, readings.Count) * 36) * scale)));
        }
    }

    public FloatingBatteryWindow(HubSnapshot snapshot)
    {
        queue = DispatcherQueue;

        ExtendsContentIntoTitleBar = true;
        presenter = (OverlappedPresenter)AppWindow.Presenter;
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsAlwaysOnTop = true;
        presenter.IsResizable = false;
        RefreshTheme(snapshot);
        Closed += (_, _) => closed = true;
    }

    public void RefreshTheme(HubSnapshot snapshot)
    {
        language = Loc.Current;
        Title = Loc.UniHubBattery.Text;
        empty.Text = Loc.NoBatteryData.Text;
        rows.Children.Clear();
        readings.Clear();
        initialized = false;
        empty.Foreground = B(Slate);
        var title = H(9, Dot(), T(Loc.DesktopBattery.Text, 15, Ink, true));
        var body = V(12, Pair(title, Btn("×", Close, height: 28, width: 28, pad: 0)));
        if (rows.Parent is Panel parent) parent.Children.Remove(rows);
        body.Children.Add(rows);
        rows.Children.Add(empty);
        body.Children.Add(T(Loc.AutoHideInFullScreen.Text, 12, Slate));
        Content = Box(body, CardFill, 18, 15);
        SetTitleBar(title);
        UpdateSnapshot(snapshot);
    }
    bool initialized, closed;
}
