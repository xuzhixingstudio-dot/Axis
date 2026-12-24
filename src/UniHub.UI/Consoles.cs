namespace UniHub.UI;

// Routing, section state and batch writes for the professional consoles. A capability picks the console, never a product.
public sealed partial class MainWindow
{
    readonly Dictionary<string, int> sections = [];
    ImmutableHashSet<ushort> keySelection = [];
    readonly DeviceReads reads = new();
    bool stopBatch;
    CancellationTokenSource? keyBatch;
    (int Done, int Total)? batch;

    enum Desk { None, Television, Keyboard, Monitor, Pointer, Headset, Deck, Panel, Graphics, Board }
    // Built from what the device reports. A sleeping mouse keeps its console and shows what is missing.
    static Desk ConsoleOf(Device d) => d switch
    {
        _ when d.Find<DisplayNetworkControl>() != null => Desk.Television,
        _ when d.Find<KeyboardMatrix>() != null => Desk.Keyboard,
        _ when d.Find<DisplayDdc>() != null => Desk.Monitor,
        _ when UiPolicy.ProfessionalPointer(d) => Desk.Pointer,
        { Category: DeviceCategory.Audio } => Desk.Headset,
        _ when d.Find<DeckControls>() != null => Desk.Deck,
        _ when d.Find<HidSummary>() != null => Desk.Panel,
        { Category: DeviceCategory.Gpu } when d.Find<Telemetry>() != null => Desk.Graphics,
        { Category: DeviceCategory.System } when d.Find<Telemetry>() != null => Desk.Board,
        _ => Desk.None
    };
    static string[] SectionNames(Device d)
    {
        string[] names = ConsoleOf(d) switch
        {
            Desk.Keyboard => [Loc.KeysTravel.Text, Loc.Lighting.Text, Loc.Controls.Text],
            Desk.Monitor => [Loc.Picture.Text, Loc.ConsolesColor.Text, Loc.Gaming.Text, Loc.CareSize.Text],
            Desk.Pointer => [Loc.Performance.Text, Loc.FeelAngle.Text, Loc.Buttons.Text, Loc.Receiver.Text],
            Desk.Headset => [Loc.Sound.Text, Loc.GameRules.Text, Loc.OfflineEQ.Text],
            Desk.Graphics when UiPolicy.TelemetryOnlyGpu(d) => [Loc.Telemetry.Text],
            Desk.Graphics => [Loc.CoolingPower.Text, Loc.Telemetry.Text],
            Desk.Board => d.Find<Lighting>() != null ? [Loc.Cooling.Text, Loc.PowerScenes.Text, Loc.Sensors.Text, Loc.ConsolesLighting.Text] : [Loc.Cooling.Text, Loc.PowerScenes.Text, Loc.Sensors.Text],
            _ => []
        };
        if (MacroBank(d) is { } bank)
        {
            if (names.Length == 0) names = [Loc.MacroSettings.Text];
            names = [.. names, bank.Capabilities.SupportsComboOnly ? Loc.MacroCombo.Text : Loc.MacroTab.Text];
        }
        return names.Length > 0 && Extras(d).Length > 0 ? [.. names, Loc.More.Text] : names;
    }
    int Section(string id) => state.Devices.GetValueOrDefault(id) is { } d ? Math.Clamp(sections.GetValueOrDefault(id), 0, Math.Max(0, SectionNames(d).Length - 1)) : 0;

    // Anything the console does not cover stays reachable in its own section.
    static Slot[] Extras(Device d)
    {
        CapabilityId[] covered = ConsoleOf(d) switch
        {
            Desk.Keyboard => [CapabilityId.KeyboardMatrix, CapabilityId.RapidTrigger, CapabilityId.MagneticControls, CapabilityId.StaticBrightness, CapabilityId.PollingRate, CapabilityId.OnboardProfile],
            Desk.Monitor => [CapabilityId.DisplayDdc],
            Desk.Pointer => [CapabilityId.PointerPro, CapabilityId.Dpi, CapabilityId.PollingRate, CapabilityId.PowerManagement, CapabilityId.LowBattery, CapabilityId.ReceiverIndicators, CapabilityId.FirmwareHealth],
            Desk.Headset => [CapabilityId.Anc, CapabilityId.AmbientSound, CapabilityId.AudioBalance, CapabilityId.Sidetone, CapabilityId.PowerManagement],
            Desk.Graphics => [CapabilityId.Telemetry, CapabilityId.FanCurve, CapabilityId.GpuPowerLimit],
            Desk.Board => [CapabilityId.Telemetry, CapabilityId.FanCurve, CapabilityId.PowerPlan, CapabilityId.PlatformNetwork, .. d.Find<Lighting>() != null ? new[] { CapabilityId.Rgb } : []],
            _ => Enum.GetValues<CapabilityId>()
        };
        return d.Capabilities.Values.Where(s => !covered.Contains(s.Value.Id) && s.Value is not (Battery or ProfileSlot)).OrderBy(s => Priority(s.Value)).ThenBy(s => s.Value.Id).ToArray();
    }

    Element Panes(Device d, int section)
    {
        var names = SectionNames(d);
        if (names.Length > 0 && section == names.Length - 1 && Extras(d).Length > 0) return Sheet(Fresh(() => Now(d) is { } now ? CapabilityRenderer(now, Extras(now)) : new Border(), d.Id));
        if (MacroBank(d) is { } bank && section == names.Length - (Extras(d).Length > 0 ? 2 : 1))
            return MacroStudioPanel(d, bank);
        Element body = ConsoleOf(d) switch
        {
            Desk.Keyboard => section switch { 0 => TravelBench(d), 1 => BodyLightBench(d), _ => PanelBench(d) },
            Desk.Monitor => MonitorBench(d, section),
            Desk.Pointer => section switch { 0 => PerformanceBench(d), 1 => FeelBench(d), 2 => ButtonBench(d), _ => ReceiverBench(d) },
            Desk.Headset => section switch { 0 => AcousticBench(d), 1 => Sheet(Fresh(() => RuleSection(Now(d) ?? d), RelatedToSound(d))), _ => Sheet(Fresh(() => EqSection(Now(d) ?? d), RelatedToSound(d))) },
            Desk.Graphics => section == 0 && !UiPolicy.TelemetryOnlyGpu(d) ? ThermalBench(d) : Sheet(GraphicsReadings(d)),
            Desk.Board => section switch { 0 => ThermalBench(d), 1 => PowerBench(d), 2 => Sheet(SensorSheet(d)), _ => Sheet(BoardLights(d)) },
            // The remaining consoles are a single scrolling page.
            _ => Fresh(() => Now(d) is not { } now ? new Border() : ConsoleOf(now) switch
            {
                Desk.Television => TelevisionConsole(now, now.Find<DisplayNetworkControl>()!),
                Desk.Deck => DeckConsole(now, now.Find<DeckControls>()!),
                Desk.Panel => PanelConsole(now, now.Find<HidSummary>()!),
                _ when now.Find<Lighting>() is { } light => light.Memory == null ? DeckFocus(now)
                    : TopBox(V(16, Pair(Heading(Loc.RAMLighting.Text, "LIGHT"), StatusOf(now, light.Id, Loc.ConsolesOnline.Text)), MemoryLight(now, light))),
                _ when now.Category == DeviceCategory.Pointer && !now.Capabilities.IsEmpty => GenericFocus(now),
                _ when Unified => HardwareFocus(now),
                _ => GenericFocus(now)
            }, d.Id)
        };
        return ConsoleOf(d) == Desk.None && MacroBank(d) != null ? Sheet(body) : body;
    }
    Device? Now(Device d) => state.Devices.GetValueOrDefault(d.Id);
    string[] RelatedToSound(Device d) => [d.Id, .. Devices.Where(x => x.Find<GameAudio>() != null || x.Find<AudioRouting>() != null).Select(x => x.Id)];

    // The reason a control is off, in the user's words. Null means it can be used.
    string? Blocked(Device d, CapabilityId id) => !d.Capabilities.ContainsKey(id) ? Loc.UnavailableOnThisDevice.Text :
        ReadOnly ? Loc.ReadOnlyMode.Text : d.Capabilities[id] is { Health: Health.Healthy, Access: Access.Read } && ConflictProcesses(d.Id) is { Length: > 0 } processes
            ? Loc.PossibleOwner.Format(processes) : LockReason(d, id, friendly: true);

    // Each monitor tab refreshes its own controls. The toolbar explicitly reloads the full menu.
    Patch? MonitorRequest(Device d, bool full = false)
    {
        if (ReadOnly || state.Live == null || d.Find<DisplayDdc>() == null || !d.Connected ||
            d.Handle != HandleState.Acquired || !Lit(d) || state.DisplayConfirmationDeadline != null ||
            state.SizePreviewDevice != null) return null;
        if (full) return new RefreshDisplayDdc();
        return Section(d.Id) switch
        {
            0 => new RefreshDisplayDdc(DisplayGroup.Picture),
            1 => new RefreshDisplayDdc(DisplayGroup.Color),
            2 => new RefreshDisplayDdc(DisplayGroup.Gaming),
            3 => new RefreshDisplayDdc(DisplayGroup.Display),
            _ => null
        };
    }

    Patch? SyncRequest(Device d) => ReadOnly || !d.Connected || d.Handle != HandleState.Acquired || page != "focus" ? null : d switch
    {
        _ when d.Find<DisplayDdc>() != null => MonitorRequest(d),
        _ when d.Find<KeyboardMatrix>() is { } m && (state.Live != null || m.Keys.IsEmpty) => new RefreshKeyboardMatrix(),
        _ when d.Find<PointerPro>() is not null && state.Live != null && Blocked(d, CapabilityId.PointerPro) == null => new RefreshPointerPro(),
        _ when d.Find<DisplayNetworkControl>() is { NeedsPairing: false, Volume: null } && LockReason(d, CapabilityId.DisplayNetworkControl) == null
            => new ControlScreen(ScreenAction.Refresh),
        _ => null
    };

    void Sync(Patch? request, string? target = null)
    {
        if (request == null || closed) return;
        var id = target ?? focus;
        Post(id, request is RefreshDisplayDdc { Group: null } ? "sync:full" : "sync:tab", async () =>
        {
            reads.Start(id);
            Render();
            bool success = false;
            try
            {
                var reply = await hub.ExecuteAsync(new Write(id, request));
                if (closed) return;
                state = reply.State;
                success = reply.Success;
                if (!success && state.Devices.GetValueOrDefault(id) is { } device && !UiPolicy.SleepingPointer(device))
                    Notify(reply.Message ?? Loc.ReadFailed.Text, fault: true, key: "sync:" + id);
                else toasts.Dismiss("sync:" + id);
            }
            catch (ObjectDisposedException) { }
            finally { reads.Finish(id, success); epoch++; }
        });
    }

    // Live key edits share one profile check and readback. Mock and other controls keep individual writes.
    async void RunBatch(Device d, string title, string summary, ImmutableArray<Patch> patches, Action? done = null)
    {
        if (ReadOnly) { ExplainReadOnly(); return; }
        if (patches.IsEmpty) return;
        if (Now(d) is not { } now || LockReason(now, patches[0].Id) is not null) { Notify(Now(d) is { } x ? LockReason(x, patches[0].Id)! : Loc.DeviceRemoved.Text); return; }
        var matrix = state.Live != null && patches.All(p => p is MatrixEdit) ? now.Find<KeyboardMatrix>() : null;
        var body = patches.Length == 1 ? summary : (matrix == null ? Loc.NChangesWillBeWrittenAndVerified : Loc.KeyBatchConfirm)
            .Format(summary, patches.Length);
        if (!await Confirm(title, body, Loc.Apply.Text) || closed) return;
        if (matrix != null)
        {
            var request = new Write(d.Id, new ApplyKeyBatch(matrix.Profile, [.. patches.Cast<MatrixEdit>()]));
            Post(d.Id, "batch", async () =>
            {
                using var stop = new CancellationTokenSource();
                keyBatch = stop;
                batch = (0, patches.Length);
                Refresh();
                Reply reply;
                try { reply = await hub.ExecuteAsync(request, stop.Token); }
                catch (OperationCanceledException) when (stop.IsCancellationRequested)
                {
                    Notify(Loc.StoppedAfterWrites.Format(0, patches.Length), key: "batch");
                    return;
                }
                finally { keyBatch = null; batch = null; }
                if (closed) return;
                state = reply.State;
                if (reply.Success)
                {
                    done?.Invoke();
                    Notify(Loc.AllChangesWrittenAndVerified.Format(patches.Length), key: "batch");
                }
                else if (reply.Outcome == Outcome.Partial && stop.IsCancellationRequested)
                    Notify(Loc.KeyBatchStopped.Text, key: "batch");
                else Report(request, reply);
                epoch++;
                ResyncIfEmpty(d.Id);
            });
            return;
        }
        Post(d.Id, "batch", async () =>
        {
            stopBatch = false;
            int ok = 0;
            Patch? failed = null;
            Reply? refusal = null;
            try
            {
                foreach (var patch in patches)
                {
                    if (stopBatch) break;
                    if (patches.Length > 1) { batch = (ok, patches.Length); Refresh(); }
                    var reply = await hub.ExecuteAsync(new Write(d.Id, patch));
                    if (closed) return;
                    state = reply.State;
                    if (!reply.Success) { (failed, refusal) = (patch, reply); break; }
                    ok++;
                }
            }
            catch (ObjectDisposedException) { return; }
            finally { batch = null; }
            if (ok == patches.Length) done?.Invoke();
            epoch++;
            if (failed != null) { Report(new Write(d.Id, failed), refusal!); if (patches.Length > 1) Notify(Loc.WrittenTheRestWereSkipped.Format(ok, patches.Length), key: "batch"); }
            else if (ok < patches.Length) Notify(Loc.StoppedAfterWrites.Format(ok, patches.Length), key: "batch");
            else Notify(patches.Length > 1 ? Loc.AllChangesWrittenAndVerified.Format(ok) : Loc.WrittenAndVerified.Text, key: "batch");
            ResyncIfEmpty(d.Id);
        });
    }

    // Some global keyboard writes invalidate the per-key snapshot. Read it again right away.
    void ResyncIfEmpty(string id)
    {
        if (page == "focus" && focus == id && state.Devices.GetValueOrDefault(id) is { } d && d.Find<KeyboardMatrix>() is { Keys.IsEmpty: true })
            Sync(SyncRequest(d));
    }
}
