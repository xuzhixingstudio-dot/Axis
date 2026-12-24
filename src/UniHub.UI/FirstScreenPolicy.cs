namespace UniHub.UI;

public sealed partial class MainWindow
{
    // The workbench also hosts session audio, discovery and TV setup when there is no primary card.
    Element FirstScreenBody()
    {
        if (daemon) return Area(() => (epoch, state), LiveView, (a, b) => a.epoch == b.epoch && !LiveLayoutChanged(a.state));
        if (!state.Devices.ContainsKey(focus))
        {
            if (page is "desk" or "focus") toasts.Navigate();
            focus = FirstScreenPolicy.Select(state);
        }
        return page switch
        {
            "focus" => focus == "" ? Box(T(Loc.WaitingForHardware.Text)) : FocusView(Focused),
            "av" => Studio(),
            "lighting" => LightingStudio(),
            "scenes" => Scenes(),
            "safety" or "firmware" => Safety(),
            _ => Desktop()
        };
    }

    // Replaces the shell's DeviceRail region. Resolve the selection before the page binder runs.
    Element FirstScreenHeader()
    {
        string Key()
        {
            if (daemon || page is not ("desk" or "focus")) return page;
            var screen = FirstScreenPolicy.Create(state);
            if (page == "desk" && !screen.Primary.Any(d => d.Id == focus))
                focus = screen.Primary.FirstOrDefault()?.Id ?? "";
            return string.Join("|", page, screen.AddTv, string.Join("|", RailDevices(screen).Select(d => (d.Id, FirstScreenPolicy.Name(d)))),
                screen.Primary.Length, screen.Discovered.Length, screen.Other.Length);
        }
        return Area(Key, () =>
        {
            if (page is not ("desk" or "focus") || daemon && page != "desk") return new Border();
            if (daemon) return T(Loc.ViewingOnly.Text, FSmall, Slate);
            var rail = FirstScreenRail(FirstScreenPolicy.Create(state));
            if (page != "desk") return rail;
            Element status = Reading(ReadyText, FSmall, Slate, false);
            if (mode is AppRunMode.LiveControl or AppRunMode.LiveReadOnly)
                status = Pair(status, Btn(Loc.TryDemoDesk.Text, () => RequestLeave(AppRunMode.Mock), CardFill, height: 28));
            return V(6, status, rail);
        });
    }

    string ReadyText()
    {
        bool volume = With<AudioRouting>() is { } session && session.Find<AudioRouting>() is { } audio &&
            audio.Endpoints.GetValueOrDefault(audio.DefaultEndpoint) is { Capture: false } port &&
            FirstScreenPolicy.CanAdjust(state, session, audio.Id) && EndpointWritable(session, port);
        bool brightness = Devices.Any(d => d.Find<DisplayDdc>() is { } display &&
            FirstScreenPolicy.CanAdjust(state, d, display.Id) && VcpBlocked(d, display, DisplayMenu.Brightness) == null);
        return FirstScreenPolicy.Readiness(state, volume, brightness, ReadOnly);
    }

    Device[] RailDevices(FirstScreenPolicy screen)
    {
        // Keep one representative per kind and leave every other device in the menu.
        var shown = screen.Primary.GroupBy(d => d.Category)
            .Select(g => g.FirstOrDefault(d => d.Id == focus) ?? g.First()).Take(6).ToList();
        if (screen.Primary.FirstOrDefault(d => d.Id == focus) is { } selected && !shown.Contains(selected))
            shown[^1] = selected;
        return [.. shown];
    }

    Element FirstScreenRail(FirstScreenPolicy screen)
    {
        var menu = V(6);
        menu.Width = 440;
        var viewport = new ScrollViewer { Content = menu };
        var flyout = Popup(viewport);
        flyout.Opening += (_, _) =>
        {
            viewport.MaxHeight = Math.Clamp(root.ActualHeight - 190, 180, 620);
            FillFirstScreenMenu(menu, flyout);
        };
        var count = screen.Primary.Length + screen.Other.Length + screen.Discovered.Length;
        int height = plan.Narrow ? 40 : 48;
        var all = Btn(Loc.All.Format(count), () => { }, CardFill, height: height, pad: 18, tile: true);
        all.Flyout = flyout;
        NameOf(all, Loc.AllDevices.Text);
        var devices = RailDevices(screen);
        if (devices.Length == 0)
        {
            if (count == 0) return screen.AddTv ? Btn(Loc.AddTv.Text, () => Navigate("av"), CardFill) : new Border();
            return Pair(T(screen.Discovered.Length > 0 ? Loc.Discovered.Text : Loc.OtherEquipment.Text, FSmall, Slate), all);
        }
        int Here() => Array.FindIndex(devices, d => d.Id == focus);
        var labels = devices.Select(d =>
        {
            if (plan.Narrow)
            {
                var compact = SegmentLabel(FirstScreenPolicy.Name(d));
                ToolTipService.SetToolTip(compact, compact.Text);
                return (Element)compact;
            }
            var title = T(FirstScreenPolicy.Name(d), FSmall, Ink, true);
            var dot = Dot(Status(d), 6);
            binder.Bind(() => Now(d) is { } current ? Status(current) : Gray, c => dot.Background = B(c));
            var vital = Reading(() => Now(d) is { } current ? Vital(current) : "", FCaption, Slate, false, true);
            var label = Columns(6, (0, Icon(Symbol(d), 15)), (1, title), (0, vital), (0, dot));
            NameOf(label, title.Text);
            ToolTipService.SetToolTip(label, title.Text);
            return (Element)label;
        }).ToArray();
        var strip = new Segments(labels, Here(), i => Navigate(page, devices[i].Id), height: height, gap: 4, radius: 15);
        binder.Bind(Here, strip.Select);
        return Columns(10, (1, strip.View), (0, all));
    }

    void FillFirstScreenMenu(StackPanel menu, Flyout flyout)
    {
        menu.Children.Clear();
        var screen = FirstScreenPolicy.Create(state);
        void Open(string tab, string? id = null) { flyout.Hide(); Navigate(tab, id); }
        void Group(string title, Device[] devices, bool primary)
        {
            if (devices.Length == 0) return;
            menu.Children.Add(T(title, FCaption, Slate, true));
            foreach (var d in devices)
            {
                var label = Columns(10, (0, Dot(Status(d), 6)), (1, T(FirstScreenPolicy.Name(d), FBody, Ink, true)),
                    (0, T(DeviceStatus(d), FCaption, Slate)));
                var pick = Btn(label, () => Open(primary ? "desk" : "focus", d.Id),
                    d.Id == focus ? P.ItemSelected : P.Popup, height: 40, pad: 12);
                pick.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                NameOf(pick, FirstScreenPolicy.Name(d));
                menu.Children.Add(primary ? Pair(pick, Btn(Loc.Details.Text, () => Open("focus", d.Id), Clear, Slate, 28)) : pick);
            }
        }
        Group(Loc.ConnectedDevices.Text, screen.Primary, true);
        if (screen.Discovered.Length > 0)
        {
            menu.Children.Add(T(Loc.Discovered.Text, FCaption, Slate, true));
            foreach (var d in screen.Discovered) menu.Children.Add(T(FirstScreenPolicy.Name(d), FBody, Ink));
        }
        Group(Loc.OtherEquipment.Text, screen.Other, false);
        if (Unified && !Devices.Any(d => d.Category == DeviceCategory.Keyboard && d.Connected))
            menu.Children.Add(Wrap(Loc.ConnectKeyboard.Text, FCaption, Slate));
        if (Unified && Devices.Any(d => d.Category == DeviceCategory.Session))
            menu.Children.Add(Btn(Loc.AudioVideo.Text, () => Open("av"), CardFill));
        if (screen.AddTv) menu.Children.Add(Btn(Loc.AddTv.Text, () => Open("av"), CardFill));
    }
}
