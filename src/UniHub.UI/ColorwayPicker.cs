namespace UniHub.UI;

public sealed partial class MainWindow
{
    // One quiet capsule: a dot per finish, where the current one came from, and a way back to automatic.
    Element? ColorwayPicker(Device d)
    {
        var options = d.AvailableColorways.Where(o => DeviceAssetResolver.Offers(d, o.Key)).ToArray();
        if (options.Length == 0 && d.ColorwaySource != ColorwaySources.User) return null;
        bool manual = d.ColorwaySource == ColorwaySources.User;
        var dots = H(2);
        foreach (var option in options)
        {
            bool active = option.Key == d.Colorway;
            var label = Loc.FinishLabel(option);
            var dot = Swatch(option.Swatch, active,
                () => { if (!active || !manual) Send(new SetColorway(d.Id, option.Key)); }, name: label, size: 14);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(dot, Loc.Finish.Text + label + (active ? Loc.Selected.Text : ""));
            dots.Children.Add(dot);
        }
        var current = options.FirstOrDefault(o => o.Key == d.Colorway);
        var name = T(current == null ? Loc.DefaultFinish.Text : Loc.FinishLabel(current), FCaption, Ink, true);
        ToolTipService.SetToolTip(name, d.ColorwaySource switch { ColorwaySources.User => Loc.ManualSelection.Text, ColorwaySources.Hardware => Loc.HardwareDetection.Text, _ => Loc.DefaultFinish.Text });
        var row = H(8, dots, name);
        if (manual) row.Children.Add(Btn(Loc.UseAutomatic.Text, () => Send(new SetColorway(d.Id, null)), Inset, Slate, 28, pad: 10));
        var capsule = Box(row, CardFill, 17, 0);
        capsule.Height = 34;
        capsule.Padding = new(6, 0, manual ? 6 : 14, 0);
        capsule.VerticalAlignment = VerticalAlignment.Center;
        return capsule;
    }
}
