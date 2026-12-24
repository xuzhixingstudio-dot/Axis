using System.Net;
using System.Net.NetworkInformation;
using UniHub.Adapter.OpenRgbBridge;
using UniHub.Shared;
using UniHub.Transport;

namespace UniHub.Host;

internal sealed class BoardLighting
{
    private static MsiLighting Connect(bool sdkBoard = false) => new() { UseSdkBoard = sdkBoard, NativeMemory = Ipc.DaemonViewClient.ForLiveControl().ExecuteAsync };
    private MsiLighting lights = Connect();

    internal static LivePeripheral Create(Dictionary<string, Func<Device, Patch, Device>>? readbacks = null)
    {
        var bridge = new BoardLighting();
        if (readbacks != null) readbacks["board"] = (device, _) => bridge.Project(device);
        return new("board", "msi", bridge.Read, bridge.Apply, () => bridge.lights.Release(), () => bridge.lights.Dispose())
        {
            Recheck = id =>
            {
                if (id != CapabilityId.Rgb) return false;
                if (bridge.lights.Memory is { SupportsEffects: true, Degraded: true })
                    bridge.lights.SetMemory(new(MemoryAction.Retry));
                if (bridge.lights.BoardHealth == Health.Degraded || bridge.lights.MemoryHealth == Health.Degraded)
                {
                    bridge.lights.Dispose();
                    bridge.lights = Connect(bridge.lights.UseSdkBoard);
                }
                return true;
            }
        };
    }

    // Read only the local listener table. A refused loopback connection can otherwise
    // outlast the SDK deadline on Windows and be misreported as a slow server.
    internal static bool HasListener(IEnumerable<IPEndPoint> listeners) => listeners.Any(endpoint =>
        endpoint.Port == 6742 && (endpoint.Address.Equals(IPAddress.Any) ||
            endpoint.Address.Equals(IPAddress.Loopback) || endpoint.Address.Equals(IPAddress.IPv6Any)));

    private Device Read(Device? board)
    {
        if (board == null) throw new InvalidOperationException();
        bool generic = !MsiLighting.NativeBoard;
        if (generic != lights.UseSdkBoard)
        {
            lights.Dispose();
            lights = Connect(generic);
        }
        lights.Resume();
        bool sdk;
        try { sdk = HasListener(IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()); }
        catch (NetworkInformationException) { sdk = false; }
        lights.PullAsync(discoverMemory: sdk).GetAwaiter().GetResult();
        return Project(board);
    }

    private Device Project(Device board)
    {
        bool generic = lights.UseSdkBoard;
        var ram = lights.Memory;
        if (generic && lights.BoardAccess == Access.Read && ram == null && lights.BoardHealth == Health.Healthy)
            return board with { Capabilities = board.Capabilities.Remove(CapabilityId.Rgb) };
        string route = ram?.SupportsEffects == true ? "PawnIO" : "OpenRGB";
        string memory = ram is { Count: > 0 } ? $"{ram.Count} × 内存  ·  {ram.Mode}" : lights.MemoryNotice ?? "未连接";
        var zones = lights.Zones.Where(z => z.Zone != MsiZone.SelectAll).GroupBy(z => (z.ModeName, z.Rgb)).Select(g =>
            $"{string.Join(" · ", g.Select(z => z.Zone))}   /   {g.Key.ModeName}  #{g.Key.Rgb:X6}");
        string scope = lights.BoardAccess == Access.Read && lights.MemoryAccess == Access.ReadWrite ? "仅内存可控" : "";
        var status = string.Join("\n", new[] { generic ? $"OpenRGB SDK · {memory}" : $"Mystic Light  ·  761 B    /    {route}  ·  {memory}",
            lights.CanTakeOverBoard ? "检测到 LEDKeeper2.exe 占用灯控，可确认接管或自行退出灯光进程后重试" : lights.BoardNotice, ram?.Notice, scope }
            .Concat(zones).Where(s => !string.IsNullOrEmpty(s)));
        var value = new Lighting(generic ? route : "HID + " + route, status, lights.CanRestore, false)
            {
                Memory = ram, SupportsEffects = !generic || lights.BoardAccess == Access.ReadWrite,
                SupportedEffects = lights.BoardAccess == Access.ReadWrite ? [.. lights.SupportedEffects()] : [],
                BoardHealth = lights.BoardHealth, MemoryHealth = lights.MemoryHealth,
                EffectsWritable = lights.BoardAccess == Access.ReadWrite,
                CanTakeOver = lights.CanTakeOverBoard,
                Zones = string.Join("|", lights.Zones.Where(z => z.Zone != MsiZone.SelectAll).Select(z => z.Zone))
            };
        var access = lights.BoardAccess == Access.ReadWrite || lights.MemoryAccess == Access.ReadWrite
            ? Access.ReadWrite : Access.Read;
        var health = access == Access.Read && (lights.BoardHealth == Health.Degraded || lights.MemoryHealth == Health.Degraded)
            ? Health.Degraded : Health.Healthy;
        return board with { Capabilities = board.Capabilities.SetItem(value.Id, new(value, access, health)) };
    }

    private Outcome Apply(Patch patch) => patch switch
    {
        LightsOff { Zone: { } zone } => lights.BlackoutZone(zone),
        SetMemoryLight { Action: not (MemoryAction.Read or MemoryAction.Retry) } m => lights.SetMemory(new(m.Action, m.Color, m.Speed, m.Dimm)),
        SetLightEffect effect => lights.SetEffect(effect.Effect, effect.Color, effect.Zone),
        StaticColor color => lights.SetColorAsync(color.Color).GetAwaiter().GetResult(),
        LightsOff => lights.BlackoutAsync().GetAwaiter().GetResult(),
        RestoreLighting => lights.RestoreAsync().GetAwaiter().GetResult(),
        _ => Outcome.Invalid
    };
}
