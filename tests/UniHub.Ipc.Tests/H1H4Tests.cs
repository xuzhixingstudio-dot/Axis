using System.Collections.Immutable;
using UniHub.Daemon;
using UniHub.Host;
using UniHub.Shared;
using UniHub.Adapter.HeadsetHid;

namespace UniHub.Ipc.Tests;

public sealed class H1H4Tests
{
    private static Device Board() => HardwareReads.Device("board", "msi", DeviceCategory.System, "CPU", "board",
        new Slot(new Telemetry("CIM", [new("nvme", "SSD", 49, "°C", 0)]), Access.Read));

    private sealed class Peer : IHubIpcClient, IDisposable
    {
        readonly ThermalRouter router = new();
        public bool Missing;
        public bool SimulateWrites;
        public int Limit = 550;
        readonly Dictionary<(string Device, int Index), FollowTemperature> curves = [];
        public readonly List<ThermalRequest> Received = [];
        public ValueTask<HubSnapshot> PullAsync(CancellationToken cancellationToken = default)
        {
            if (Missing) return new(new HubSnapshot(ImmutableDictionary<string, Device>.Empty, [], [], null, null,
                false, false, []) { Live = new([]) });
            var board = HardwareReads.Device("board", "msi", DeviceCategory.System, "CPU", "board",
                new Slot(new Telemetry("EC", [new("board.chip", "Chip", 0xD592, "", 0),
                    new("fan.1", "CPU", 1240, "RPM", 0), new("pump.1", "Pump", 2320, "RPM", 0),
                    new("voltage.12v", "+12V", 12, "V", 3), new("vrm", "MOS", 38, "°C", 0),
                    new("T_SENSOR", "T_SENSOR", 29, "°C", 1), new("ccd.2", "CCD2", 45, "°C", 1)]), Access.Read));
            var gpu = HardwareReads.Device("gpu", "nvidia", DeviceCategory.Gpu, "GPU", "RTX 5090 D",
                new Slot(new Telemetry("NVML", [new("limitMin", "Min", 400, "W", 0), new("fanCount", "Fans", 3, "", 0),
                    new("limitDefault", "Default", 600, "W", 0), new("limitMax", "Max", 600, "W", 0), new("limit", "Limit", Limit, "W", 0)]), Access.Read));
            var snapshot = router.Describe(new(new[] { board, gpu }.ToImmutableDictionary(d => d.Id),
                [], [], null, null, false, false, []) { Live = new([]) });
            foreach (var ((id, index), f) in curves)
            {
                var device = snapshot.Devices[id];
                var fan = device.Find<FanCurve>()!;
                var updated = fan with { Channels = fan.Channels.SetItem(index, fan.Channels[index] with
                    { FollowsTemperature = true, Source = f.Source, Curve = f.Nodes }) };
                snapshot = snapshot with { Devices = snapshot.Devices.SetItem(id, device with
                    { Capabilities = device.Capabilities.SetItem(fan.Id, new(updated, Access.ReadWrite, Tier: 2)) }) };
            }
            return new(snapshot);
        }

        public async ValueTask<Reply> ExecuteAsync(HubCommand command, CancellationToken cancellationToken = default)
        {
            using var stream = new MemoryStream();
            await Frames.WriteAsync(stream, command, cancellationToken);
            stream.Position = 0;
            var request = Assert.IsType<ThermalRequest>(await Frames.ReadAsync<HubCommand>(stream, cancellationToken));
            if (request.Operation != null)
            {
                Assert.True(ThermalRouter.Valid(request.Operation));
                Received.Add(request);
                if (SimulateWrites)
                {
                    var (id, patch) = request.Operation;
                    if (patch is SetPowerLimit p) Limit = p.Watts;
                    if (patch is FollowTemperature f) curves[(id, f.Index)] = f;
                    if (patch is RestoreAuto { Index: int i }) curves.Remove((id, i));
                }
            }
            return new(Outcome.Applied, await PullAsync(cancellationToken), []);
        }
        public void Dispose() => router.Dispose();
    }

    [Fact]
    public async Task MergeBoardWithoutLosingLocalDriveAndRouteOnlyExplicitThermalWrites()
    {
        using var peer = new Peer();
        using var rig = new LiveControlRig(additional: [Board()]);
        using (var client = new UnifiedLiveHubClient(rig.Client, false, peer))
        {
            var state = await client.PullAsync();
            var metrics = state.Devices["board"].Find<Telemetry>()!.Metrics;
            Assert.Equal(["board.chip", "fan.1", "pump.1", "voltage.12v", "vrm", "T_SENSOR", "cpu.ccd2", "nvme"],
                metrics.Select(m => m.Key));
            Assert.Empty(peer.Received);
            Assert.Equal(3, state.Devices["gpu"].Find<FanCurve>()!.Channels.Length);
            Assert.Equal(40, state.Devices["board"].Find<FanCurve>()!.Channels[1].MinimumDuty);
            Write[] edits = [new("gpu", new SetPowerLimit(500)), new("gpu", new SetDuty(2, 45)),
                new("gpu", new FollowTemperature(1)), new("board", new SetDuty(0, 55)), new("board", new SetDuty(1, 60, true))];
            foreach (var edit in edits) Assert.True((await client.ExecuteAsync(edit)).Success);
            Assert.Equal(edits, peer.Received.Select(r => r.Operation));
            await client.ExecuteAsync(new SetReleased("board", true));
            Assert.Equal(new Write("board", new RestoreAuto()), peer.Received.Last().Operation);
            Assert.Equal(Outcome.Locked, (await client.ExecuteAsync(edits.Last())).Outcome);
        }
        Assert.Equal(new Write("gpu", new RestoreAuto()), peer.Received.Last().Operation);
        Assert.Single(peer.Received.Select(r => r.Owner).Distinct());
        Assert.Empty(rig.Calls);
    }

    [Fact]
    public async Task LostTelemetryReleasesExistingLeaseWithoutReplayingManualDuty()
    {
        using var peer = new Peer();
        using var rig = new LiveControlRig(additional: [Board()]);
        using var client = new UnifiedLiveHubClient(rig.Client, false, peer);
        await client.PullAsync();
        Assert.True((await client.ExecuteAsync(new Write("gpu", new SetDuty(0, 45)))).Success);
        peer.Missing = true;
        var state = await client.PullAsync();
        Assert.Null(state.Devices["gpu"].Find<FanCurve>());
        Assert.Equal(new Write("gpu", new RestoreAuto()), peer.Received.Last().Operation);
        Assert.Equal(2, peer.Received.Count);
    }

    [Fact]
    public async Task ReadOnlyDoesNotAcquireOrRestore()
    {
        using var peer = new Peer();
        using var rig = new LiveControlRig(additional: [Board()]);
        using var client = new UnifiedLiveHubClient(rig.Client, true, peer);
        var state = await client.PullAsync();
        Assert.Equal(Access.Read, state.Devices["board"].Capabilities[CapabilityId.FanCurve].Access);
        Assert.False((await client.ExecuteAsync(new Write("gpu", new RestoreAuto()))).Success);
        Assert.Empty(peer.Received);
    }

    [Theory]
    [InlineData("board", 1, 39, true)]
    [InlineData("board", 1, 40, false)]
    [InlineData("board", 2, 65, true)]
    [InlineData("gpu", 0, 29, false)]
    [InlineData("gpu", 2, 101, false)]
    [InlineData("gpu", 8, 55, false)]
    public async Task DaemonRejectsUnapprovedPwmBeforeIo(string id, int channel, int duty, bool approve)
    {
        using var hub = new TelemetryHub(new LiveReadOnlyHubClient());
        var reply = await hub.ExecuteAsync(new ThermalRequest(Guid.NewGuid(), new(id, new SetDuty(channel, duty, approve))));
        Assert.Equal(Outcome.Invalid, reply.Outcome);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(399, true)]
    [InlineData(400, true)]
    [InlineData(600, true)]
    [InlineData(601, false)]
    public void PowerFence(int watts, bool allowed) =>
        Assert.Equal(allowed, ThermalRouter.Valid(new("gpu", new SetPowerLimit(watts))));

    [Fact]
    public void HeadsetRadioGatesPrivateControlsButKeepsTheReceiver()
    {
        Device Project(bool linked) => HardwareReads.HeadsetDevice(true,
            new H9Status(linked, new(62, false), new(AncMode.Ambient), 4, 35) { AutoPowerOffMinutes = 15 },
            Access.ReadWrite, Access.ReadWrite, Health.Healthy, Access.ReadWrite, Access.ReadWrite);
        var off = Project(false);
        Assert.True(off.Connected);
        Assert.False(off.HeadsetConnected);
        Assert.True(Project(true).HeadsetConnected);
        Assert.Null(HardwareReads.HeadsetDevice(true, null, Access.Read, Access.Read, Health.Healthy).HeadsetConnected);
        Assert.Contains("未连接", off.Label);
        Assert.Empty(off.Capabilities);
        var on = Project(true);
        Assert.Equal(62, on.Find<Battery>()!.Percent);
        Assert.Equal(4, on.Find<Sidetone>()!.Level);
        Assert.Equal(35, on.Find<AudioBalance>()!.GameChat);
        Assert.Equal(15, on.Find<AutoPowerOff>()!.Minutes);
        Assert.Equal(Access.ReadWrite, on.Capabilities[CapabilityId.AudioBalance].Access);
        Assert.Equal(Access.ReadWrite, on.Capabilities[CapabilityId.PowerManagement].Access);
        Assert.Equal(Access.ReadWrite, on.Capabilities[CapabilityId.Anc].Access);
    }

    [Fact]
    public async Task LastFanReturnEndsOwnershipUnlessIndependentPowerLimitRemains()
    {
        foreach (bool power in new[] { false, true })
        {
            using var peer = new Peer();
            using var rig = new LiveControlRig(additional: [Board()]);
            using (var client = new UnifiedLiveHubClient(rig.Client, false, peer))
            {
                Assert.True((await client.PullAsync()).Live!.DaemonConnected);
                if (power) Assert.True((await client.ExecuteAsync(new Write("gpu", new SetPowerLimit(500)))).Success);
                Assert.True((await client.ExecuteAsync(new Write("gpu", new SetDuty(0, 45)))).Success);
                Assert.True((await client.ExecuteAsync(new Write("gpu", new RestoreAuto(0)))).Success);
            }
            Assert.Equal(power, peer.Received.Last().Operation?.Change is RestoreAuto { Index: null });
        }
    }

    [Fact]
    public async Task ManualRecheckClearsOnlyVerifiedVcpWithoutRepeatingTheWrite()
    {
        using var rig = new LiveControlRig { VcpOffset = 1 };
        using var client = new UnifiedLiveHubClient(rig.Client, false);
        await client.PullAsync();
        var write = new Write("display/oled", new SetVcp(16, 41));
        Assert.Equal(Outcome.ReadbackMismatch, (await client.ExecuteAsync(write)).Outcome);
        int calls = rig.Calls.Count;
        rig.VcpOffset = 0;
        var retry = await client.ExecuteAsync(new RetryRead(write.DeviceId, CapabilityId.DisplayDdc, 16));
        Assert.True(retry.Success);
        Assert.Equal(calls, rig.Calls.Count);
        Assert.True((await client.ExecuteAsync(write)).Success);
    }

    [Theory]
    [InlineData("CPU Tctl", "cpu.tctl")]
    [InlineData("GPU", "core")]
    [InlineData("VRM MOS", "vrm")]
    [InlineData("PCH", "pch")]
    public void CurveSourceRequiresFreshTelemetryAndProtectedDuty(string source, string key)
    {
        var follow = new FollowTemperature(3, source) { Points = [new(25, 30), new(45, 50), new(60, 75), new(80, 100)] };
        Assert.True(ThermalRouter.Valid(new("board", follow)));
        Assert.False(ThermalRouter.Valid(new("board", follow with { Index = 1, PumpConfirmed = true })));
        Assert.False(ThermalRouter.Valid(new("board", follow with { Source = "unknown" })));
        Assert.False(ThermalRouter.Valid(new("board", follow with { Points = [new(25, 30), new(25, 70), new(75, 100)] })));
        var pump = follow with { Index = 1, Points = [new(35, 40), new(50, 70), new(80, 100)] };
        Assert.False(ThermalRouter.Valid(new("board", pump)));
        Assert.True(ThermalRouter.Valid(new("board", pump with { PumpConfirmed = true })));
        HubSnapshot Sample(long time)
        {
            string id = source == "GPU" ? "gpu" : "board";
            var d = HardwareReads.Device(id, "test", DeviceCategory.System, "", "",
                new Slot(new Telemetry("test", [new(key, key, 54, "°C", 1)], time), Access.Read));
            return new(ImmutableDictionary<string, Device>.Empty.Add(id, d), [], [], null, null, false, false, []);
        }
        long now = TimeProvider.System.GetTimestamp();
        Assert.Equal(54u, ThermalRouter.Temperature(Sample(now), source)?.Degrees);
        Assert.Null(ThermalRouter.Temperature(Sample(now - 3 * TimeProvider.System.TimestampFrequency), source));
    }

    [Fact]
    public async Task ThermalRepliesCarryVerifiedPolicyAndPowerBeforeNextPoll()
    {
        using var peer = new Peer { SimulateWrites = true };
        using var rig = new LiveControlRig(additional: [Board()]);
        using var client = new UnifiedLiveHubClient(rig.Client, false, peer);
        await client.PullAsync();
        var power = await client.ExecuteAsync(new Write("gpu", new SetPowerLimit(500)));
        Assert.Equal(500, power.State.Devices["gpu"].Find<GpuPowerLimit>()!.Watts);
        var curve = await client.ExecuteAsync(new Write("board", new FollowTemperature(0, "CPU Tctl")));
        Assert.True(curve.State.Devices["board"].Find<FanCurve>()!.Channels[0].FollowsTemperature);
        var restored = await client.ExecuteAsync(new Write("board", new RestoreAuto(0)));
        Assert.False(restored.State.Devices["board"].Find<FanCurve>()!.Channels[0].FollowsTemperature);
        Assert.Equal(500, restored.State.Devices["gpu"].Find<GpuPowerLimit>()!.Watts);
    }

    [Theory]
    [InlineData("performance", 600)]
    [InlineData("balanced", 600)]
    [InlineData("quiet", 450)]
    public async Task ScenarioUsesValidatedThermalPipeAndNeverAcquiresPump(string scenario, int watts)
    {
        using var peer = new Peer();
        using var rig = new LiveControlRig(additional: [Board()]);
        using var client = new UnifiedLiveHubClient(rig.Client, false, peer);
        peer.SimulateWrites = true;
        // Cold inventory can publish before DDC has supplied writable brightness.
        // Wait for the scene to exist, then apply exactly once (never retry a write).
        using var ready = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!(await client.PullAsync(ready.Token)).Scenes.Any(s => s.Id == scenario))
            await Task.Delay(20, ready.Token);
        var applied = await client.ExecuteAsync(new ApplyScene(scenario));
        Assert.True(applied.Success, $"{scenario}: {applied.Outcome}, unavailable: {string.Join(", ", applied.State.Live!.Unavailable)}");
        Assert.Contains(peer.Received, r => r.Operation?.Change is SetPowerLimit p && p.Watts == watts);
        Assert.DoesNotContain(peer.Received, r => r.Operation is { DeviceId: "board", Change: FollowTemperature { Index: 1 } });
        if (scenario == "performance") Assert.Equal(4, peer.Received.Count(r => r.Operation?.Change is FollowTemperature));
        if (scenario == "quiet") Assert.Equal(25, rig.Values[16]);
        Assert.True((await client.ExecuteAsync(new RevertScene())).Success);
        Assert.Equal(550, peer.Limit);
        Assert.Equal(50, rig.Values[16]);
        if (scenario == "performance") Assert.Equal(4, peer.Received.Count(r => r.Operation?.Change is RestoreAuto));
    }
}
