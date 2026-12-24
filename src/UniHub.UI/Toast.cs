using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;

namespace UniHub.UI;

/// <summary>
/// Messages float over the bottom of the page and never move it. Results leave after three seconds, or stay while the pointer
/// rests on them. A failed write stays until it is acknowledged or retried.
/// </summary>
internal sealed class ToastHost
{
    public FeedbackScope Scope { get; } = new();
    sealed class Item { public FaultSource? Source; public required Border View; public required string Key; public Action? Relabel; public bool Sticky, Hover, Leaving; public int Turn; }

    const int Capacity = 4;
    readonly List<Item> items = [];
    readonly StackPanel stack = new() { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(24, 0, 24, 22) };
    public Element View => stack;

    /// <param name="key">A newer message with the same key takes the place of the older one.</param>
    public void Show(string text, Loc.Entry? action = null, Action? run = null, bool fault = false, string key = "", double seconds = 3,
        Func<string>? messageForLanguage = null, FaultSource? source = null)
    {
        if (!Scope.Visible) return;
        if (key != "" && items.FirstOrDefault(i => i.Key == key) is { } old) Drop(old, false);
        var message = Wrap(text, FSmall, Ink);
        message.MaxWidth = 720;
        message.VerticalAlignment = VerticalAlignment.Center;
        var item = new Item { Source = source, Key = key, Sticky = fault, View = new Border() };
        var row = H(12, Dot(fault ? Red : Mint, 7), message);
        item.Relabel = () => message.Text = Loc.Reported(messageForLanguage?.Invoke() ?? text);
        void AddButton(Loc.Entry label, Action click, string fill, string ink, double padding)
        {
            var button = Btn(label.Text, click, fill, ink, ControlDisplay.Small, pad: padding);
            item.Relabel += () => ((TextBlock)button.Content).Text = label.Text;
            row.Children.Add(button);
        }
        if (action is { } label && run != null)
            AddButton(label, () => { if (source == null) Drop(item, true); run(); }, fault ? P.Accent : P.ItemSelected, fault ? P.OnAccent : Ink, 13);
        if (fault) AddButton(Loc.GotIt, () => Drop(item, true), Clear, Slate, 10);
        item.View = new Border
        {
            Child = row, Background = B(fault ? P.FaultPanel : P.Popup), BorderBrush = Rim(fault ? P.FaultEdge : P.PopupEdge), BorderThickness = new(1),
            CornerRadius = new(16), Padding = new(16, 9, 10, 9), HorizontalAlignment = HorizontalAlignment.Center, MinHeight = 46
        };
        AutomationProperties.SetLiveSetting(message, fault ? AutomationLiveSetting.Assertive : AutomationLiveSetting.Polite);
        item.View.PointerEntered += (_, _) => { item.Hover = true; item.Turn++; };
        item.View.PointerExited += (_, _) => { item.Hover = false; Expire(item, seconds); };
        items.Add(item);
        stack.Children.Add(item.View);
        while (items.Count > Capacity) Drop(items[FeedbackScope.Evict(items.Select(i => i.Sticky).ToArray())], false);
        Motion.Enter(item.View, 14, MotionSpec.Detent);
        Expire(item, seconds);
    }

    public void RefreshLanguage()
    {
        foreach (var item in items) item.Relabel?.Invoke();
    }

    public void Navigate()
    {
        Scope.Navigate();
        foreach (var item in items.ToArray()) Drop(item, false);
    }

    public void Dismiss(FaultSource source)
    {
        foreach (var item in items.Where(i => i.Source == source).ToArray()) Drop(item, true);
    }

    public void Dismiss(string key) { if (Scope.Visible && items.FirstOrDefault(i => i.Key == key) is { } item) Drop(item, true); }

    async void Expire(Item item, double seconds)
    {
        if (item.Sticky) return;
        int turn = ++item.Turn;
        await Task.Delay(TimeSpan.FromSeconds(seconds));
        if (turn == item.Turn && !item.Hover) Drop(item, true);
    }

    async void Drop(Item item, bool fade)
    {
        if (item.Leaving) return;
        item.Leaving = true;
        items.Remove(item);
        if (fade && !Motion.Quiet)
        {
            item.View.IsHitTestVisible = false;
            Motion.Move(item.View, 0, 8, MotionSpec.Detent);
            Motion.Fade(item.View, 0);
            await Task.Delay((int)MotionSpec.FadeMs + 20);
        }
        stack.Children.Remove(item.View);
    }
}
