namespace UniHub.UI;

public sealed partial class MainWindow
{
    async void SoundSettings()
    {
        try { if (await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:sound"))) return; }
        catch (Exception) { }
        if (!closed) Notify(Loc.SoundSettingsHint.Text);
    }

    Element ProtectedRoute() => Btn(Loc.SoundSettings.Text, SoundSettings, CardFill, height: 28, pad: 8);

    bool EndpointWritable(Device session, Endpoint e) => !e.ReadbackFailed && !ReadOnly && LockReason(session, CapabilityId.AudioRouting) == null &&
        (e.LinkedDevice is not { } linked || state.Devices.GetValueOrDefault(linked) is { Connected: true, Handle: HandleState.Acquired });

    Element SessionAudio(Device d, AudioRouting a, bool full)
    {
        var panel = V(full ? 10 : 7, Pair(Heading(Loc.AudioRouting.Text, "AUDIO"),
            full ? HandleAction(d, false) : Btn(Loc.AllEndpoints.Text, () => Navigate("av"), CardFill, height: 28, pad: 12)));
        panel.VerticalAlignment = VerticalAlignment.Top;
        var active = a.Endpoints.GetValueOrDefault(a.DefaultEndpoint);
        Element Route(Endpoint e, bool comm = false)
        {
            if (UiPolicy.ProtectedOutput(e)) return ProtectedRoute();
            bool selected = (comm ? a.CommunicationsEndpoint : a.DefaultEndpoint) == e.Id;
            bool can = a.PolicyConfigEnabled && EndpointWritable(d, e);
            var b = Btn(comm ? selected ? Loc.Communications.Text : Loc.UseForCalls.Text : selected ? Loc.DefaultPlayback.Text : Loc.SetDefault.Text,
                () => Put(d, new PatchEndpoint(e.Id, MakeDefault: true) { Communications = comm }),
                CardFill, Ink, 28, 72, pad: 6, enabled: can && !selected);
            return b;
        }
        if (active != null)
        {
            string role = a.CommunicationsEndpoint == active.Id ? Loc.PlaybackCalls.Text : Loc.DefaultPlayback.Text;
            panel.Children.Add(ActivePort(d, active, role, full && a.CommunicationsEndpoint != active.Id ? Route(active, true) : null));
        }
        if (a.Endpoints.Values.Any(UiPolicy.ProtectedOutput)) panel.Children.Add(Wrap(Loc.ProtectedAudio.Text, FSmall, Slate));
        panel.Children.Add(Wrap(a.PolicyConfigEnabled ? Loc.StudioMonitorsConfirmAbove80DefaultsVerified.Text : Loc.StudioMonitorsConfirmAbove80DefaultSwitching.Text, FSmall, P.Muted));
        void Section(string title, IEnumerable<Endpoint> ports, bool capture)
        {
            var list = ports.ToArray();
            if (list.Length == 0) return;
            if (full)
            {
                var head = T(title, FCaption, P.Muted, true);
                head.Margin = new(2, 6, 0, 0);
                panel.Children.Add(head);
            }
            foreach (var port in list)
            {
                var name = T(port.ReadbackFailed ? port.Label + " · " + Loc.VerifyReadback.Text : port.Label,
                    FSmall, port.ReadbackFailed ? Amber : Ink, true);
                ToolTipService.SetToolTip(name, port.Label);
                Element row = full
                    ? capture ? Columns(10, (6, name), (4, Volume(d, port, false))) : Columns(10, (6, name), (4, Volume(d, port, false)), (0, UiPolicy.ProtectedOutput(port) ? ProtectedRoute() : H(4, Route(port), Route(port, true))))
                    : Columns(10, (1, name), (0, Num(port.Muted ? Loc.Mute.Text : port.Volume + "%", FSmall, Slate)), (0, Route(port)));
                panel.Children.Add(AudioRow(row, full ? 1 : 0));
            }
        }
        var rest = a.Endpoints.Values.Where(e => e != active).OrderByDescending(e => e.SoftLimit).ThenBy(e => e.Label).ToArray();
        Section(Loc.Playback.Text, rest.Where(e => !e.Capture), false);
        if (full) Section(Loc.Recording.Text, rest.Where(e => e.Capture), true);
        return panel;
    }

    Element ProtocolCard(ProtocolOverview overview, Action? simulate = null)
    {
        int users = overview.Packs.Count(p => p.User);
        string count = Loc.BuiltIn.Format(overview.Packs.Length - users) + (users > 0 ? Loc.AddOn.Format(users) : "");
        var card = V(12, Pair(Heading(Loc.ProtocolPacksDetection.Text), StatusLine(count, Mint)),
            Even(12, Inner(V(4, T(Loc.Models.Text, FCaption, Slate), Num(overview.Exact.ToString(), 24)), 14, 14),
                Inner(V(4, T(Loc.Families.Text, FCaption, Slate), Num(overview.Family.ToString(), 24)), 14, 14),
                Inner(V(4, T(Loc.DisplayConsoleUnknown.Text, FCaption, Slate), Num(overview.Unknown.ToString(), 24)), 14, 14),
                Inner(V(4, T(Loc.HardwareSessionRules.Text, FCaption, Slate), Num(overview.Packs.Sum(p => p.Rules).ToString(), 24)), 14, 14)));
        if (simulate == null) card.Children.Add(Wrap(Loc.FingerprintCounts.Text, FCaption, Slate));
        foreach (var pack in overview.Packs)
            card.Children.Add(Pair(H(10, Dot(pack.Matches > 0 ? Mint : P.ProcessDot, 6),
                T((pack.User ? Loc.HardwareSessionAddOn.Text : "") + pack.Id, FSmall, Ink)),
                M(Loc.HardwareSessionRulesLabel.Format(pack.Rules) + (pack.Matches > 0 ? Loc.Matches.Format(pack.Matches) : Loc.Loaded.Text), Slate)));
        foreach (var name in overview.Rejected) card.Children.Add(T(Loc.HardwareSessionNotLoaded.Text + name, FSmall, Amber));
        if (overview.InventoryIncomplete) card.Children.Add(T(Loc.SomeInterfacesWereMissedReloadWhenThe.Text, FSmall, Amber));
        card.Children.Add(M(Loc.AddOnsSuggestIdentificationAndCapabilitiesOnly.Text, P.Muted));
        if (simulate != null)
        {
            card.Children.Add(Pair(T(Loc.SimulationNoHardwareAccess.Text, FSmall, Slate), Btn(Loc.ReloadPacks.Text, simulate)));
            return Box(card);
        }
        if (overview.IgnoreListUnavailable) card.Children.Add(Wrap(Loc.IgnoreLoadFailed.Text, FSmall, Amber));
        if (!overview.Ignored.IsDefaultOrEmpty)
        {
            card.Children.Add(Rule());
            var title = T(Loc.IgnoredTitle.Text, FSmall, Ink, true);
            card.Children.Add(overview.Ignored.Length > 1
                ? Pair(title, Btn(Loc.RestoreIgnoredAll.Text,
                    () => Send(new RestoreIgnoredDevices([.. overview.Ignored.Select(d => d.Id)])), height: 28))
                : title);
            var rows = V(6);
            foreach (var device in overview.Ignored)
                rows.Children.Add(Pair(Wrap($"{device.LocalName} · {device.Id}", FSmall, Ink),
                    Btn(Loc.RestoreIgnored.Text, () => Send(new RestoreIgnoredDevices([device.Id])), height: 28)));
            card.Children.Add(overview.Ignored.Length > 5 ? new ScrollViewer { MaxHeight = 200, Content = rows } : rows);
        }
        card.Children.Add(Even(8, Btn(Loc.ReloadPacks.Text, () => Send(new ReloadProtocolPacks())),
            Btn(Loc.ReportTitle.Text, () => OpenReportSheet(overview.Unmatched), P.Accent, P.OnAccent, enabled: !overview.Unmatched.IsDefaultOrEmpty)));
        return Box(card);
    }

    Element LiveLedger()
    {
        var policy = Box(V(14, Core(Loc.DriversPermissions.Text, T(Loc.PrivilegedCoolingService.Text, 24, P.HeroText, true), T(Loc.NoInputInjection.Text, FSmall, P.HeroSecondary)),
            Even(12, Tile(Loc.BoardAccess.Text, Loc.SignedPawnIODriver.Text), Tile(Loc.GameProcess.Text, Loc.NoInjectionOrOverlay.Text), Tile(Loc.KeyboardMouse.Text, Loc.NoSimulatedInput.Text)),
            Wrap(Loc.SwitchingStudioMonitorsOrDisplaysAndTaking.Text, FSmall, Slate)), pad: 20);
        var radar = V(12, Pair(Heading(Loc.ConflictingProcesses.Text), StatusLine(state.Conflicts.Length == 0 ? Loc.NoConflicts.Text : Loc.Items.Format(state.Conflicts.Length), state.Conflicts.Length == 0 ? Mint : Amber)),
            M(Loc.RunningAppsThatMayCompeteForDevices.Text, P.Muted));
        foreach (var c in state.Conflicts)
            radar.Children.Add(Inner(Pair(H(10, Dot(Amber, 6), Num(c.Process, FSmall)), T(c.Warning, FSmall, Slate)), 12, 12));
        var channels = V(12, Pair(Heading(Loc.DataSources.Text, "SENSOR"), state.Live?.StaleSince != null
            ? StatusLine(Loc.DaemonStale.Text, Amber) : StatusLine(ReadOnly ? Loc.DisplayConsoleReadOnly.Text : Loc.Live.Text, Mint)));
        foreach (var (name, status) in new[] {
            (Loc.BoardSensors.Text, Humanize(Devices.FirstOrDefault(d => d.Category == DeviceCategory.System)?.Find<Telemetry>()?.Source ?? Loc.ServiceDisconnected.Text).Replace(Loc.DaemonDisconnected.Zh, Loc.ServiceDisconnected.Text)),
            (Loc.GPUTelemetry.Text, Devices.Any(d => d.Category == DeviceCategory.Gpu && UiPolicy.Temperature(d) != null) ? Loc.ConsolesOnline.Text : Loc.HardwareSessionTemperatureUnavailable.Text),
            (Loc.SystemAudio.Text, Loc.Endpoints.Format(With<AudioRouting>()?.Find<AudioRouting>()?.Endpoints.Count ?? 0)),
            (Loc.DisplaySettings.Text, Loc.Items.Format(With<DisplayDdc>()?.Find<DisplayDdc>()?.Items.Count ?? 0)),
            (Loc.DisplayLayout.Text, Loc.Outputs.Format(With<DisplayTopology>()?.Find<DisplayTopology>()?.Outputs.Length ?? 0)) })
            channels.Children.Add(Pair(T(name, FBody), T(status, FSmall, Slate)));
        foreach (var line in state.Live!.Diagnostics) channels.Children.Add(Pair(T(line, FSmall, Slate), Tag(Loc.HardwareSessionSystem.Text, fg: P.Muted)));
        foreach (var issue in state.Live.Unavailable) channels.Children.Add(Wrap(issue, FSmall, Amber));
        BuildBoardSetupDiagnostics(channels);
        var left = V(18, policy, Box(radar), Box(channels));
        var scopes = V(12, Pair(Heading(Loc.FirmwareMaintenance.Text), Btn(state.GlobalMaintenance ? Loc.ExitMaintenanceForAll.Text : Loc.MaintainAll.Text,
            () => Send(new SetMaintenance(!state.GlobalMaintenance)), height: 28)));
        foreach (var group in Devices.GroupBy(d => d.VendorKey).OrderBy(g => g.Key))
        {
            bool paused = state.MaintenanceVendors.Contains(group.Key);
            bool unconfigured = group.All(d => d.Find<DisplayNetworkControl>() is { Ip: null or "" });
            string count = unconfigured ? Loc.NotConfigured.Text : group.All(d => d.Category == DeviceCategory.Session)
                ? Loc.SystemFunctions.Format(group.Count()) : group.Count() + Loc.HardwareSessionDevices.Text;
            scopes.Children.Add(Columns(12, (0, Dot(paused || state.GlobalMaintenance ? Amber : unconfigured ? Slate : Mint, 6)),
                (1, V(3, T(group.Key.ToUpperInvariant(), FBody, Ink, true), Wrap(string.Join(" · ", group.Select(d => Loc.Reported(d.Model))), FCaption, Slate))),
                (0, M(count, Slate)),
                (0, Btn(paused ? Loc.ExitMaintenance.Text : Loc.HardwareSessionRelease.Text, () => Send(new SetMaintenance(!paused, group.Key)),
                    enabled: !state.GlobalMaintenance && (paused || !unconfigured), height: 28))));
        }
        var diff = V(12, Heading(Loc.StartupBaseline.Text));
        var changes = Changes().ToArray();
        if (changes.Length == 0) diff.Children.Add(T(ReadOnly ? Loc.ReadOnlyRestoreDisabled.Text : Loc.NoChangesSinceStartup.Text, FSmall, Slate));
        foreach (var w in changes)
        {
            var d = state.Devices[w.DeviceId];
            var label = w.Change switch
            {
                PatchEndpoint { MakeDefault: true } route => d.Find<AudioRouting>()!.Endpoints[route.EndpointId].Label + (route.Communications ? Loc.DefaultCalls.Text : Loc.HardwareSessionDefaultPlayback.Text),
                PatchEndpoint p => d.Find<AudioRouting>()!.Endpoints[p.EndpointId].Label + $"   {p.Volume?.ToString() ?? ""} {p.Muted switch { true => Loc.Mute.Text, false => Loc.Unmute.Text, _ => "" }}",
                SetLayout => Loc.DisplayLayoutHDRConfirmIn15Seconds.Text,
                SetPowerPlan plan => Loc.HardwareSessionPowerPlan.Text + PlanName(plan.Mode),
                _ => ChangeSummary(w)
            };
            bool allowed = LockReason(d, w.Change.Id) == null;
            if (w.Change is PatchEndpoint edit) allowed &= d.Find<AudioRouting>()?.Endpoints.GetValueOrDefault(edit.EndpointId)?.ReadbackFailed == false;
            if (w.Change is SetVcp v) allowed &= d.Find<DisplayDdc>()?.Items.GetValueOrDefault(v.Code)?.Access == Access.ReadWrite;
            bool systemOnly = w.Change is PatchEndpoint { MakeDefault: true } routeChange && UiPolicy.ProtectedOutput(d.Find<AudioRouting>()?.Endpoints.GetValueOrDefault(routeChange.EndpointId));
            diff.Children.Add(Pair(T(label, FSmall), systemOnly ? ProtectedRoute() : Btn(Loc.Restore.Text, () => Send(w), enabled: allowed, height: 28)));
        }
        var locks = V(12, Heading(Loc.ReadbackLocks.Text));
        foreach (var d in Devices)
            foreach (var fault in Faults(d.Id))
                locks.Children.Add(Pair(T(d.Model + " · " + fault.Name, FSmall, Red), Retry(d, fault.Id, fault.Code)));
        var pending = locks.Children.Count - 1;
        if (pending == 0) locks.Children.Add(T(Loc.NoMismatchesYouCanVerifyAgainAfter.Text, FSmall, Slate));
        var right = V(18, Box(scopes), Box(diff), Box(locks));
        if (state.Live.Protocols is { } packs) right.Children.Insert(0, ProtocolCard(packs));
        BuildProtocolPackImportRow(right);
        left.VerticalAlignment = right.VerticalAlignment = VerticalAlignment.Top;
        return V(18, Pair(Heading(Loc.SafetyDiagnostics.Text, "SAFETY"), pending > 0 ? StatusLine(Loc.PendingChecks.Format(pending), Amber) : StatusLine(Loc.AllWritesVerified.Text, Mint)), Even(18, left, right));
    }
}
