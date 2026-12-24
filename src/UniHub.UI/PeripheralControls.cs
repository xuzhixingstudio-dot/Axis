namespace UniHub.UI;

public sealed partial class MainWindow
{
    Button Retry(Device d, CapabilityId id, byte? code = null, string? label = null) =>
        Btn(label ?? Loc.ReadAgain.Text, () => Send(new RetryRead(d.Id, id, code)), enabled: !ReadOnly && d.Handle == HandleState.Acquired, height: 28, pad: 12);

    // Compact card for the audio and display page. The full remote lives on the focus page.
    Element ScreenControls(Device d, DisplayNetworkControl screen)
    {
        bool paired = !screen.NeedsPairing && !UiPolicy.Standby(screen) && Blocked(d, screen.Id) == null;
        bool asleep = UiPolicy.PanelOff(screen);
        var panel = V(14, Pair(Heading(Loc.NetworkTV.Text, "DISPLAY"), Btn(Loc.Remote.Text, () => Navigate("focus", d.Id), CardFill, height: 28, pad: 12)),
            Pair(M(d.Model, Slate), StatusLine(ConsoleLabels.TvState(screen.Status), paired && !asleep ? Mint : P.Muted)));
        if (screen.Ip == null) panel.Children.Add(ScreenForm(d, screen));
        else if (screen.NeedsPairing) panel.Children.Add(Btn(Loc.ConfirmPairingOnTheTV.Text, () => Put(d, new ControlScreen(ScreenAction.Pair)), enabled: Blocked(d, screen.Id) == null));
        else
        {
            panel.Children.Add(Even(8, Btn(Loc.PeripheralControlsScreenOff.Text, () => Put(d, new ControlScreen(ScreenAction.Off)), enabled: paired && !asleep),
                Btn(Loc.PeripheralControlsScreenOn.Text, () => Put(d, new ControlScreen(ScreenAction.On)), enabled: paired && asleep), Btn(Loc.PowerOff.Text, () => Put(d, new ControlScreen(ScreenAction.Standby)), enabled: paired)));
            panel.Children.Add(Segmented(Enumerable.Range(1, 4).Select(i => ($"HDMI {i}", screen.Input == i,
                (Action)(() => Put(d, new ControlScreen(ScreenAction.Hdmi, i))))), enabled: paired));
        }
        return panel;
    }

    Element ScreenForm(Device d, DisplayNetworkControl screen)
    {
        bool can = !ReadOnly && d.Handle == HandleState.Acquired;
        TextBox Text(string hint, string value, int max)
        {
            var box = new TextBox { PlaceholderText = hint, Text = value, MaxLength = max, CornerRadius = new(10), IsEnabled = can, RequestedTheme = WindowTheme.Requested };
            NameOf(box, hint);
            return box;
        }
        var (ip, port, mac) = (Text(Loc.PrivateIPv4Address.Text, screen.Ip ?? "", 15), Text(Loc.Port.Text, screen.Port.ToString(), 5), Text(Loc.WakeOnLANMACOptional.Text, screen.Mac ?? "", 17));
        return V(10, Columns(8, (3, ip), (1.3, port), (3, mac), (0, Btn(Loc.Save.Text, () =>
        {
            if (int.TryParse(port.Text, out var number) && number is > 0 and <= 65535) Send(new ConfigureScreen(ip.Text.Trim(), number, mac.Text.Trim()));
            else Notify(Loc.PortMustBe165535.Text);
        }, P.Accent, P.OnAccent, enabled: can && Unified))), M(Unified ? Loc.PrivateLANAddressesOnlyConfirmPairingOn.Text : Loc.SandboxDoesNotSaveNetworkAddresses.Text, P.Muted));
    }
}
