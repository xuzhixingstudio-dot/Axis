using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using UniHub.Shared;
using UniHub.Transport;

namespace UniHub.Ipc.Tests;

public sealed class LocalContractTests
{
    private static readonly string Key = Guid.NewGuid().ToString("N");
    private static readonly PrepareHardwareReport Request = new([Key], "local model");

    [Fact]
    public void DevicePathCannotBeUsedAsSessionKey()
    {
        Assert.Throws<ArgumentException>(() => new UnmatchedDevice(@"\\?\HID#sample", "sample", "usb", 1, null));
    }

    [Fact]
    public Task NamedPipeRejectsLocalCommandBeforeConnectionAndDuringFrameDecode() => RejectLocal(Request);

    private const ExperimentalOperation Dpi = ExperimentalOperation.LogitechDpi;

    [Fact] public Task RejectIgnore() => RejectLocal(new IgnoreUnmatchedDevices([Key]));
    [Fact] public Task RejectRestore() => RejectLocal(new RestoreIgnoredDevices(["ABCD:1234"]));
    [Fact] public Task RejectGrant() => RejectLocal(new GrantExperimentalConsent(Key, new(1, 2, "test", "1", "1"), [Dpi]));
    [Fact] public Task RejectRevoke() => RejectLocal(new RevokeExperimentalConsent(Key));
    [Fact] public Task RejectConfirm() => RejectLocal(new ConfirmExperimentalChange(Key, Dpi, DateTimeOffset.UnixEpoch));
    [Fact] public Task RejectRevert() => RejectLocal(new RevertExperimentalChange(Key, Dpi, DateTimeOffset.UnixEpoch));
    [Fact] public Task RejectRecover() => RejectLocal(new RecoverExperimentalChange(Key, Dpi));
    [Fact] public Task RejectDismiss() => RejectLocal(new DismissExperimentalRecovery(Key, Dpi));

    private static async Task RejectLocal<T>(T command) where T : HubCommand
    {
        await Assert.ThrowsAsync<NotSupportedException>(() => new NamedPipeHubClient().ExecuteAsync(command).AsTask());
        using var stream = new MemoryStream();
        var token = Guid.NewGuid();
        var request = new UiRequest(token, command);
        Assert.True(NamedPipeHubServer.Accepts(new(token, null), token));
        Assert.False(NamedPipeHubServer.Accepts(request, token));
        await Assert.ThrowsAsync<NotSupportedException>(() => Frames.WriteAsync(stream, request).AsTask());
        await Assert.ThrowsAsync<NotSupportedException>(() => Frames.WriteAsync(stream, command).AsTask());
        Assert.Equal(0, stream.Length);
        var wire = new Dictionary<string, object> { ["$type"] = typeof(T).Name };
        foreach (var field in JsonSerializer.SerializeToElement(command).EnumerateObject())
            wire.Add(field.Name, field.Value);
        var body = JsonSerializer.SerializeToUtf8Bytes(new { Token = token, Command = wire });
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, body.Length);
        stream.Write(header);
        stream.Write(body);
        stream.Position = 0;
        await Assert.ThrowsAsync<JsonException>(() => Frames.ReadAsync<UiRequest>(stream).AsTask());
        stream.Position = 0;
        await Assert.ThrowsAsync<NotSupportedException>(() => Frames.ReadAsync<T>(stream).AsTask());
    }

    [Fact]
    public async Task IgnoredDeviceCannotBeFramedEvenDirectly()
    {
        using var stream = new MemoryStream();
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            Frames.WriteAsync(stream, new IgnoredDevice("ABCD:1234", "Private")).AsTask());
        Assert.Equal(0, stream.Length);
        stream.Write([2, 0, 0, 0, (byte)'{', (byte)'}']);
        stream.Position = 0;
        await Assert.ThrowsAsync<NotSupportedException>(() => Frames.ReadAsync<IgnoredDevice>(stream).AsTask());
    }

    [Fact]
    public async Task LocalFieldsAreOmittedInBothDirectionsOfTheLegacyReply()
    {
        var state = await new LiveReadOnlyHubClient().PullAsync();
        var live = new LiveStatus([])
        {
            ServiceState = DaemonServiceState.NotInstalled,
            Protocols = new([], [], 0, 0, 1, false)
            {
                Unmatched = [new(Key, "local model", "usb", 1, null)],
                Ignored = [new("ABCD:1234", "Private")], IgnoreListUnavailable = true
            }
        };
        var reply = new Reply(Outcome.Applied, state with { Live = live }, [])
        {
            AddedIgnoredIds = ["ABCD:1234"],
            Report = new("private draft", "https://example.org/new", 1)
        };
        using var stream = new MemoryStream();
        await Frames.WriteAsync(stream, reply);
        var json = Encoding.UTF8.GetString(stream.ToArray());
        foreach (var value in new[] { "Unmatched", "Ignored", "IgnoreListUnavailable", "Private", "ABCD:1234", Key, "local model", "Report", "private draft", "ServiceState" })
            Assert.DoesNotContain(value, json);
        stream.Position = 0;
        var actual = await Frames.ReadAsync<Reply>(stream);
        Assert.Null(actual.Report);
        Assert.True(actual.AddedIgnoredIds.IsDefault);
        Assert.True(actual.State.Live!.Protocols!.Ignored.IsDefault);
        Assert.False(actual.State.Live.Protocols.IgnoreListUnavailable);
        Assert.True(actual.State.Live!.Protocols!.Unmatched.IsDefault);
        Assert.Equal(DaemonServiceState.Unknown, actual.State.Live.ServiceState);
        Assert.Equal(1, actual.State.Live.Protocols.Unknown);
    }

    private sealed class Diagnostics : IProtocolDiagnostics
    {
        public ProtocolOverview Inspect(HubSnapshot snapshot, bool reload) => new([], [], 0, 0, 1, false);
        public string Export() => throw new InvalidOperationException("Unexpected export");
        public HardwareReportDraft? Prepare(PrepareHardwareReport request) =>
            request == Request ? new("{}", "https://example.org/new", 1) : null;
    }

    [Fact]
    public async Task DraftStaysInTheInteractiveClientAndDoesNotTriggerAnExport()
    {
        using var rig = new LiveControlRig();
        using var client = new UnifiedLiveHubClient(rig.Client, true, protocols: new Diagnostics());
        var result = await client.ExecuteAsync(Request);
        Assert.True(result.Success);
        Assert.Equal(new HardwareReportDraft("{}", "https://example.org/new", 1), result.Report);
        Assert.Empty(rig.Calls);
    }

    [Fact]
    public async Task AbsentServicesHaveNoSideEffects()
    {
        using var rig = new LiveControlRig();
        using var client = new UnifiedLiveHubClient(rig.Client, false);
        var state = await client.PullAsync();
        Assert.Empty(new ReadOnlySources().Probes());
        Assert.Equal(DaemonServiceState.Unknown, state.Live!.ServiceState);
        var reply = await client.ExecuteAsync(Request);
        Assert.Equal(Outcome.PolicyDisabled, reply.Outcome);
        Assert.Null(reply.Report);
        Assert.Same(state, reply.State);
        Assert.Empty(rig.Calls);
    }

    private sealed class Graphics : IReadOnlyGpuSource
    {
        public ImmutableArray<GpuTelemetrySnapshot> Read() =>
        [
            new("gpu", "nvidia", "primary", new("fallback", [])),
            new("gpu/1", "nvidia", "secondary", new("fallback", [])),
            new("integrated", "amd", "integrated", new("generic", []))
        ];
    }

    private sealed class Peripherals : IReadOnlyPeripheralSource
    {
        public ImmutableArray<Device> Read()
        {
            var slots = ImmutableDictionary<CapabilityId, Slot>.Empty;
            var battery = new Battery(60, false);
            return [
                new("board", "test", DeviceCategory.Pointer, "mouse", "test", slots.Add(battery.Id, new(battery, Access.Read))),
                new("bad", "test", DeviceCategory.Keyboard, "keys", "test", slots.Add(battery.Id, new(battery, Access.ReadWrite)))
            ];
        }
    }

    [Fact]
    public async Task SupplementsPreserveDedicatedGraphicsAndCannotBecomeControlTargets()
    {
        LiveControls? controls = null;
        using var rig = new LiveControlRig(configure: c => controls = c);
        var primary = new Device("gpu", "nvidia", DeviceCategory.Gpu, "NVML", "primary",
            ImmutableDictionary<CapabilityId, Slot>.Empty.Add(CapabilityId.Telemetry, new(new Telemetry("NVML", []), Access.Read)));
        var local = new LiveControlledHubClient(controls!, null, [new("dedicated", () => [primary])],
            new ReadOnlySources(new Peripherals(), new Graphics()));
        using var client = new UnifiedLiveHubClient(local, false);
        var state = await client.PullAsync();
        Assert.Equal("NVML", state.Devices["gpu"].Find<Telemetry>()!.Source);
        Assert.DoesNotContain("telemetry/gpu", state.Devices.Keys);
        Assert.DoesNotContain("peripheral/bad", state.Devices.Keys);
        Assert.DoesNotContain("board", state.Devices.Keys);
        Assert.Equal(60, state.Devices["peripheral/board"].Find<Battery>()!.Percent);
        foreach (var id in new[] { "telemetry/gpu/1", "telemetry/integrated" })
        {
            var slot = Assert.Single(state.Devices[id].Capabilities).Value;
            Assert.IsType<Telemetry>(slot.Value);
            Assert.Equal(Access.Read, slot.Access);
            Assert.Equal(Outcome.Locked, (await client.ExecuteAsync(new Write(id, new SetPowerLimit(400)))).Outcome);
            Assert.Equal(Outcome.Locked, (await client.ExecuteAsync(new Write(id, new RestoreAuto()))).Outcome);
        }
        Assert.Empty(client.OwnedDevices);
        Assert.Empty(rig.Calls);
    }
}
