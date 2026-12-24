using System.Collections.Immutable;
using UniHub.Ipc;
using UniHub.Shared;
using Board = UniHub.Adapter.PlatformSensors;
using static UniHub.Host.HardwareReads;

namespace UniHub.Daemon;

internal sealed class TelemetryHub(LiveReadOnlyHubClient sources, LiveReadOnlyHubClient? peripherals = null) : IHubIpcClient, IDisposable
{
    internal Adapter.OpenRgbBridge.EneMemory Memory { get; } = new();
    internal ThermalRouter Thermal { get; } = new();
    private readonly CancellationTokenSource stop = new();
    internal AgentStatus Agent { get; } = new();
    private Task? sampling, inventory;
    private volatile HubSnapshot? peripheralState;
    private string? startupLighting;

    // Optional installation check only. Do not poll HID behind the interactive owner's back.
    internal void ProbeLighting()
    {
        try
        {
            using var reader = new Adapter.OpenRgbBridge.MsiFeature();
            var zones = Adapter.OpenRgbBridge.MsiConfig.Decode(reader.Read())
                .Where(z => z.Zone != Adapter.OpenRgbBridge.MsiZone.SelectAll);
            startupLighting = "启动自检 0DB0:0076 / " + string.Join(" · ",
                zones.GroupBy(z => z.ModeName).Select(g => $"{g.Key} × {g.Count()}"));
        }
        catch (Exception e) when (e is IOException or InvalidDataException or System.ComponentModel.Win32Exception
            or UnauthorizedAccessException)
        {
            startupLighting = "启动自检 0DB0:0076 / 未读到已知配置";
        }
    }
    private volatile HubSnapshot current = new(ImmutableDictionary<string, Device>.Empty,
        [], [], null, null, false, false, []) { Live = new(["首次采集进行中"]) };

    public static TelemetryHub Create() => new(new LiveReadOnlyHubClient(
        new("NVML", () => Stamped(Graphics), Optional: true),
        new("PawnIO / CIM", () => Stamped(Motherboard))), new LiveReadOnlyHubClient(
        new("Pointer HID", Pointer, TimeSpan.FromSeconds(5), Optional: true),
        new("Headset HID", Headphones, TimeSpan.FromSeconds(5), Optional: true)));

    private static Device[] Stamped(Func<Device[]> read)
    {
        long started = TimeProvider.System.GetTimestamp();
        var devices = read();
        return [.. devices.Select(d => d.Find<Telemetry>() is { } t ? d with
        {
            Capabilities = d.Capabilities.SetItem(t.Id, d.Capabilities[t.Id] with { Value = t with { Samples = started } })
        } : d)];
    }

    private static Device[] Motherboard()
    {
        var sample = Board.Probe.CaptureDaemon();
        string vendor = Board.Nct6687PawnIoReader.Matches(sample.Manufacturer, sample.Board) ? "msi" : "cim";
        return [Device("board", vendor, DeviceCategory.System, sample.Cpu ?? "处理器型号不可用",
            sample.Board ?? "主板型号不可用", CpuChannels(Board.Codec.Decode(sample)))];
    }

    internal static Slot CpuChannels(Slot slot)
    {
        var telemetry = (Telemetry)slot.Value;
        return slot with { Value = telemetry with { Metrics = [.. telemetry.Metrics.Select(m => m with
        {
            Key = m.Key switch
            {
                "tctl" => "cpu.tctl", "package" => "cpu.power",
                "ccd.1" => "cpu.ccd1", "ccd.2" => "cpu.ccd2", _ => m.Key
            }
        })] } };
    }

    public void Start()
    {
        sampling = SampleAsync(stop.Token);
        if (peripherals != null) inventory = InventoryAsync(peripherals, stop.Token);
    }

    private async Task InventoryAsync(LiveReadOnlyHubClient reader, CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        try
        {
            do { peripheralState = await reader.PullAsync(token).ConfigureAwait(false); }
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private async Task SampleAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            do
            {
                current = await sources.PullAsync(token).ConfigureAwait(false);
                Thermal.Sample(current);
            }
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    public ValueTask<HubSnapshot> PullAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = Thermal.Describe(current);
        if (peripheralState is { } other)
            snapshot = snapshot with { Devices = other.Devices.SetItems(snapshot.Devices),
                Live = snapshot.Live! with { Unavailable = [.. snapshot.Live.Unavailable, .. other.Live!.Unavailable] } };
        string agent = Agent.Describe();
        return ValueTask.FromResult(snapshot with { Live = snapshot.Live! with
        {
            Diagnostics = startupLighting == null ? [agent] : [agent, startupLighting],
            FullscreenGame = Agent.FullscreenGame
        } });
    }

    public ValueTask<Reply> ExecuteAsync(HubCommand command, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(command is TakeOverLighting { Confirmed: true }
            ? StopConflict(cancellationToken)
            : command is MemoryRequest memory
            ? MemoryLighting(memory, cancellationToken)
            : command is ThermalRequest request
            ? Thermal.Execute(request, current, cancellationToken)
            : new Reply(Outcome.Locked, current, command is Write w ? [w] : []));

    private Reply MemoryLighting(MemoryRequest request, CancellationToken token)
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        if (process.SessionId != 0 || current.Devices.GetValueOrDefault("board") is not { VendorKey: "msi" })
            return new(Outcome.Locked, current, []);
        try
        {
            var (result, status) = Memory.Execute(request, token);
            return new(result, current, []) { Memory = status };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception
            or WaitHandleCannotBeOpenedException or InvalidOperationException)
        {
            return new(Outcome.Locked, current, []) { Memory = new(0, false, false, "", null, "内存灯控模块或总线不可用") };
        }
    }

    private Reply StopConflict(CancellationToken token)
    {
        int session = ConsoleSession.ActiveId();
        bool Authorized() => !token.IsCancellationRequested && session > 0 &&
            ConsoleSession.ActiveId() == session && ConsoleSession.IsUnlocked(session);
        bool stopped = Adapter.OpenRgbBridge.LedKeeper.StopConflict(session, Authorized);
        return new(stopped ? Outcome.Applied : Outcome.Locked, current, []);
    }

    public void Dispose()
    {
        Thermal.Dispose();
        stop.Cancel();
        sampling?.GetAwaiter().GetResult();
        inventory?.GetAwaiter().GetResult();
        stop.Dispose();
    }
}
