using System.Collections.Concurrent;
using System.Collections.Immutable;
using UniHub.Shared;
using UniHub.Transport;

namespace UniHub.Ipc;

public sealed partial class LiveControlledHubClient : ISafeShutdownHubClient, IDisposable
{
    private readonly LiveControls controls;
    public Func<IEnumerable<LivePeripheral>>? DiscoverLamps { get; init; }
    private readonly ConcurrentDictionary<string, LivePeripheral> lamps = new();
    private IEnumerable<LivePeripheral> Bindings => controls.Peripherals.Concat(lamps.Values);
    private long nextLampScan;

    private void RefreshLamps()
    {
        if (DiscoverLamps == null || global || vendors.Count != 0 || Environment.TickCount64 < nextLampScan) return;
        nextLampScan = Environment.TickCount64 + 5000;
        var found = DiscoverLamps().ToDictionary(b => b.Id);
        foreach (var id in lamps.Keys.Except(found.Keys).ToArray())
        {
            if (lamps.TryRemove(id, out var old)) old.Dispose();
            Remove(id);
        }
        foreach (var (id, binding) in found)
            if (!lamps.TryAdd(id, binding)) binding.Dispose();
    }
    private readonly LiveReadOnlyHubClient probes;
    private readonly bool hasGpuSupplement;
    // The reader uses Task.Run and may outlive its caller. Capture that poll's
    // token in its execution context, never overwrite a pending read's token.
    private readonly AsyncLocal<CancellationToken>? peripheralPoll;
    private readonly Lock sync = new();
    private volatile ImmutableHashSet<string> released = [];
    private readonly ConcurrentDictionary<string, Lock> lanes = new();
    private readonly Lock previewGate = new();
    private readonly Lock ledger = new();
    private readonly Dictionary<string, Task> polling = [];
    private readonly Dictionary<string, long> nextPoll = [];
    private readonly ConcurrentDictionary<string, string> unavailable = new();
    private ImmutableHashSet<string> inventory = [];
    public IReadOnlyDictionary<string, Func<Device, Patch, Device>> VerifiedReadbacks { get; init; }
        = ImmutableDictionary<string, Func<Device, Patch, Device>>.Empty;

    private static string Domain(string id) => id switch
    {
        "omni" => "LampArray",
        _ when id.StartsWith("lamp/", StringComparison.Ordinal) => "LampArray",
        _ when id.StartsWith(Monitor, StringComparison.Ordinal) => "ddc",
        _ => id
    };
    private Lock Lane(string id) => lanes.GetOrAdd(Domain(id), _ => new Lock());

    private void Put(Device value)
    {
        lock (sync) raw = raw with { Devices = raw.Devices.SetItem(value.Id, value) };
    }

    private void Remove(string id)
    {
        lock (sync) raw = raw with { Devices = raw.Devices.Remove(id) };
    }
    private volatile ImmutableHashSet<ReadbackLock> failed = [];
    private readonly IReadbackLockStore? persistence;
    private volatile bool stateUnavailable;
    internal bool SafetyUnavailable => stateUnavailable;
    private readonly HashSet<ReadbackLock> unsaved = [];
    private volatile ImmutableHashSet<string> vendors = ImmutableHashSet<string>.Empty.WithComparer(StringComparer.OrdinalIgnoreCase);
    private volatile bool global;
    private int wakes;
    private volatile ISizePreview? size;
    private string? sizeDevice;
    private long previewRevision;
    private Layout? originalLayout;
    private bool layoutUnverified;

    private Outcome ResolveSize(bool confirm)
    {
        if (size == null) return Outcome.NotFound;
        try
        {
            if (confirm && !size.Confirm()) return Outcome.Invalid;
            if (!confirm)
            {
                size.Rollback();
                if (size.RollbackError != null || size.Deadline != null)
                    throw new IOException("尺寸回滚未确认");
            }
            size.Dispose();
            // Confirmation keeps the verified SET. Rollback verified the original internally,
            // but the interface has no getter. Hide the expired value until the next DDC poll.
            if (!confirm && sizeDevice != null && raw.Devices.GetValueOrDefault(sizeDevice)?.Find<DisplayDdc>() is { } ddc)
                Update(sizeDevice, ddc with { Items = ddc.Items.Remove(0xff), SupportsSizePreview = false });
            sizeDevice = null;
            size = null;
            return Outcome.Applied;
        }
        catch (Exception)
        {
            if (sizeDevice != null) Degrade(new(sizeDevice, CapabilityId.DisplayDdc, 0xff));
            return Outcome.ReadbackMismatch;
        }
    }
    private volatile HubSnapshot raw = new(ImmutableDictionary<string, Device>.Empty, [], [], null, null, false, false, [])
        { Live = new([]) };

    private const string Audio = "audio", Display = "display", Network = "network", Windows = "windows";
    private const string Monitor = "display/";
    private static string MonitorVendor(Screen screen) =>
        screen.Model.StartsWith("SDM27Q102", StringComparison.OrdinalIgnoreCase) ||
        screen.Model.StartsWith("SDM27Q10S", StringComparison.OrdinalIgnoreCase) ||
        screen.Model.StartsWith("SDM-27Q102", StringComparison.OrdinalIgnoreCase) ||
        screen.Model.StartsWith("SDM-27Q10S", StringComparison.OrdinalIgnoreCase) ? "sony" : "mccs";

    public LiveControlledHubClient(LiveControls controls, params LiveSource[] telemetry)
        : this(controls, null, telemetry) { }

    public LiveControlledHubClient(LiveControls controls, IReadbackLockStore? persistence, params LiveSource[] telemetry)
        : this(controls, persistence, telemetry, new ReadOnlySources()) { }

    public LiveControlledHubClient(LiveControls controls, IReadbackLockStore? persistence,
        LiveSource[] telemetry, ReadOnlySources supplements)
    {
        this.persistence = persistence;
        if (persistence != null)
        {
            if (persistence.LoadLocks() is { } saved) failed = saved;
            else stateUnavailable = true;
        }
        this.controls = controls;
        var guarded = supplements.Peripherals as IGuardedPeripheralSource;
        if (guarded != null)
        {
            peripheralPoll = new();
            guarded.BindGuard((vendor, id) => !frozen &&
                Handle(ReadOnlySources.PeripheralPrefix + id, vendor) == HandleState.Acquired, () => peripheralPoll.Value);
        }
        experiments = guarded as IExperimentalPeripheralSource;
        if (experiments != null)
        {
            try
            {
                foreach (var record in experiments.Load()) entries.Add(record.DeviceId, record);
            }
            catch (Exception) { experimentalUnavailable = true; }
        }
        hasGpuSupplement = supplements.Gpu != null;
        probes = new([.. telemetry.Select(s => Guard(s)), .. supplements.Probes()
            .Select(s => Guard(s, guarded != null && s.Name == ReadOnlySources.PeripheralName))]);
    }

    private void Degrade(ReadbackLock failure)
    {
        lock (ledger)
        {
            if (failed.Contains(failure)) return;
            failed = failed.Add(failure);
            if (persistence?.TryRecord(failure) != false) return;
            unsaved.Add(failure);
            stateUnavailable = true;
        }
    }

    // Each host probe opens short-lived handles. Keep the last inventory while paused.
    private LiveSource Guard(LiveSource source, bool perDevice = false)
    {
        Device[] last = [];
        return source with
        {
            Read = () =>
            {
                lock (sync)
                    // Until the first device is known, the source cannot be ruled out for a paused vendor.
                    if (frozen || global || !perDevice && ((last.Length == 0 && vendors.Count != 0) ||
                        last.Any(d => Handle(d.Id, d.VendorKey) != HandleState.Acquired)))
                        return last;
                if (!TryEnter()) return last;
                try
                {
                    var result = source.Read();
                    lock (sync)
                    {
                        if (!perDevice) return last = result;
                        // Keep the last card for a paused device without pausing unrelated receivers.
                        bool Paused(Device d) => frozen || Handle(d.Id, d.VendorKey) != HandleState.Acquired;
                        return last = [.. last.Where(Paused), .. result.Where(d => !Paused(d))];
                    }
                }
                finally { Leave(); }
            }
        };
    }

    private HandleState Handle(string id, string vendor) => global || vendors.Contains(vendor)
        || id == Network && vendors.Contains("msi")
        ? HandleState.Maintenance : released.Contains(id) || id == Network && released.Contains("board") ? HandleState.Released : HandleState.Acquired;

    // One in-flight operation per source. Native calls can outlive a poll, but never
    // publish outside their device lane or queue another copy behind a user write.
    private Task Poll(string id, Action read)
    {
        lock (sync)
        {
            if (polling.TryGetValue(id, out var prior) && !prior.IsCompleted) return prior;
            if (nextPoll.GetValueOrDefault(id) > Environment.TickCount64) return Task.CompletedTask;
            return polling[id] = Task.Run(() =>
            {
                if (!TryEnter()) return;
                try
                {
                    lock (Lane(id))
                    {
                        if (frozen) return;
                        long start = Environment.TickCount64;
                        try { read(); unavailable.TryRemove(id, out _); }
                        catch (Exception) { unavailable[id] = id; }
                        // Slow native probes get a quiet interval after completion. A user
                        // command or a requested recheck never consults this schedule.
                        if (Environment.TickCount64 - start >= 300)
                            lock (sync) nextPoll[id] = Environment.TickCount64 + (id is "tv" or "LampArray" ? 3000 : 1000);
                    }
                }
                finally { Leave(); }
            });
        }
    }

    private void Probe(string id, string vendor, Func<Device> read)
    {
        if (Handle(id, vendor) != HandleState.Acquired) return;
        var updated = read();
        if (Handle(id, vendor) != HandleState.Acquired) return;
        if (id is "pointer" or "he" or "headset" or "omni" &&
            !updated.Connected && !raw.Devices.ContainsKey(id)) return;
        Put(updated);
    }

    private void ReadBinding(LivePeripheral binding, HubSnapshot other)
    {
        var source = other.Devices.GetValueOrDefault(binding.Id);
        if (binding.Id == "ulanzi" && source == null) { binding.Release(); Remove(binding.Id); return; }
        Probe(binding.Id, source?.VendorKey ?? binding.Vendor, () => binding.Read(source));
    }

    private void ReadAudio()
    {
        Probe(Audio, Windows, () =>
        {
            var audio = Device(Audio, Windows, DeviceCategory.Session, "Core Audio", controls.ReadAudio());
            if (controls.ReadGameAudio == null || Handle("headset", "sony") != HandleState.Acquired) return audio;
            try
            {
                var game = controls.ReadGameAudio();
                unavailable.TryRemove("GameAudio", out _);
                return audio with { Capabilities = audio.Capabilities.SetItem(game.Id,
                    new Slot(game, controls.ApplyGameAudio == null ? Access.Read : Access.ReadWrite)) };
            }
            catch (Exception) { unavailable["GameAudio"] = "GameAudio"; return audio; }
        });
    }

    private void ReadDisplay()
    {
        long version;
        lock (previewGate)
        {
            RefreshPreview();
            version = previewRevision;
        }
        if (Handle(Display, Windows) != HandleState.Acquired) return;
        var topology = controls.Display.Read();
        lock (previewGate)
            if (version == previewRevision && Handle(Display, Windows) == HandleState.Acquired)
                Put(Device(Display, Windows, DeviceCategory.Session, "DisplayConfig", topology));
    }

    private void ReadMonitors()
    {
        if (size != null || Handle(Display, Windows) != HandleState.Acquired ||
            raw.Devices.GetValueOrDefault(Display)?.Find<DisplayTopology>() is not { } topology) return;
        var screens = topology.Outputs.Where(s => !s.Virtual).ToArray();
        foreach (var id in raw.Devices.Keys.Where(k => k.StartsWith(Monitor, StringComparison.Ordinal)))
            if (!screens.Any(s => Monitor + s.Id == id)) Remove(id);
        foreach (var screen in screens)
        {
            string id = Monitor + screen.Id;
            var vendor = MonitorVendor(screen);
            try
            {
                Probe(id, vendor, () => Device(id, vendor, DeviceCategory.Display, screen.Model,
                    topology.Layout.Screens[screen.Id].Enabled ? controls.ReadDdc(screen.Id)
                        : new DisplayDdc(ImmutableDictionary<byte, Vcp>.Empty)));
                unavailable.TryRemove(id, out _);
            }
            catch (Exception) { unavailable[id] = id; }
        }
    }

    public async ValueTask<HubSnapshot> PullAsync(CancellationToken cancellationToken = default)
    {
        Enter();
        try { return await PullCore(cancellationToken).ConfigureAwait(false); }
        finally { Leave(); }
    }

    private async ValueTask<HubSnapshot> PullCore(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (peripheralPoll != null) peripheralPoll.Value = cancellationToken;
        var inventoryTask = probes.PullAsync(cancellationToken);
        if (peripheralPoll != null) peripheralPoll.Value = default;
        var display = Poll(Display, ReadDisplay);
        async Task Monitors()
        {
            await display.ConfigureAwait(false);
            await Poll("ddc", ReadMonitors).ConfigureAwait(false);
        }
        var work = new Dictionary<string, Task>
        {
            [Display] = display, ["ddc"] = Monitors(), [Audio] = Poll(Audio, ReadAudio),
            [Network] = Poll(Network, () => Probe(Network, Windows, () =>
            {
                var (name, plan) = controls.ReadPower();
                return Device(Network, Windows, DeviceCategory.System, name,
                    controls.ReadNetwork() with { WakeRequests = wakes }, plan);
            }))
        };
        var other = await inventoryTask.ConfigureAwait(false);
        var ids = other.Devices.Keys.Where(id => id is not (Audio or Display or Network) &&
            !id.StartsWith(Monitor, StringComparison.Ordinal) && !controls.Peripherals.Any(b => b.Id == id) &&
            (!hasGpuSupplement || !ReadOnlySources.Covered(id, other.Devices))).ToImmutableHashSet();
        lock (sync)
        {
            var devices = raw.Devices.RemoveRange(inventory.Except(ids)).SetItems(ids.Select(id => KeyValuePair.Create(id, other.Devices[id])));
            inventory = ids;
            raw = raw with { Devices = devices };
        }
        foreach (var binding in controls.Peripherals)
            work[binding.Id] = Poll(binding.Id, () => ReadBinding(binding, other));
        if (DiscoverLamps != null)
            work["LampArray"] = Poll("LampArray", () =>
            {
                RefreshLamps();
                foreach (var binding in lamps.Values) ReadBinding(binding, other);
            });
        try { await Task.WhenAll(work.Values).WaitAsync(TimeSpan.FromMilliseconds(300), cancellationToken).ConfigureAwait(false); }
        catch (TimeoutException) { }
        var missing = other.Live!.Unavailable.Concat(unavailable.Keys)
            .Concat(work.Where(p => !p.Value.IsCompleted).Select(p => p.Key)).Distinct().ToImmutableArray();
        lock (sync) raw = raw with { Live = raw.Live! with { Unavailable = missing } };
        return Snapshot();
    }

    private static Device Device(string id, string vendor, DeviceCategory category, string name, params Capability?[] values)
        => new(id, vendor, category, id, name, values.OfType<Capability>().ToImmutableDictionary(v => v.Id,
            v => new Slot(v, v is PlatformNetwork { WakeTarget.Length: 0 } ? Access.Read : Access.ReadWrite)));

    private void Update(string id, Capability actual, string? name = null)
    {
        var device = raw.Devices[id];
        var slot = device.Capabilities[actual.Id] with { Value = actual };
        Put(device with { Model = name ?? device.Model, Capabilities = device.Capabilities.SetItem(actual.Id, slot) });
    }

    private void RefreshPreview()
    {
        if (size is { Deadline: null, RollbackError: null }) ResolveSize(false);
        var deadline = controls.Display.Deadline ?? size?.Deadline;
        bool rollbackFailed = controls.Display.RollbackFailed || size?.RollbackError != null || layoutUnverified;
        if (controls.Display.RollbackFailed) Degrade(new(Display, CapabilityId.DisplayTopology));
        // The independent timer can restore while another device is being operated.
        if (raw.DisplayConfirmationDeadline != null && deadline == null && raw.Devices.ContainsKey(Display)
            && Handle(Display, Windows) == HandleState.Acquired)
        {
            try { ReadRestoredLayout(); }
            catch (Exception)
            {
                layoutUnverified = originalLayout != null;
                rollbackFailed = true;
                Degrade(new(Display, CapabilityId.DisplayTopology));
            }
        }
        lock (sync) raw = raw with
        {
            DisplayConfirmationDeadline = deadline, SizePreviewDevice = sizeDevice,
            Live = raw.Live! with
            {
                DisplayRollbackFailed = rollbackFailed,
                Diagnostics = controls.Display is AgentDisplayPreview { Warning: { } warning } ? [warning] : []
            }
        };
    }

    internal HubSnapshot Snapshot()
    {
        var state = raw;
        return state with
        {
            ExperimentalDevices = ExperimentalStates(),
            GlobalMaintenance = global, MaintenanceVendors = vendors,
            Live = stateUnavailable ? state.Live! with
                { Unavailable = state.Live!.Unavailable.Add("安全状态不可用，写入已锁定") } : state.Live,
            Devices = state.Devices.Values.ToImmutableDictionary(d => d.Id, Project)
        };
    }

    // Use the existing persistent device key format without recording audio endpoint names.
    private static string EndpointKey(string endpoint) => Audio + "/" + Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(endpoint)));
    private const string Ram = "board/memory", BoardLight = "board/lighting";

    private Device Project(Device d)
    {
        var handle = Handle(d.Id, d.VendorKey);
        bool locked = handle != HandleState.Acquired || !d.Connected;
        Slot ProjectSlot(Slot slot)
        {
            var value = slot.Value;
            if (stateUnavailable || failed.Contains(new(d.Id, value.Id))) slot = slot with { Health = Health.Degraded };
            if (value is AudioRouting audio && failed.Any(f => f.Capability == CapabilityId.AudioRouting))
            {
                var ports = audio.Endpoints.ToImmutableDictionary(p => p.Key, p => p.Value with
                    { ReadbackFailed = failed.Contains(new(EndpointKey(p.Key), value.Id)) });
                slot = slot with { Value = audio with { Endpoints = ports } };
                if (ports.Count > 0 && ports.Values.All(p => p.ReadbackFailed)) slot = slot with { Health = Health.Degraded };
            }
            if (d.Id == "board" && value is Lighting light)
            {
                bool badBoard = light.BoardHealth == Health.Degraded || failed.Contains(new(BoardLight, value.Id));
                bool badRam = light.MemoryHealth == Health.Degraded || failed.Contains(new(Ram, value.Id));
                slot = slot with { Value = light with
                {
                    BoardHealth = badBoard ? Health.Degraded : Health.Healthy,
                    MemoryHealth = badRam ? Health.Degraded : Health.Healthy,
                    EffectsWritable = !badBoard && light.EffectsWritable,
                    Memory = badRam && light.Memory != null ? light.Memory with { Writable = false, Degraded = true } : light.Memory
                } };
                if (badBoard && (badRam || light.Memory is not { Writable: true }) ||
                    badRam && !light.EffectsWritable && light.Memory != null)
                    slot = slot with { Health = Health.Degraded };
            }
            bool monitorPaused = value is DisplayTopology top && top.Outputs.Any(s =>
                released.Contains(Monitor + s.Id) || vendors.Contains(MonitorVendor(s)));
            if (value is GameAudio && Handle("headset", "sony") != HandleState.Acquired)
                slot = slot with { Access = Access.Read };
            if (locked || monitorPaused || slot.Health != Health.Healthy || slot.Tier != 1)
                slot = slot with { Access = Access.Read };
            if (value is not DisplayDdc ddc) return slot;
            var items = ddc.Items.ToBuilder();
            foreach (var v in ddc.Items.Values)
            {
                bool bad = failed.Contains(new(d.Id, value.Id, v.Code)) || v.Health == Health.Degraded;
                bool approved = v.Code is 0x10 or 0x12 or 0x14 or 0x16 or 0x18 or 0x1A or 0x60 or 0x62 or 0xDC or 0xE0
                    || Enum.IsDefined((DisplayTuning)v.Code);
                if (bad || slot.Access == Access.Read || !approved
                    || Handle(Display, Windows) != HandleState.Acquired)
                    items[v.Code] = v with { Access = Access.Read, Health = bad ? Health.Degraded : v.Health };
            }
            bool sizeAllowed = ddc.SupportsSizePreview && !failed.Contains(new(d.Id, value.Id, 0xff));
            return slot with { Value = ddc with { Items = items.ToImmutable(), SupportsSizePreview = sizeAllowed },
                Access = items.Values.Any(v => v.Access == Access.ReadWrite) ||
                    slot.Access == Access.ReadWrite && sizeAllowed && controls.SizePreview != null &&
                    Handle(Display, Windows) == HandleState.Acquired ? Access.ReadWrite : Access.Read };
        }
        return d with { Handle = handle, Capabilities = d.Capabilities.ToImmutableDictionary(p => p.Key, p => ProjectSlot(p.Value)) };
    }

    public async ValueTask<Reply> ExecuteAsync(HubCommand command, CancellationToken cancellationToken = default)
    {
        Enter();
        try { return await ExecuteCore(command, cancellationToken).ConfigureAwait(false); }
        finally { Leave(); }
    }

    internal ValueTask<Reply> ExecuteCore(HubCommand command, CancellationToken cancellationToken) =>
        new(Task.Run(() =>
        {
            if (ExperimentalId(command) is { } deviceId)
                return ExperimentalCommand(deviceId, command, cancellationToken);
            var id = command switch
            {
                PullMacros pull => pull.DeviceId, WriteMacroSlot edit => edit.DeviceId,
                Write w => w.DeviceId, RetryRead retry => retry.DeviceId, SetReleased r => r.DeviceId,
                SetPolicyConfig => Audio, ConfigureScreen => "tv", SetMaintenance => "maintenance",
                _ => "preview"
            };
            bool preview = id is Display or "preview" || command is Write { Change: SetDisplaySizeMode } ||
                command is SetReleased && Domain(id) == "ddc";
            lock (Lane(id))
            {
                Outcome result;
                if (preview)
                {
                    lock (previewGate)
                    {
                        previewRevision++;
                        result = Execute(command);
                        RefreshPreview();
                    }
                }
                else result = Execute(command, cancellationToken);
                string? message = result switch
                {
                    Outcome.Applied when command is Write { Change: SetLayout or SetHdr } &&
                        controls.Display is AgentDisplayPreview agent => agent.Warning,
                    Outcome.ConfirmationRequired when command is Write { Change: PatchEndpoint { MakeDefault: true } } =>
                        "请确认切换默认输出。80% 是独立的高音量确认阈值。",
                    Outcome.ConfirmationRequired when command is Write { Change: PatchEndpoint } =>
                        "音量将超过 80% 高音量确认阈值。确认仅适用于音量，不解除监听设备默认输出保护。",
                    Outcome.Locked when command is Write { Change: PatchEndpoint { MakeDefault: true } port } &&
                        raw.Devices.GetValueOrDefault(Audio)?.Find<AudioRouting>()?.Endpoints.GetValueOrDefault(port.EndpointId)?.DefaultSwitchRestriction is { } reason => reason,
                    Outcome.Applied when command is RetryRead => "已重新读取，请核对实际值后手动应用。",
                    Outcome.ReadbackMismatch when preview && raw.Live!.DisplayRollbackFailed => "显示回退失败，请重试立即回退。",
                    Outcome.ReadbackMismatch when command is Write attempted => Mismatch(attempted),
                    Outcome.PolicyDisabled => $"Windows Build {Environment.OSVersion.Version.Build} 未开放 IPolicyConfig 默认端点切换。",
                    Outcome.Applied when command is Write { Change: SetPowerPlan { Mode: not Plan.Balanced } } =>
                        raw.Devices.GetValueOrDefault(Network)?.Find<PowerPlan>()?.Guidance is { Length: > 0 } guidance ? guidance : null,
                    Outcome.Applied when command is Write { Change: SetEqProfile or ImportEqProfile } => "已更新本地 EQ 配置，未写入音频处理器。",
                    Outcome.Applied when command is Write { Change: ControlScreen { Action: ScreenAction.Toast } } => "电视已应答通知请求。",
                    Outcome.Applied when command is Write { Change: WakeTv or ControlScreen { Action: ScreenAction.Wake } } => "已发送唤醒包，未验证设备是否开机。",
                    Outcome.ReadbackMismatch => "写入或回读失败，已锁定受影响项目。",
                    _ => null
                };
                return new Reply(result, Snapshot(), result != Outcome.Applied && command is Write w ? [w] : [])
                    { Message = message };
            }
        }, cancellationToken));

    private Outcome Execute(HubCommand command, CancellationToken cancellationToken = default)
    {
        switch (command)
        {
            case SetMaintenance(var enabled, var vendor):
                lock (previewGate)
                {
                    if (enabled && (vendor == null || vendor.Equals(Windows, StringComparison.OrdinalIgnoreCase)
                        || vendor.Equals("sony", StringComparison.OrdinalIgnoreCase) || vendor.Equals("mccs", StringComparison.OrdinalIgnoreCase)))
                    {
                        previewRevision++;
                        bool restored = EndPreview();
                        RefreshPreview();
                        if (!restored) return Outcome.ReadbackMismatch;
                    }
                    if (vendor == null) global = enabled;
                    else vendors = enabled ? vendors.Add(vendor) : vendors.Remove(vendor);
                }
                if (!enabled) lock (sync) nextPoll.Clear();
                if (enabled)
                    foreach (var binding in Bindings)
                        if (vendor == null || (raw.Devices.GetValueOrDefault(binding.Id)?.VendorKey ?? binding.Vendor).Equals(vendor, StringComparison.OrdinalIgnoreCase))
                            lock (Lane(binding.Id)) binding.Release();
                return Outcome.Applied;
            case SetReleased(var id, var pause):
                if (!raw.Devices.ContainsKey(id) && !released.Contains(id)) return Outcome.NotFound;
                if (pause && (id == Display || id.StartsWith(Monitor, StringComparison.Ordinal)) && !EndPreview())
                    return Outcome.ReadbackMismatch;
                if (pause)
                {
                    Bindings.FirstOrDefault(p => p.Id == id)?.Release();
                    lock (sync) released = released.Add(id);
                }
                else lock (sync)
                {
                    released = released.Remove(id);
                    nextPoll.Remove(Domain(id));
                }
                return Outcome.Applied;
            case ConfirmDisplaySizeMode: return ResolveSize(true);
            case RevertDisplaySizeMode: return ResolveSize(false);
            case ResolveDisplay(var confirm):
                if (size != null) return ResolveSize(confirm);
                if (Handle(Display, Windows) != HandleState.Acquired) return Outcome.Locked;
                if (confirm)
                {
                    try
                    {
                        if (!controls.Display.Confirm()) return Outcome.Invalid;
                        originalLayout = null;
                        return Outcome.Applied;
                    }
                    catch (Exception) { Degrade(new(Display, CapabilityId.DisplayTopology)); return Outcome.ReadbackMismatch; }
                }
                return EndPreview() ? Outcome.Applied : Outcome.ReadbackMismatch;
            case ConfigureScreen edit:
                if (stateUnavailable || Handle("tv", "lg") != HandleState.Acquired ||
                    Bindings.FirstOrDefault(p => p.Id == "tv") is not { Configure: { } save } tv)
                    return Outcome.Locked;
                var saved = save(edit);
                if (saved == Outcome.Applied) Put(tv.Read(null));
                return saved;
            case SetPolicyConfig policy:
                if (Handle(Audio, Windows) != HandleState.Acquired || stateUnavailable || !raw.Devices.ContainsKey(Audio)) return Outcome.Locked;
                if (controls.SetAudioPolicy == null) return Outcome.PolicyDisabled;
                controls.SetAudioPolicy(policy.Enabled);
                var audio = controls.ReadAudio();
                Update(Audio, audio);
                return audio.PolicyConfigEnabled == policy.Enabled ? Outcome.Applied : Outcome.PolicyDisabled;
            case PullMacros pull:
                return MacroOperation(pull.DeviceId, null);
            case WriteMacroSlot macro:
                return MacroOperation(macro.DeviceId, macro);
            case RetryRead retry:
                return Recheck(retry);
            case Write write:
                return Apply(write, cancellationToken);
            default:
                return Outcome.Locked;
        }
    }

    private Outcome MacroOperation(string id, WriteMacroSlot? edit)
    {
        if (stateUnavailable || !raw.Devices.TryGetValue(id, out var device) || !device.Connected ||
            device.Category is not (DeviceCategory.Pointer or DeviceCategory.Keyboard) ||
            Handle(id, device.VendorKey) != HandleState.Acquired ||
            controls.Peripherals.FirstOrDefault(b => b.Id == id) is not { } binding)
            return Outcome.Locked;
        try
        {
            OnboardMacroBank? actual;
            Outcome result;
            if (edit == null)
            {
                if (binding.PullMacros == null) return Outcome.Locked;
                actual = binding.PullMacros();
                result = Outcome.Applied;
            }
            else
            {
                if (binding.WriteMacroSlot == null || device.OnboardMacroBank is not { ReadOnlyReason: null } bank ||
                    bank.DeviceId != id || bank.LastSyncedUtc != edit.ExpectedSyncUtc) return Outcome.Locked;
                if (!edit.Confirmed) return Outcome.ConfirmationRequired;
                if (!bank.Capabilities.Accepts(edit.SlotIndex, edit.Steps, edit.RepeatMode) ||
                    !bank.Slots.Any(s => s.SlotIndex == edit.SlotIndex)) return Outcome.Invalid;
                (result, actual) = binding.WriteMacroSlot(edit);
            }
            if (actual != null && actual.DeviceId == id && actual.Capabilities.Available)
            {
                Put(device with { OnboardMacroBank = actual });
                return result;
            }
            if (result != Outcome.Applied && result != Outcome.ReadbackMismatch) return result;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException) { }
        if (device.OnboardMacroBank is { } last)
            Put(device with { OnboardMacroBank = last with { ReadOnlyReason = "ReadbackMismatch" } });
        return Outcome.ReadbackMismatch;
    }

    private Outcome Recheck(RetryRead retry)
    {
        var (id, capability, code) = retry;
        if (stateUnavailable || !raw.Devices.TryGetValue(id, out var d) ||
            Handle(id, d.VendorKey) != HandleState.Acquired || !d.Connected) return Outcome.Locked;
        try
        {
            if (Bindings.FirstOrDefault(b => b.Id == id) is { } binding)
            {
                if (binding.Recheck?.Invoke(capability) == false) return Outcome.Locked;
                d = binding.Read(d);
                Put(d);
                if (capability == CapabilityId.OnboardProfile && d.Find<ProfileSlot>() != null) return Outcome.Applied;
                if (id == "board" && capability == CapabilityId.Rgb && d.Find<Lighting>() is { } light)
                {
                    if (light.BoardHealth == Health.Healthy && light.EffectsWritable && !Clear(new(BoardLight, capability))) return Outcome.Locked;
                    if (light.MemoryHealth == Health.Healthy && light.Memory is { Writable: true } && !Clear(new(Ram, capability))) return Outcome.Locked;
                    if (failed.Contains(new(BoardLight, capability)) || failed.Contains(new(Ram, capability))) return Outcome.Locked;
                }
                if (d.Capabilities.GetValueOrDefault(capability) is not { Access: Access.ReadWrite, Health: Health.Healthy })
                    return Outcome.Locked;
            }
            else if (id.StartsWith(Monitor, StringComparison.Ordinal) && capability == CapabilityId.DisplayDdc &&
                Handle(Display, Windows) == HandleState.Acquired)
            {
                var codes = code.HasValue ? [code.Value] : failed.Where(f => f.Device == id &&
                    f.Capability == capability && f.Code.HasValue).Select(f => f.Code!.Value).ToArray();
                if (codes.Length == 0 && d.Find<DisplayDdc>()?.SupportsSizePreview == true) codes = [0xff];
                if (codes.Length == 0) return Outcome.Locked;
                foreach (var vcp in codes)
                {
                    var panel = id[Monitor.Length..];
                    if (vcp == 0xff)
                    {
                        lock (previewGate)
                        {
                            if (size != null && (sizeDevice != id || size.RollbackError == null ||
                                ResolveSize(false) != Outcome.Applied)) return Outcome.Locked;
                            RefreshPreview();
                            DisplayDdc ReadSize() => controls.RefreshDdc?.Invoke(panel, DisplayGroup.Display) ?? controls.ReadDdc(panel);
                            var first = ReadSize();
                            var second = ReadSize();
                            if (!first.SupportsSizePreview || first.Items.GetValueOrDefault(vcp) is not { Value: 0 or 1, Health: Health.Healthy } mode ||
                                second.Items.GetValueOrDefault(vcp) is not { Health: Health.Healthy } actualMode ||
                                actualMode.Value != mode.Value || !second.SupportsSizePreview) return Outcome.Locked;
                            Update(id, second);
                        }
                    }
                    else
                    {
                        var actual = controls.RecheckDdc?.Invoke(panel, vcp);
                        if (actual == null) return Outcome.Locked;
                        Update(id, actual);
                        if (actual.Items.GetValueOrDefault(vcp) is not { Access: Access.ReadWrite, Health: Health.Healthy })
                            return Outcome.Locked;
                    }
                    if (!Clear(new(id, capability, vcp))) return Outcome.Locked;
                }
            }
            else if (id == Audio && capability == CapabilityId.GameAudio && controls.ReadGameAudio != null &&
                Handle("headset", "sony") == HandleState.Acquired) Update(Audio, controls.ReadGameAudio());
            else if (id == Audio && capability == CapabilityId.AudioRouting)
            {
                var audio = controls.ReadAudio();
                Update(id, audio);
                foreach (var endpoint in audio.Endpoints.Keys)
                    if (!Clear(new(EndpointKey(endpoint), capability))) return Outcome.Locked;
                if (failed.Any(f => f.Capability == capability && f.Device.StartsWith(Audio + "/", StringComparison.Ordinal)))
                    return Outcome.Locked;
            }
            else if (id == Network && capability == CapabilityId.PowerPlan && controls.ReadPower().Plan is { } plan) Update(id, plan);
            else if (id == Display && capability == CapabilityId.DisplayTopology && !controls.Display.RollbackFailed &&
                controls.Display.Deadline == null) Update(id, controls.Display.Read());
            else return Outcome.Locked;
            return Clear(new(id, capability, code)) ? Outcome.Applied : Outcome.Locked;
        }
        catch (Exception) { return Outcome.Disconnected; }
    }

    private bool Clear(ReadbackLock failure)
    {
        lock (ledger)
        {
            if (!failed.Contains(failure)) return true;
            if (persistence?.TryClear(failure) == false) return false;
            failed = failed.Remove(failure);
            return true;
        }
    }

    private void ReadRestoredLayout()
    {
        var actual = controls.Display.Read();
        Update(Display, actual);
        if (originalLayout is { } expected &&
            (expected.Primary != actual.Layout.Primary || expected.Screens.Count != actual.Layout.Screens.Count ||
             expected.Screens.Any(p => actual.Layout.Screens.GetValueOrDefault(p.Key) != p.Value)))
            throw new IOException("显示布局或 HDR 回滚回读不一致");
        originalLayout = null;
        layoutUnverified = false;
    }

    private bool EndPreview()
    {
        if (size != null && ResolveSize(false) != Outcome.Applied) return false;
        if (controls.Display.Deadline == null && !controls.Display.RollbackFailed && originalLayout == null && !layoutUnverified) return true;
        try
        {
            controls.Display.Rollback();
            if (controls.Display.Deadline != null || controls.Display.RollbackFailed)
                throw new IOException("显示回滚未确认");
            if (raw.Devices.ContainsKey(Display)) ReadRestoredLayout();
            return true;
        }
        catch (Exception)
        {
            layoutUnverified = true;
            Degrade(new(Display, CapabilityId.DisplayTopology));
            return false;
        }
    }

    private void RollbackForLeave()
    {
        lock (previewGate)
        {
            bool sizing = size != null;
            bool restored = EndPreview();
            RefreshPreview();
            if (!restored || size != null || originalLayout != null || raw.DisplayConfirmationDeadline != null ||
                raw.Live!.DisplayRollbackFailed)
                throw new IOException(sizing ? "显示尺寸回滚未确认，请重试" : "显示拓扑或 HDR 回滚未确认，请重试");
        }
    }
}
