using System.Collections.Immutable;
using UniHub.Core;
using UniHub.Shared;

namespace UniHub.MockSandbox;

public sealed class MockHubClient : IHubIpcClient, IDisposable
{
    public HubEngine Simulation { get; }

    public MockHubClient(TimeProvider? clock = null)
    {
        var initial = Catalog.Create();
        var baseline = initial.Devices.SetItem("monitor", Catalog.Monitor(100));
        Simulation = new(initial, baseline, clock ?? TimeProvider.System);
    }

    public ValueTask<HubSnapshot> PullAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(WithTemperatures(Simulation.Pull()));
    }

    public ValueTask<Reply> ExecuteAsync(HubCommand command, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(WithTemperatures(Simulation.Execute(command, cancellationToken)));

    private static Reply WithTemperatures(Reply reply) => reply with { State = WithTemperatures(reply.State) };

    // Deterministic thermal variation within ±1 °C, driven exclusively by completed sandbox samples.
    private static HubSnapshot WithTemperatures(HubSnapshot snapshot)
    {
        var devices = snapshot.Devices;
        foreach (var d in devices.Values)
        {
            if (d.Find<Telemetry>() is not { Samples: > 0 } t || t.Metrics[0].Unit != "°C") continue;
            var phase = t.Samples * (d.Category == DeviceCategory.Gpu ? .78 : 1.03);
            var delta = Math.Round(.65 * Math.Sin(phase) + .3 * Math.Sin(phase * 2.3), 1);
            var first = t.Metrics[0];
            var sampled = t with { Metrics = t.Metrics.SetItem(0, first with { Value = first.Value + (decimal)delta }) };
            var slot = d.Capabilities[t.Id] with { Value = sampled };
            devices = devices.SetItem(d.Id, d with { Capabilities = d.Capabilities.SetItem(t.Id, slot) });
        }
        return snapshot with { Devices = devices };
    }

    public void Dispose() => Simulation.Dispose();
}

internal static partial class Catalog
{
    private static Slot Read(Capability value) => new(value, Access.Read);
    private static Slot Writeable(Capability value) => new(value, Access.ReadWrite);
    private static Slot Preview(Capability value) => new(value, Access.Read, Tier: 2);
    private static Device Device(string id, string vendor, DeviceCategory category, string label, string model,
        params Slot[] slots) => new(id, vendor, category, label, model, slots.ToImmutableDictionary(s => s.Value.Id));
    private static readonly ColorwayOption White = new("white", "白", 0xF2F2F2), Black = new("black", "黑", 0x1F1F1F),
        LavaRed = new("red", "熔岩红", 0xC8282B);
    // The simulated device reports its first finish, so "restore automatic" has something to return to.
    private static Device Finishes(Device device, params ColorwayOption[] options) =>
        (device with { AvailableColorways = [.. options] }).WithDetectedColorway(options[0].Key);
    private static Slot Firmware(string version) => Read(new FirmwareHealth(version, "版本正常 · 维护前请释放句柄"));
    private static Slot Polling(string link) => Writeable(new PollingRate(1000, [125, 250, 500, 1000, 2000, 4000, 8000], link));

    public static HubSnapshot Create()
    {
        Device[] devices = [Finishes(Mouse(), White, Black), Finishes(Headset(), Black, White), Monitor(82), Gpu(), Platform(),
            Finishes(Keyboard(true), LavaRed, Black, White), Keyboard(false),
            Audio(), Displays(), Controller(), .. Accessories()];
        return new(devices.Select(WithMacroBank).ToImmutableDictionary(d => d.Id), Scenes(),
        [
            new("MSI Center", "msi", "灯效与传感器可能被占用"),
            new("INZONEHub.exe", "sony", "耳机与显示器控制冲突"),
            new("UlanziDeck.exe", "ulanzi", "控制台按键可能被占用"),
            new("MT48Agent.exe", "neumann", "音频控制代理运行中"),
            new("GCC", "gigabyte", "显卡控制服务运行中")
        ], null, null, false, false, []);
    }
}
