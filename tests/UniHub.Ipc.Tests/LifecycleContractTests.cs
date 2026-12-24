using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using UniHub.Shared;

namespace UniHub.Ipc.Tests;

public sealed class LifecycleContractTests
{
    private static readonly Device Empty = new("device", "vendor", DeviceCategory.Pointer, "label", "model",
        ImmutableDictionary<CapabilityId, Slot>.Empty);

    private static async Task<T> RoundTrip<T>(T value)
    {
        using var stream = new MemoryStream();
        await Frames.WriteAsync(stream, value);
        stream.Position = 0;
        return await Frames.ReadAsync<T>(stream);
    }

    [Theory]
    [InlineData(AppRunMode.LiveControl)]
    [InlineData(AppRunMode.LiveReadOnly)]
    [InlineData(AppRunMode.Mock)]
    public async Task ModesRoundTrip(AppRunMode mode) => Assert.Equal(mode, await RoundTrip(mode));

    [Fact]
    public async Task FailureAndStepDetailsSurviveStrictFrame()
    {
        var result = new SafeLeaveResult(false, "归还未确认", [new("gpu", false, "readback")]);
        var restored = await RoundTrip(result);
        Assert.False(restored.Allowed);
        Assert.False(restored.CanForceIgnore);
        Assert.Equal(result.BlockedReason, restored.BlockedReason);
        Assert.Equal(result.Steps.Single(), restored.Steps.Single());
    }

    [Fact]
    public async Task OwnershipAndProtocolSummaryCoexist()
    {
        var state = new LiveStatus([])
        {
            Ownership = new(false, true, false, false, "其他会话"),
            Protocols = new([], [], 1, 2, 3, false)
        };
        var restored = await RoundTrip(state);
        Assert.Equal(state.Ownership, restored.Ownership);
        Assert.Equal(2, restored.Protocols!.Family);
        Assert.DoesNotContain("Ownership", JsonSerializer.Serialize(new LiveStatus([])));
    }

    [Fact]
    public async Task OldDeviceNeedsNoNewFieldsAndUnchangedFramesOmitThem()
    {
        const string json = """{"Id":"device","VendorKey":"vendor","Category":0,"Label":"label","Model":"model","Capabilities":{}}""";
        using var stream = new MemoryStream();
        await stream.WriteAsync(BitConverter.GetBytes(Encoding.UTF8.GetByteCount(json)));
        await stream.WriteAsync(Encoding.UTF8.GetBytes(json));
        stream.Position = 0;
        var old = await Frames.ReadAsync<Device>(stream);
        Assert.Null(old.FriendlyName);
        Assert.Null(old.PhysicalGroupKey);
        using var output = new MemoryStream();
        await Frames.WriteAsync(output, old);
        foreach (var name in new[] { "FriendlyName", "PhysicalGroupKey", "CanControlNow", "CanReadNow" })
        {
            Assert.DoesNotContain(name, Encoding.UTF8.GetString(output.ToArray()));
            Assert.DoesNotContain(name, JsonSerializer.Serialize(old));
        }
    }

    [Fact]
    public async Task IdentificationAloneDoesNotClaimLiveAccess()
    {
        var device = Empty with
        {
            FriendlyName = "桌面鼠标", PhysicalGroupKey = "receiver-1",
            Capabilities = Empty.Capabilities.Add(CapabilityId.HidSummary, new(new HidSummary([]), Access.Read))
        };
        var restored = await RoundTrip(device);
        Assert.Equal(device.FriendlyName, restored.FriendlyName);
        Assert.Equal(device.PhysicalGroupKey, restored.PhysicalGroupKey);
        Assert.False(restored.CanControlNow);
        Assert.False(restored.CanReadNow);
    }

    [Theory]
    [InlineData(HandleState.Acquired, true, Access.Read, Health.Healthy, true, false)]
    [InlineData(HandleState.Acquired, true, Access.ReadWrite, Health.Healthy, true, true)]
    [InlineData(HandleState.Released, true, Access.ReadWrite, Health.Healthy, false, false)]
    [InlineData(HandleState.Maintenance, true, Access.ReadWrite, Health.Healthy, false, false)]
    [InlineData(HandleState.Acquired, true, Access.ReadWrite, Health.Degraded, false, false)]
    [InlineData(HandleState.Acquired, false, Access.ReadWrite, Health.Healthy, false, false)]
    public async Task AvailabilityFollowsCurrentProjection(HandleState handle, bool connected, Access access,
        Health health, bool readable, bool writable)
    {
        var value = new AudioBalance(50, 10);
        var device = await RoundTrip(Empty with
        {
            Connected = connected, Handle = handle, Capabilities = Empty.Capabilities.Add(value.Id, new(value, access, health))
        });
        Assert.Equal(readable, device.CanReadNow);
        Assert.Equal(writable, device.CanControlNow);
        Assert.False((device with { HeadsetConnected = false }).CanControlNow);
    }
}
