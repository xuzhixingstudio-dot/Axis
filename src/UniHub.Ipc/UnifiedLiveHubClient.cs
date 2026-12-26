using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.Ipc;

// Implemented by the interactive host only. No adapter or write access is exposed to packs.
public interface IProtocolDiagnostics
{
    ProtocolOverview Inspect(HubSnapshot snapshot, bool reload);
    string Export();
    Outcome Ignore(IgnoreUnmatchedDevices request, out ImmutableArray<string> addedIds)
    {
        addedIds = [];
        return Outcome.PolicyDisabled;
    }
    Outcome Restore(RestoreIgnoredDevices request) => Outcome.PolicyDisabled;
    HardwareReportDraft? Prepare(PrepareHardwareReport request) => null;
}

// The controlled client remains the sole writer and owns readback locks and the display timer.
public sealed partial class UnifiedLiveHubClient : ISafeShutdownHubClient, IDisposable
{
    private readonly LiveControlledHubClient local;
    private readonly bool readOnly;
    private readonly IHubIpcClient? daemon;
    private readonly ImmutableArray<string> diagnostics;
    private readonly IProtocolDiagnostics? protocols;
    private readonly IDesktopSession? desktop;
    private readonly IDeviceAppearance? appearance;

    public UnifiedLiveHubClient(LiveControlledHubClient local, bool readOnly,
        IHubIpcClient? daemon = null, ImmutableArray<string> diagnostics = default,
        IProtocolDiagnostics? protocols = null, IDesktopSession? desktop = null,
        IDeviceAppearance? appearance = null)
    {
        this.local = local;
        this.readOnly = readOnly;
        this.daemon = daemon;
        this.diagnostics = diagnostics;
        this.protocols = protocols;
        this.desktop = desktop;
        this.appearance = appearance;
        local.Attach(this);
    }

    private readonly SemaphoreSlim scenes = new(1, 1);
    private readonly SemaphoreSlim thermal = new(1, 1);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> operations = new();

    // Scene baseline, write and ownership registration are one operation on the same target.
    private SemaphoreSlim Operation(Write write) => operations.GetOrAdd(write.Change.Id switch
    {
        CapabilityId.FanCurve or CapabilityId.GpuPowerLimit => "thermal",
        CapabilityId.PlatformNetwork or CapabilityId.PowerPlan => "network",
        _ => write.DeviceId
    }, _ => new(1, 1));
    private readonly Lock publish = new();
    private readonly Lock history = new();
    private volatile HubSnapshot? current;
    private volatile HubSnapshot? service;
    private string agent = NoAgent;
    private const string NoAgent = "SessionAgent  /  未连 Daemon";
    private string? active;
    private bool competitive;
    private bool priorCompetitive;
    private readonly List<(Write Before, Write Applied)> undo = [];
    private bool preview;
    private long serviceRevision;
    private long nextConnection;

    public async ValueTask<HubSnapshot> PullAsync(CancellationToken cancellationToken = default)
    {
        local.Enter();
        try
        {
            var snapshot = await Refresh(cancellationToken).ConfigureAwait(false);
            if (local.Frozen || desktop == null || readOnly || !scenes.Wait(0)) return snapshot;
            try
            {
                await FollowForeground(desktop.ForegroundScene()).ConfigureAwait(false);
                if (local.Frozen) return current!;
                return await FollowProfile(desktop.ForegroundProcess()).ConfigureAwait(false);
            }
            finally { scenes.Release(); }
        }
        finally { local.Leave(); }
    }

    private bool Online => service is { Devices.Count: > 0, Live.StaleSince: null };
    private async Task<HubSnapshot> Refresh(CancellationToken token)
    {
        var pending = local.PullAsync(token);
        var revision = Interlocked.Read(ref serviceRevision);
        if (daemon != null && Environment.TickCount64 >= nextConnection && current?.GlobalMaintenance != true)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(900);
            HubSnapshot? snapshot;
            try { snapshot = await daemon.PullAsync(limit.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                snapshot = DaemonViewClient.Expired(service, "Daemon 连接超时");
            }
            lock (publish)
            {
                if (revision == serviceRevision)
                {
                    service = snapshot;
                    serviceRevision++;
                    agent = snapshot.Live?.Diagnostics.FirstOrDefault(d => d.StartsWith("SessionAgent  /  ")) ?? NoAgent;
                    nextConnection = Online ? 0 : Environment.TickCount64 + 500;
                }
            }
        }
        await pending.ConfigureAwait(false);
        var raw = local.Snapshot();
        foreach (var id in owned)
            if (!local.Frozen && (!Online || service?.Devices.GetValueOrDefault(id)?.Find<FanCurve>() == null ||
                raw.Devices.GetValueOrDefault(id) is not { Handle: HandleState.Acquired, Connected: true }))
                await Thermal(new(id, new RestoreAuto())).ConfigureAwait(false);
        if (preview && raw.DisplayConfirmationDeadline == null && !raw.Live!.DisplayRollbackFailed)
            ClearScene();
        if (desktop != null)
        {
            desktop.UpdateGameStatus(Online ? service?.Live?.FullscreenGame : null);
            rules = desktop.ReadRules();
            conflicts = desktop.Conflicts();
        }
        return Publish();
    }

    // Only the immutable merge runs under publish. Pack scans and appearance storage
    // may perform I/O, so apply their metadata separately to the latest revision.
    private HubSnapshot Publish(string? changed = null)
    {
        HubSnapshot snapshot;
        lock (publish)
        {
            var raw = local.Snapshot();
            if (changed != null && current != null && !local.SafetyUnavailable)
            {
                if (changed == "network" && raw.Devices.ContainsKey("board")) changed = "board";
                var subset = raw.Devices.Where(p => p.Key == changed || changed == "board" && p.Key == "network")
                    .ToImmutableDictionary();
                var delta = Project(raw with { Devices = subset });
                var devices = current.Devices.ToBuilder();
                foreach (var (key, device) in delta.Devices)
                    devices[key] = KeepAppearance(device, current.Devices.GetValueOrDefault(key));
                return current = current with
                {
                    Devices = devices.ToImmutable(), ActiveScene = active, Competitive = competitive,
                    Live = delta.Live! with { Protocols = current.Live?.Protocols },
                    Scenes = readOnly ? [] : Scenes(devices.Values)
                };
            }
            snapshot = Project(raw);
            current = snapshot;
        }
        return Decorate(snapshot, false);
    }

    private static Device KeepAppearance(Device device, Device? decorated) =>
        decorated == null || device.Model != decorated.Model ? device : device with
        {
            Colorway = decorated.Colorway, ColorwaySource = decorated.ColorwaySource,
            AvailableColorways = decorated.AvailableColorways
        };

    private HubSnapshot Decorate(HubSnapshot snapshot, bool reload)
    {
        if (appearance == null && protocols == null) return current!;
        var decorated = WithProtocols(appearance?.Decorate(snapshot) ?? snapshot, reload);
        lock (publish)
        {
            var latest = current!;
            return current = latest with
            {
                Devices = latest.Devices.ToImmutableDictionary(p => p.Key, p =>
                    KeepAppearance(p.Value, decorated.Devices.GetValueOrDefault(p.Key))),
                Live = latest.Live! with { Protocols = decorated.Live?.Protocols }
            };
        }
    }

    private static string DisplayName(string model) =>
        model.StartsWith("SDM27Q102", StringComparison.OrdinalIgnoreCase) ||
        model.StartsWith("SDM-27Q102", StringComparison.OrdinalIgnoreCase) ? "Sony INZONE M10S II" :
        model.StartsWith("SDM27Q10S", StringComparison.OrdinalIgnoreCase) ||
        model.StartsWith("SDM-27Q10S", StringComparison.OrdinalIgnoreCase) ? "Sony INZONE M10S OLED" : model;

    internal static bool Affects(Conflict conflict, Device device) =>
        device.VendorKey.Equals(conflict.VendorKey, StringComparison.OrdinalIgnoreCase) || conflict.VendorKey switch
        {
            "rgb" => device.Find<Lighting>() != null,
            "thermal" => device.Id == "board" || device.Category == DeviceCategory.Gpu,
            "corsair" => device.Id == "board" && device.Find<Lighting>()?.Memory != null,
            "gigabyte" => device.Id == "board" || device.Category == DeviceCategory.Gpu,
            "lianli" => device.Id == "board",
            _ => false
        };

    private HubSnapshot Project(HubSnapshot raw)
    {
        var devices = raw.Devices.ToBuilder();
        var remote = raw.Devices.GetValueOrDefault("board")?.Handle == HandleState.Acquired ?
            service?.Devices.GetValueOrDefault("board")?.Find<Telemetry>() : null;
        if (devices.TryGetValue("board", out var board))
        {
            var slots = board.Capabilities.ToBuilder();
            if (devices.TryGetValue("network", out var network))
            {
                devices.Remove("network");
                slots.AddRange(network.Capabilities);
            }
            if (board.Find<Telemetry>() is { } t)
            {
                static string? Channel(string key) => key switch
                {
                    "cpu.tctl" or "tctl" => "cpu.tctl", "cpu.power" or "package" => "cpu.power",
                    "cpu.ccd1" or "ccd.1" => "cpu.ccd1", "cpu.ccd2" or "ccd.2" => "cpu.ccd2", _ => null
                };
                var cpu = remote?.Metrics.Where(m => Channel(m.Key) != null || m.Key is "vrm" or "pch" or "T_SENSOR" or
                    "W_FLOW" or "vcore" or "vsoc" or "ddr5" || m.Key.StartsWith("ddr5.") || m.Key.StartsWith("board.") ||
                    m.Key.StartsWith("voltage.") || m.Key.StartsWith("fan.") || m.Key.StartsWith("pump.") || m.Key.StartsWith("tach."))
                    .Select(m => m with { Key = Channel(m.Key) ?? m.Key }).DistinctBy(m => m.Key).ToArray() ?? [];
                var merged = t with
                {
                    Source = remote == null ? "未连 Daemon" : (Online ? "Daemon · " : "Daemon 已过期 · ") + remote.Source,
                    Metrics = [.. cpu, .. t.Metrics.Where(m => Channel(m.Key) == null && !cpu.Any(x => x.Key == m.Key))],
                    Samples = remote?.Samples ?? t.Samples
                };
                slots[t.Id] = new(merged, Access.Read, service?.Devices.GetValueOrDefault("board")?.Capabilities.GetValueOrDefault(t.Id)?.Health ?? board.Capabilities[t.Id].Health);
            }
            devices["board"] = board with { Capabilities = slots.ToImmutable() };
        }

        foreach (var id in new[] { "gpu", "board" })
        {
            if (!devices.TryGetValue(id, out var device) || !device.Connected || device.Handle != HandleState.Acquired ||
                service?.Devices.GetValueOrDefault(id) is not { } peer || peer.VendorKey != device.VendorKey) continue;
            var slots = device.Capabilities.ToBuilder();
            foreach (var slot in peer.Capabilities.Values.Where(s => s.Tier == 2 && s.Value is FanCurve or GpuPowerLimit))
                slots[slot.Value.Id] = Online ? slot : slot with { Access = Access.Read, Health = Health.Degraded };
            if (id == "gpu" && peer.Find<Telemetry>() is { } latest)
                slots[latest.Id] = new(latest, Access.Read, Online ? peer.Capabilities[latest.Id].Health : Health.Degraded);
            devices[id] = device with { Capabilities = slots.ToImmutable() };
        }

        Slot Map(Slot slot)
        {
            if (slot.Value is DisplayDdc matrix)
            {
                var items = matrix.Items.ToImmutableDictionary(p => p.Key, p => readOnly
                    ? p.Value with { Access = Access.Read } : p.Value);
                slot = slot with { Value = matrix with { Items = items },
                    Access = items.Values.Any(x => x.Access == Access.ReadWrite) ||
                        matrix.SupportsSizePreview && slot.Access == Access.ReadWrite ? Access.ReadWrite : Access.Read };
            }
            return readOnly ? slot with { Access = Access.Read } : slot;
        }
        foreach (var d in devices.Values.ToArray())
        {
            var warnings = conflicts.Where(c => Affects(c, d)).Select(c => $"潜在冲突 · {c.Process} · {c.Warning}");
            var model = d.Category == DeviceCategory.Display ? DisplayName(d.Model) : d.Model;
            if (d.Find<DisplayTopology>() is { } top)
            {
                var updated = top with { Outputs = [.. top.Outputs.Select(s => s with { Model = DisplayName(s.Model) })] };
                devices[d.Id] = d with { Capabilities = d.Capabilities.SetItem(top.Id, Map(d.Capabilities[top.Id] with { Value = updated })) };
                continue;
            }
            var label = d.Find<DisplayDdc>() != null ? d.Model : d.Label;
            devices[d.Id] = d with { Model = model, RawModel = model == d.Model ? d.RawModel : d.Model, Label = label, Details = [.. d.Details, .. warnings],
                Capabilities = d.Capabilities.ToImmutableDictionary(p => p.Key, p => Map(p.Value)) };
        }
        var projected = raw with
        {
            Conflicts = conflicts, Devices = devices.ToImmutable(), ActiveScene = active, Competitive = competitive,
            Live = raw.Live! with
            {
                Unified = true, FullscreenGame = Online ? service?.Live?.FullscreenGame : null,
                Rules = rules, RuleError = desktop?.Error, DaemonConnected = Online,
                ServiceState = desktop?.ServiceState ?? DaemonServiceState.Unknown,
                StaleSince = service?.Live?.StaleSince, ReadOnly = readOnly,
                Diagnostics = [agent, .. service?.Live?.Unavailable ?? [],
                    .. service?.Live?.StaleSince != null ? service.Live.Diagnostics : [],
                    .. diagnostics.IsDefault ? [] : diagnostics, .. raw.Live.Diagnostics]
            },
            Scenes = readOnly ? [] : Scenes(devices.Values)
        };
        return projected;
    }

    private HubSnapshot WithProtocols(HubSnapshot snapshot, bool reload) => protocols == null ? snapshot :
        snapshot with { Live = snapshot.Live! with { Protocols = protocols.Inspect(snapshot, reload) } };

    private Reply ProtocolAction(HubCommand command)
    {
        if (protocols == null) return new(Outcome.PolicyDisabled, current!, []);
        try
        {
            if (command is PrepareHardwareReport request)
                return protocols.Prepare(request) is { } draft
                    ? new(Outcome.Applied, current!, []) { Report = draft }
                    : new(Outcome.PolicyDisabled, current!, []);
            if (command is IgnoreUnmatchedDevices or RestoreIgnoredDevices)
            {
                ImmutableArray<string> added = [];
                var result = command is IgnoreUnmatchedDevices ignore
                    ? protocols.Ignore(ignore, out added) : protocols.Restore((RestoreIgnoredDevices)command);
                return new(result, result == Outcome.Applied ? Decorate(current!, false) : current!, [])
                {
                    AddedIgnoredIds = added,
                    Message = result switch
                    {
                        Outcome.Locked => "未能保存忽略列表，请检查文件后重试。",
                        Outcome.Invalid => "设备列表已变化，请关闭后重新选择。",
                        _ => null
                    }
                };
            }
            if (command is ReloadProtocolPacks)
            {
                appearance?.Reload();
                return new(Outcome.Applied, Decorate(current!, true), []) { Message = "已重新加载协议包，请核对识别结果。" };
            }
            return new(Outcome.Applied, current!, []) { Message = "脱敏硬件报告已导出至 " + protocols.Export() };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return new(Outcome.Locked, current!, []) { Message = "协议包或报告目录不可用，请检查文件与权限。" };
        }
    }

    public async ValueTask<Reply> ExecuteAsync(HubCommand command, CancellationToken cancellationToken = default)
    {
        local.Enter();
        bool scene = command is ApplyScene or RevertScene or SetCompetitive;
        try
        {
            if (scene) await scenes.WaitAsync(cancellationToken).ConfigureAwait(false);
            try { return await RunCommand(command, cancellationToken).ConfigureAwait(false); }
            finally { if (scene) scenes.Release(); }
        }
        finally { local.Leave(); }
    }

    private async Task<Reply> RunCommand(HubCommand command, CancellationToken cancellationToken)
    {
        if (current == null || command is ApplyScene || command is RevertScene && !preview)
            await Refresh(cancellationToken).ConfigureAwait(false);
        Reply Result(Outcome outcome, params Write[] skipped) => new(outcome, current!, [.. skipped]);
        if (command is ReloadProtocolPacks or ExportHardwareReport or PrepareHardwareReport
            or IgnoreUnmatchedDevices or RestoreIgnoredDevices)
            return await Task.Run(() => ProtocolAction(command), cancellationToken).ConfigureAwait(false);
        // A local display preference, so it also works in read-only mode and never reaches an adapter.
        if (command is SetColorway paint)
        {
            if (appearance == null) return Result(Outcome.PolicyDisabled);
            if (!current!.Devices.TryGetValue(paint.DeviceId, out var target)) return Result(Outcome.NotFound);
            var saved = await Task.Run(() => appearance.Choose(target, paint.Colorway), cancellationToken).ConfigureAwait(false);
            if (saved == Outcome.Applied) Decorate(current, false);
            return saved == Outcome.Locked ? Result(saved) with { Message = "外观配色未能保存，请检查配置文件权限" } : Result(saved);
        }
        if (readOnly && command is not (SetMaintenance or SetReleased)) return Result(Outcome.Locked);
        if (command is EditGameRule edit)
        {
            if (desktop == null || edit.SceneId != null && !current!.Scenes.Any(s => s.Id == edit.SceneId && Automatic(s)))
                return Result(Outcome.Invalid);
            var outcome = desktop.Edit(edit);
            rules = desktop.ReadRules();
            lock (publish) current = current! with { Live = current.Live! with { Rules = rules, RuleError = desktop.Error } };
            return Result(outcome) with { Message = outcome == Outcome.Applied ? "游戏规则已保存" : "请检查进程名及配置文件权限" };
        }
        if (command is TakeOverLighting takeover)
        {
            if (!takeover.Confirmed) return Result(Outcome.ConfirmationRequired);
            if (daemon == null || current!.Devices.GetValueOrDefault("board") is not { Connected: true, Handle: HandleState.Acquired } board ||
                board.Find<Lighting>()?.CanTakeOver != true || board.Capabilities[CapabilityId.Rgb].Health != Health.Healthy)
                return Result(Outcome.Locked);
            var stopped = await daemon.ExecuteAsync(takeover, cancellationToken).ConfigureAwait(false);
            var updated = await Refresh(cancellationToken).ConfigureAwait(false);
            bool acquired = updated.Devices.GetValueOrDefault("board")?.Find<Lighting>()?.EffectsWritable == true;
            return Result(acquired ? Outcome.Applied : stopped.Success ? Outcome.Partial : stopped.Outcome)
                with { Message = acquired ? "已接管并读取当前灯效" : "灯控未接管，请检查冲突进程并重试" };
        }
        if (command is SetCompetitive c)
        {
            competitive = c.Enabled;
            if (active == "competitive") active = null;
            lock (publish) current = current! with { Competitive = competitive, ActiveScene = active };
            return Result(Outcome.Applied);
        }
        if (command is ApplyScene apply)
        {
            if (active != null || current!.DisplayConfirmationDeadline != null) return Result(Outcome.Locked);
            cancellationToken.ThrowIfCancellationRequested();
            var scene = current.Scenes.FirstOrDefault(s => s.Id == apply.SceneId);
            if (scene == null) return Result(Outcome.NotFound);
            if (current.GlobalMaintenance) return Result(Outcome.Locked, [.. scene.Changes]);
            return await StartScene(scene).ConfigureAwait(false);
        }
        if (command is RevertScene)
        {
            if (active == null) return Result(Outcome.NotFound);
            return await RestoreScene().ConfigureAwait(false);
        }
        if (command is Write { Change: SetLayout or SetHdr or SetDisplaySizeMode } && current!.DisplayConfirmationDeadline != null)
            return Result(Outcome.Locked);
        cancellationToken.ThrowIfCancellationRequested();
        if (command is Write manual)
        {
            var operation = manual.Change is RestoreAuto ? null : Operation(manual);
            if (operation != null) await operation.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var result = await Dispatch(manual, cancellationToken).ConfigureAwait(false);
                if (result.Success && manual.Change is not (RefreshDisplayDdc or RefreshKeyboardMatrix or RefreshPointerPro))
                {
                    lock (history)
                    {
                        undo.RemoveAll(saved => Overlaps(manual, saved.Applied));
                        gameUndo.RemoveAll(saved => Overlaps(manual, saved.After));
                    }
                }
                return result;
            }
            finally { operation?.Release(); }
        }
        var answer = await Dispatch(command).ConfigureAwait(false);
        if (command is SetReleased { Released: false } or SetMaintenance { Enabled: false })
            answer = answer with { State = await Refresh(cancellationToken).ConfigureAwait(false) };
        return answer;
    }

    private async Task<Reply> Dispatch(HubCommand command, CancellationToken cancellationToken = default)
    {
        if (command is SetReleased { Released: true, DeviceId: "gpu" or "board" } ||
            command is SetMaintenance { Enabled: true } pause && (pause.VendorKey == null ||
                current!.Devices.Values.Any(d => d.Id is "gpu" or "board" &&
                    d.VendorKey.Equals(pause.VendorKey, StringComparison.OrdinalIgnoreCase))))
        {
            // Drain an in-flight acquisition before publishing a release. A queued write
            // rechecks the handle inside the same lane before contacting the service.
            await thermal.WaitAsync().ConfigureAwait(false);
            try
            {
                foreach (var id in owned)
                {
                    if (command is SetReleased release && release.DeviceId != id ||
                        command is SetMaintenance { VendorKey: { } vendor } &&
                        !string.Equals(current!.Devices.GetValueOrDefault(id)?.VendorKey, vendor, StringComparison.OrdinalIgnoreCase)) continue;
                    var restored = await ApplyThermal(new(id, new RestoreAuto())).ConfigureAwait(false);
                    if (!restored.Success) return restored;
                }
                return await LocalCommand(command).ConfigureAwait(false);
            }
            finally { thermal.Release(); }
        }
        if (command is RetryRead { DeviceId: "board", Capability: CapabilityId.PowerPlan } retry)
            command = retry with { DeviceId = "network" };
        if (command is Write w)
        {
            var device = current!.Devices.GetValueOrDefault(w.DeviceId);
            if (w.Change is RestoreAuto && owned.Contains(w.DeviceId))
                return await Thermal(w).ConfigureAwait(false);
            if (w.Change is RefreshDisplayDdc) return await LocalCommand(w).ConfigureAwait(false);
            if (device?.Capabilities.GetValueOrDefault(w.Change.Id)?.Access != Access.ReadWrite ||
                w.Change is SetVcp v && device.Find<DisplayDdc>()?.Items.GetValueOrDefault(v.Code)?.Access != Access.ReadWrite)
                return new(Outcome.Locked, current, [w]);
            if (w.Change is SetDuty or FollowTemperature or RestoreAuto or SetPowerLimit or SetTemperatureTarget)
            {
                if (w.Change is not RestoreAuto && device.Find<FanCurve>()?.Warning is { } warning)
                    return new(Outcome.Locked, current, [w]) { Message = warning };
                return await Thermal(w).ConfigureAwait(false);
            }
            if (w.DeviceId == "board" && w.Change is SetPowerPlan or WakeTv)
                command = w with { DeviceId = "network" };
        }
        return await LocalCommand(command, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Reply> LocalCommand(HubCommand command, CancellationToken cancellationToken = default)
    {
        var reply = await local.ExecuteCore(command, cancellationToken).ConfigureAwait(false);
        if (preview && command is ResolveDisplay && reply.Success && reply.State.DisplayConfirmationDeadline == null)
        {
            if (command is ResolveDisplay { Confirm: true } && reply.Success) preview = false;
            else ClearScene();
        }
        var changed = command switch
        {
            Write { Change: not (SetLayout or SetHdr or SetDisplaySizeMode) } w1 => w1.DeviceId,
            RetryRead { Capability: not CapabilityId.DisplayDdc } read => read.DeviceId,
            PullMacros pull => pull.DeviceId, WriteMacroSlot edit => edit.DeviceId,
            SetPolicyConfig => "audio", ConfigureScreen => "tv",
            _ => null
        };
        return reply with { State = Publish(changed), Skipped = [.. reply.Skipped.Select(w =>
            w.DeviceId == "network" && current!.Devices.ContainsKey("board") ? w with { DeviceId = "board" } : w)] };
    }

    internal async Task RestoreProfileForLeave()
    {
        if (preview) ClearScene();
        if (!await UndoProfile().ConfigureAwait(false))
            throw new IOException("游戏配置未完整恢复，请检查设备连接和读写权限后重试");
    }

    public Task<SafeLeaveResult> PrepareLeaveAsync(CancellationToken ct = default) => local.PrepareLeaveAsync(ct);
    public void Dispose() => local.Dispose();
}
