using System.Collections.Immutable;
using UniHub.Shared;
using UniHub.Transport;

namespace UniHub.Ipc.Tests;

public sealed class GenericGpuSourceTests
{
    private sealed class Graphics(params GpuTelemetrySnapshot[] cards) : IReadOnlyGpuSource
    {
        public ImmutableArray<GpuTelemetrySnapshot> Read() => [.. cards];
    }

    private static GpuTelemetrySnapshot Card(string key, string vendor) =>
        new(key, vendor, "GPU", new("D3DKMT", [new("powerPercent", "功耗百分比", 39.2m, "%", 1)]));

    private static Device Dedicated(string key) => new(key, "nvidia", DeviceCategory.Gpu, "NVML", "GPU",
        ImmutableDictionary<CapabilityId, Slot>.Empty.Add(CapabilityId.Telemetry,
            new(new Telemetry("NVML", []), Access.Read)));

    [Theory]
    [InlineData("gpu", "gpu", "nvidia", true)]
    [InlineData("gpu/1", "gpu/1", "NVIDIA", true)]
    [InlineData("gpu/2", "gpu/2", "nvidia", true)]
    [InlineData("gpu", "gpu/1", "nvidia", false)]
    [InlineData("gpu/1", "gpu", "nvidia", false)]
    [InlineData("gpu", "gpu", "amd", false)]
    [InlineData("gpu/1", "gpu/1", "intel", false)]
    [InlineData("gpu", "gpu/amd/0000000000000001/0", "amd", false)]
    [InlineData("gpu/1", "gpu/intel/0000000000000002/0", "intel", false)]
    public async Task DedicatedWinsOnlyForSameVendorAndLogicalKey(string dedicated, string key, string vendor, bool covered)
    {
        LiveControls? controls = null;
        using var rig = new LiveControlRig(configure: c => controls = c);
        var local = new LiveControlledHubClient(controls!, null, [new("NVML", () => [Dedicated(dedicated)])],
            new ReadOnlySources(Gpu: new Graphics(Card(key, vendor))));
        using var client = new UnifiedLiveHubClient(local, false);
        var devices = (await client.PullAsync()).Devices;
        Assert.Equal("NVML", devices[dedicated].Find<Telemetry>()!.Source);
        Assert.Equal(!covered, devices.ContainsKey("telemetry/" + key));
        Assert.Empty(rig.Calls);
    }

    [Theory]
    [InlineData("amd", 0)]
    [InlineData("amd", 1)]
    [InlineData("amd", 2)]
    [InlineData("amd", 3)]
    [InlineData("intel", 0)]
    [InlineData("intel", 1)]
    [InlineData("intel", 2)]
    [InlineData("intel", 3)]
    public async Task TelemetryCannotEnterControlRoutes(string vendor, int operation)
    {
        LiveControls? controls = null;
        using var rig = new LiveControlRig(configure: c => controls = c);
        var key = $"gpu/{vendor}/0000000000000001/0";
        var local = new LiveControlledHubClient(controls!, null, [],
            new ReadOnlySources(Gpu: new Graphics(Card(key, vendor))));
        using var client = new UnifiedLiveHubClient(local, false);
        var id = "telemetry/" + key;
        var device = (await client.PullAsync()).Devices[id];
        Assert.Equal(DeviceCategory.Gpu, device.Category);
        var slot = Assert.Single(device.Capabilities);
        Assert.Equal(CapabilityId.Telemetry, slot.Key);
        Assert.Equal(Access.Read, slot.Value.Access);
        var metric = Assert.Single(Assert.IsType<Telemetry>(slot.Value.Value).Metrics);
        Assert.Equal((39.2m, "%"), (metric.Value, metric.Unit));
        Patch patch = operation switch
        {
            0 => new SetPowerLimit(400),
            1 => new SetDuty(0, 50),
            2 => new SetTemperatureTarget(65),
            _ => new RestoreAuto()
        };
        Assert.Equal(Outcome.Locked, (await client.ExecuteAsync(new Write(id, patch))).Outcome);
        Assert.Empty(client.OwnedDevices);
        Assert.Empty(rig.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task MixedCardsSurviveWithOrWithoutNvml(int count)
    {
        LiveControls? controls = null;
        using var rig = new LiveControlRig(configure: c => controls = c);
        var cards = new Graphics(Card("gpu/amd/0000000000000001/0", "amd"),
            Card("gpu/amd/0000000000000001/1", "amd"), Card("gpu/intel/0000000000000002/0", "intel"));
        Device[] nvml = [Dedicated("gpu"), Dedicated("gpu/1")];
        var local = new LiveControlledHubClient(controls!, null, [new("NVML", () => nvml[..count])],
            new ReadOnlySources(Gpu: cards));
        using var client = new UnifiedLiveHubClient(local, false);
        var devices = (await client.PullAsync()).Devices;
        foreach (var card in cards.Read())
            Assert.Equal(card.VendorKey, devices["telemetry/" + card.Key].VendorKey);
        Assert.Equal(count + 3, devices.Values.Count(d => d.Category == DeviceCategory.Gpu));
        Assert.Empty(rig.Calls);
    }
}
