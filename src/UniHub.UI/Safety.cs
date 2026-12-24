using System.Text.Json;
using Windows.Storage.Pickers;
namespace UniHub.UI;

public sealed partial class MainWindow
{
    string SceneScope(Scene scene)
    {
        string Target(Write w)
        {
            var device = state.Devices.GetValueOrDefault(w.DeviceId) ?? initial.Devices.GetValueOrDefault(w.DeviceId);
            if (w.Change is SetLayout && device?.Find<DisplayTopology>() is { Outputs.Length: > 0 } displays)
                return string.Join(" · ", displays.Outputs.Select(s => s.Model));
            if (w.Change is PatchEndpoint port && device?.Find<AudioRouting>()?.Endpoints.GetValueOrDefault(port.EndpointId) is { } endpoint)
                return endpoint.Label;
            return device == null ? w.DeviceId : Loc.Reported(device.Model);
        }
        return scene.Changes.IsEmpty ? Loc.CompetitiveScope.Text : Loc.Affects.Format(string.Join(" · ", scene.Changes.Select(Target).Distinct()));
    }

    string? SceneBlock(Write change)
    {
        if (!state.Devices.TryGetValue(change.DeviceId, out var d)) return Loc.MissingDevice.Format(initial.Devices.GetValueOrDefault(change.DeviceId)?.Model ?? change.DeviceId);
        var reason = Blocked(d, change.Change.Id);
        if (reason == null && change.Change is SetVcp v && d.Find<DisplayDdc>() is { } ddc) reason = VcpBlocked(d, ddc, v.Code);
        if (change.Change is PatchEndpoint { MakeDefault: true } p && UiPolicy.ProtectedOutput(d.Find<AudioRouting>()?.Endpoints.GetValueOrDefault(p.EndpointId)))
            reason = Loc.ProtectedAudio.Text;
        return reason == null ? null : $"{ShortName(d)} · {reason}";
    }

    string? SceneIssue(Scene scene) => state.DisplayConfirmationDeadline != null ? Loc.ConfirmOrRevertTheCurrentChangeFirst.Text :
        Unified && state.ActiveScene != null ? Loc.ExitSceneFirst.Text : scene.Changes.Select(SceneBlock).FirstOrDefault(s => s != null);

    Element Scenes() => Whole(ScenePage);
    Element ScenePage()
    {
        if (ReadOnly) return Box(T(Loc.LiveReadOnlySceneWritesLocked.Text));
        var cards = V(18, Pair(Heading(Loc.Scenes.Text, "SCENE"), sceneReport == "" ? StatusLine(Unified ? Loc.SafetyScenes.Format(state.Scenes.Length) : Loc.Sandbox.Text, Mint) : Tag(sceneReport)));
        if (Unified) cards.Children.Add(GameRules());
        var row = new List<Element>();
        foreach (var scene in state.Scenes)
        {
            bool active = state.ActiveScene == scene.Id;
            var body = V(14, Pair(T(scene.Name, 22, Ink, true), StatusLine(active ? Loc.Active.Text : "", active ? Mint : P.SceneOff)));
            var issue = SceneIssue(scene);
            body.Children.Add(Wrap(SceneScope(scene), FCaption, Slate));
            foreach (var change in scene.Changes)
            {
                var reason = SceneBlock(change);
                if (!state.Devices.TryGetValue(change.DeviceId, out var d)) { body.Children.Add(Note(reason!, true)); continue; }
                body.Children.Add(Pair(H(10, Icon(Symbol(d), 15, Slate), T(ShortName(d), FBody, Ink)),
                    T(reason ?? (Unified && change.Change is SetLayout ? Loc.TVOnlyConfirmIn15S.Text : SceneChange(d, change.Change)), FCaption, Slate)));
            }
            if (!active && issue != null && (state.ActiveScene != null || state.DisplayConfirmationDeadline != null))
                body.Children.Add(Note(issue));
            if (Unified && scene.Competitive) body.Children.Add(T(Loc.SlowerPollingAndNoTransitionsHardwareCooling.Text, 14, Slate));
            body.VerticalAlignment = VerticalAlignment.Top;
            var action = Btn(active ? Loc.RestoreSceneBaseline.Text : Loc.ActivateScene.Text, () => Send(active ? new RevertScene() : new ApplyScene(scene.Id)),
                active ? Inset : P.Accent, active ? Ink : P.OnAccent, 40, enabled: active || issue == null);
            row.Add(Box(WithFooter(body, action), stroke: active ? Pine : null));
            if (row.Count == 2) { cards.Children.Add(Even(18, row.ToArray())); row.Clear(); }
        }
        if (row.Count > 0) cards.Children.Add(Even(18, row[0], new Border()));
        if (Unified && state.ActiveScene != null && state.Scenes.All(s => s.Id != state.ActiveScene))
            cards.Children.Add(Btn(Loc.DeviceOfflineExitScene.Text, () => Send(new RevertScene())));
        return cards;
    }
    Element GameRules()
    {
        var scenes = state.Scenes.Where(s => !s.Changes.Any(w => w.Change is SetLayout)).ToArray();
        var name = Entry(Loc.GameProcessEGCs2Exe.Text, "", 255);
        var scene = new ScrollSafeComboBox { ItemsSource = scenes.Select(s => Loc.Reported(s.Name)).ToArray(),
            SelectedIndex = Array.FindIndex(scenes, s => s.Competitive), HorizontalAlignment = HorizontalAlignment.Stretch };
        var save = Btn(Loc.AddOrUpdate.Text, () =>
        {
            if (scene.SelectedIndex >= 0 && !string.IsNullOrWhiteSpace(name.Text))
                Send(new EditGameRule(name.Text.Trim(), scenes[scene.SelectedIndex].Id));
        }, P.Accent, P.OnAccent, enabled: false);
        void ValidateRule() => save.IsEnabled = scene.SelectedIndex >= 0 && !string.IsNullOrWhiteSpace(name.Text);
        name.TextChanged += (_, _) => ValidateRule();
        scene.SelectionChanged += (_, _) => ValidateRule();
        var panel = V(12, Pair(Heading(Loc.ForegroundGameRules.Text), StatusLine(Loc.AutoReload.Text, Mint)),
            Wrap(state.Live!.RuleError ?? Loc.ApplyWhenTheGameEntersTheForeground.Text, FSmall, Slate),
            Columns(12, (4, name), (3, scene), (1, save)));
        foreach (var rule in state.Live.Rules)
        {
            string title = scenes.FirstOrDefault(s => s.Id == rule.SceneId)?.Name ?? Loc.SafetyUnavailable.Text;
            panel.Children.Add(AudioRow(Columns(12, (4, Num(rule.ProcessName, FSmall)), (3, T(title, FSmall, P.Tone)),
                (1, Btn(Loc.Delete.Text, () => Send(new EditGameRule(rule.ProcessName, null)), CardFill, Slate, 28))), 0));
        }
        return Box(panel);
    }

    static string SceneChange(Device device, Patch change)
    {
        var index = change switch { FollowTemperature f => f.Index, RestoreAuto r => r.Index ?? -1, _ => -1 };
        if (index >= 0 && device.Find<FanCurve>()?.Channels.ElementAtOrDefault(index) is { } fan)
            return $"{fan.Name} · {Describe(change)}";
        if (change is LightsOff { Zone: null } && device.Find<Lighting>() is { } lights)
            return $"{LightTarget(lights)} · {Loc.LightingOff.Text}";
        return Describe(change);
    }

    static string Describe(Patch p) => p switch
    {
        SetPowerPlan pwr => $"Windows · {PlanName(pwr.Mode)}",
        SetPowerLimit limit => Loc.PowerLimitW.Format(limit.Watts),
        FollowTemperature f => Loc.CoolingPriorityChannel.Format(f.Source, f.Index + 1),
        RestoreAuto r => Loc.HardwareAutoChannel.Format(r.Index + 1),
        SetLightEffect { Effect: LightEffect.Static, Color: 0 } => Loc.BoardLightsOff.Text,
        SetLightEffect light => light.Effect switch
        {
            LightEffect.Static => Loc.Static.Text, LightEffect.Breathing => Loc.Breathing.Text, _ => Loc.Rainbow.Text
        },
        SetPollingRate r => r.Hz + " Hz",
        SetVcp v => Loc.SafetyMonitor.Format((v.Code == 0x10 ? Loc.DisplayConsoleBrightness.Text : v.Code == 0x12 ? Loc.Contrast.Text : Loc.SafetyAdjust.Text), v.Value),
        SetLayout => Loc.DisplayLayout.Text,
        PatchEndpoint e => Loc.AudioEndpoint.Text + (e.Muted == true ? Loc.SafetyMute.Text : e.MakeDefault ? Loc.SafetySetDefault.Text : ""),
        SetAnc a => AncName(a.Mode),
        LightsOff { Zone: { } zone } => Loc.ZoneOff.Text + " · " + zone,
        LightsOff => Loc.LightingOff.Text,
        WakeTv => Loc.WakeOnLAN.Text,
        SetControl c => c.OperationId,
        SetDpi dpi => dpi.Stages[dpi.ActiveIndex] + " DPI",
        _ => CapName(p.Id)
    };

    string ChangeSummary(Write w)
    {
        var live = state.Devices[w.DeviceId];
        return w.Change switch
        {
            SetDpi x when live.Find<Dpi>() is { } dpi => $"DPI   {dpi.Stages[dpi.ActiveIndex]} → {x.Stages[x.ActiveIndex]}",
            ApplyTrigger x when live.Find<RapidTrigger>() is { } rt => Loc.ActuationMmRT.Format($"{rt.Settings.Default.Actuation:F2}", $"{x.Settings.Default.Actuation:F2}", OnOff(x.Settings.Enabled)),
            SetEq x when live.Find<Eq>() is { } eq => "EQ   " + (eq.Presets.FirstOrDefault(p => p.Value.SequenceEqual(eq.Bands)).Key ?? Loc.Custom.Text) + " → " +
                (eq.Presets.FirstOrDefault(p => p.Value.SequenceEqual(x.Bands)).Key ?? Loc.Custom.Text),
            SetVcp x when live.Find<DisplayDdc>() is { } dd => $"{DisplayMenu.Label(dd.Items[x.Code])}   {DisplayMenu.Value(dd, x.Code, dd.Items[x.Code].Value)} → {DisplayMenu.Value(dd, x.Code, x.Value)}",
            _ => "↩  " + Describe(w.Change)
        };
    }

    Element Safety() => Whole(() =>
    {
        var ledger = Unified ? LiveLedger() : MockLedger();
        return firmwareCenter == null ? ledger : V(18, FirmwareCenterPanel(firmwareCenter), ledger);
    });
    ProtocolOverview? simulatedPacks;
    void ReloadMockPacks()
    {
        simulatedPacks = UiPolicy.Simulate(Devices);
        Render();
        Notify(Loc.SimulatedPacksReloaded.Text);
    }

    Element MockLedger()
    {
        var ledger = V(16, Pair(Heading(Loc.ComplianceLog.Text), Tag(Loc.MockReadOnly.Text)),
            CardCore(Loc.DriversInjection.Text, ink => T(Loc.NoHardwareDriversLoaded.Text, 24, ink, true), T(Loc.NoGameInjection.Text, FSmall, P.Dark ? P.HeroSecondary : Slate)),
            Pair(T(Loc.TelemetryCoolingWatchdog.Text), Tag(state.ThermalWatchdogActive ? Loc.ConsolesOnline.Text : Loc.Offline.Text)),
            Pair(T(Loc.HardwareWrites.Text), Tag(Loc.SimulatedDevices.Text)),
            Pair(T(Loc.SamplingInterval.Text), Tag(state.TelemetryIntervalMs + " ms")));
        foreach (var d in Devices.Where(d => d.Find<RapidTrigger>() != null))
            ledger.Children.Add(Pair(T(ShortName(d) + Loc.OnboardSOCD.Text), Tag(d.Find<RapidTrigger>()!.SocdEnabled ? Loc.OnCheckCompetitionRules.Text : Loc.MainWindowOff.Text)));
        var radar = V(16, Pair(Heading(Loc.ConflictMonitor.Text), Tag(state.Conflicts.Length + Loc.SimulatedAlerts.Text)));
        foreach (var c in state.Conflicts)
            radar.Children.Add(Pair(H(10, Dot(P.ProcessDot), M(c.Process, Ink, 14)), T(c.Warning, 13, Slate)));
        var lab = V(12, Heading(Loc.ReadbackLab.Text),
            T(Loc.SimulateAMismatchToLockTheCapability.Text, 13, Slate));
        foreach (var d in Devices)
        {
            if (d.Find<DeclarativeControls>()?.Items.FirstOrDefault(c => c.Kind != Primitive.ReadonlyGauge) is { } c)
            {
                var reason = LockReason(d, CapabilityId.DeclarativeControls);
                lab.Children.Add(Pair(T(ShortName(d) + "  ·  " + c.Label), Btn(reason ?? Loc.SimulateMismatch.Text, () =>
                {
                    fail(d.Id, CapabilityId.DeclarativeControls, null);
                    Put(d, new SetControl(c.OperationId, c.Value));
                }, enabled: reason == null)));
            }
            if (d.Find<DisplayDdc>() != null) lab.Children.Add(Pair(T(ShortName(d) + Loc.MonitorSettings.Text), Btn(Loc.TestIndividually.Text, () => Navigate("av"))));
        }
        var changes = Changes().ToArray();
        var diff = V(14, Pair(Heading(Loc.FirstSnapshot.Text), Tag(changes.Length + Loc.Changes.Text)),
            T(Loc.CompareWithStartupOnlyReversibleChangesCan.Text, 13, Slate));
        foreach (var w in changes)
        {
            var d = state.Devices[w.DeviceId];
            var reason = LockReason(d, w.Change.Id);
            if (w.Change is SetVcp v && (d.Find<DisplayDdc>()!.Items[v.Code].Access == Access.Read || !Lit(d))) reason = Loc.InactiveOrLocked.Text;
            diff.Children.Add(Pair(V(3, T(ShortName(d), 14, Ink, true), M(ChangeSummary(w))),
                Btn(reason ?? Loc.Restore.Text, () => Send(w), enabled: reason == null)));
        }
        diff.Children.Add(Btn(Loc.RestoreAllChanges.Text, RestoreAll, P.Accent, P.OnAccent, 40, enabled: changes.Length > 0));
        var left = V(16, Box(ledger), ProtocolCard(simulatedPacks ??= UiPolicy.Simulate(Devices), ReloadMockPacks), Box(radar)); left.VerticalAlignment = VerticalAlignment.Top;
        var right = V(16, Box(diff), Box(lab)); right.VerticalAlignment = VerticalAlignment.Top;
        return V(18, Pair(Heading(Loc.SafetyDiagnostics.Text), Btn(Loc.ExportRedactedJSON.Text, Export, P.Accent, P.OnAccent)), Even(18, left, right));
    }

    async void Export()
    {
        var picker = new FileSavePicker { SuggestedFileName = $"{Loc.ProductName.Text}-diagnostics" };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        picker.FileTypeChoices.Add("JSON", new List<string> { ".json" });
        if (await picker.PickSaveFileAsync() is not { } file) return;
        var safe = new
        {
            state.Competitive,
            state.ThermalWatchdogActive,
            Conflicts = state.Conflicts.Length,
            Devices = Devices.Select(d => new
            {
                Category = d.Category.ToString(),
                d.Connected,
                Handle = d.Handle.ToString(),
                Degraded = Bad(d),
                Capabilities = d.Capabilities.Values.Select(s => new
                {
                    Name = s.Value.Id.ToString(),
                    s.Tier,
                    Access = s.Access.ToString(),
                    Health = s.Health.ToString()
                })
            })
        };
        try { await Windows.Storage.FileIO.WriteTextAsync(file, JsonSerializer.Serialize(safe, new JsonSerializerOptions { WriteIndented = true })); Notify(Loc.RedactedDiagnosticsExported.Text); }
        catch (Exception ex) { Notify(Loc.ExportFailed.Text + ex.GetType().Name, fault: true); }
    }

    // The engine's factory restore target may predate the first Pull. Restore this session's values only.
    void RestoreAll() => Post(WriteQueue.Everything, "restore-all", async () =>
    {
        var skipped = new List<string>();
        if (state.DisplayConfirmationDeadline != null) state = (await hub.ExecuteAsync(new ResolveDisplay(false))).State;
        if (state.ActiveScene != null)
        {
            var exit = await hub.ExecuteAsync(new RevertScene());
            state = exit.State;
            if (!exit.Success) skipped.Add(Loc.ExitScene.Text + OutcomeName(exit.Outcome));
        }
        foreach (var w in Changes().OrderBy(w => w.Change is SetLayout ? 0 : 1).ToArray())
        {
            if (closed) return;
            if (state.Devices.GetValueOrDefault(w.DeviceId) is not { } d) continue;
            if (w.Change is SetVcp && !Lit(d)) { skipped.Add(ShortName(d) + Loc.SafetyInactive.Text); continue; }
            if (w.Change is PatchEndpoint { MakeDefault: true } p && UiPolicy.ProtectedOutput(d.Find<AudioRouting>()?.Endpoints.GetValueOrDefault(p.EndpointId)))
            { skipped.Add(Loc.ProtectedAudio.Text); continue; }
            var r = await hub.ExecuteAsync(w); state = r.State;
            if (!r.Success) skipped.Add(Describe(w.Change) + " / " + OutcomeName(r.Outcome));
        }
        drafts.Clear();
        epoch++;
        Notify(skipped.Count == 0 ? Loc.SessionBaselineRestored.Text : Loc.SafetySkipped.Text + string.Join("、", skipped), fault: skipped.Count > 0);
    });

    IEnumerable<Write> Changes()
    {
        foreach (var d in Devices)
            if (initial.Devices.TryGetValue(d.Id, out var original))
            foreach (var (id, slot) in original.Capabilities.OrderBy(p => p.Key))
            {
                if (!d.Capabilities.TryGetValue(id, out var current)) continue;
                var now = current.Value;
                if (slot.Access == Access.Read || now == slot.Value || SameValues(slot.Value, now)) continue;
                foreach (var p in Inverse(slot.Value, now)) yield return new Write(d.Id, p);
            }
    }
    // Immutable collections compare by identity. Reverting a manual edit can create an equal new collection.
    static bool SameValues(Capability before, Capability after) => (before, after) switch
    {
        (Dpi a, Dpi b) => a.ActiveIndex == b.ActiveIndex && a.Stages.SequenceEqual(b.Stages) && a.YStages.SequenceEqual(b.YStages),
        (Eq a, Eq b) => a.Bands.SequenceEqual(b.Bands),
        (OnboardRemap a, OnboardRemap b) => a.LockWin == b.LockWin && EqualMap(a.Bindings, b.Bindings),
        (Rgb a, Rgb b) => a.Brightness == b.Brightness && EqualMap(a.Colors, b.Colors),
        (DisplayTopology a, DisplayTopology b) => a.Layout.Primary == b.Layout.Primary && EqualMap(a.Layout.Screens, b.Layout.Screens),
        (RapidTrigger a, RapidTrigger b) => a.Settings.SameValues(b.Settings),
        _ => CapabilityEquality.Same(before, after) ?? false
    };

    static bool EqualMap<K, V>(ImmutableDictionary<K, V> a, ImmutableDictionary<K, V> b) where K : notnull =>
        a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var value) && EqualityComparer<V>.Default.Equals(p.Value, value));

    static IEnumerable<Patch> Inverse(Capability original, Capability current)
    {
        switch (original, current)
        {
            case (AudioRouting a, AudioRouting b):
                foreach (var e in a.Endpoints.Values)
                {
                    if (!b.Endpoints.TryGetValue(e.Id, out var f)) continue;
                    if (a.CommunicationsEndpoint == e.Id && b.CommunicationsEndpoint != e.Id)
                        yield return new PatchEndpoint(e.Id, MakeDefault: true) { Communications = true };
                    bool route = a.DefaultEndpoint == e.Id && a.DefaultEndpoint != b.DefaultEndpoint;
                    if (route && UiPolicy.ProtectedOutput(f))
                    {
                        yield return new PatchEndpoint(e.Id, MakeDefault: true);
                        route = false;
                    }
                    if (e.Volume != f.Volume || e.Muted != f.Muted || route)
                        yield return new PatchEndpoint(e.Id, e.Volume == f.Volume ? null : e.Volume, e.Muted == f.Muted ? null : e.Muted, route);
                }
                break;
            case (DisplayDdc a, DisplayDdc b):
                foreach (var v in a.Items.Values.Where(v => v.Access == Access.ReadWrite && b.Items.TryGetValue(v.Code, out var item) && v.Value != item.Value))
                    yield return new SetVcp(v.Code, v.Value);
                break;
            case (DeclarativeControls a, DeclarativeControls b):
                foreach (var c in a.Items.Where(c => c.Kind != Primitive.ReadonlyGauge && b.Items.Any(x => x.OperationId == c.OperationId && x.Value != c.Value)))
                    yield return new SetControl(c.OperationId, c.Value);
                break;
            case (RapidTrigger a, RapidTrigger b):
                if (!a.Settings.SameValues(b.Settings)) yield return new ApplyTrigger(a.Settings);
                break;
            default:
                Patch? p = original switch
                {
                    Dpi x => new SetDpi(x.Stages, x.ActiveIndex),
                    PollingRate x => new SetPollingRate(x.Hz),
                    MouseSensor x => new SetSensor(x.Settings),
                    PowerManagement x => new SetPowerManagement(x.SleepMinutes, x.LowPowerPercent),
                    Eq x => new SetEq(x.Bands),
                    AudioBalance x => new SetBalance(x.GameChat),
                    Anc x => new SetAnc(x.Mode),
                    OnboardRemap x => new SetRemap(x.Bindings, x.LockWin),
                    Rgb x => new SetRgb(x.Colors, x.Brightness),
                    OnboardProfile x => new SetProfile(x.Slot),
                    SwitchDebounce x => new SetDebounce(x.Milliseconds),
                    PowerPlan x => new SetPowerPlan(x.Mode, x.UsbSelectiveSuspend),
                    DisplayTopology x => new SetLayout(x.Layout),
                    GamepadTuning x => new SetGamepad(x.LeftDeadZone, x.RightDeadZone, x.Vibration),
                    AdaptiveTrigger x => new SetTriggers(x.Left, x.Right),
                    _ => null
                };
                if (p != null) yield return p;
                break;
        }
    }
}
