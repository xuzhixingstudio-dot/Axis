using System.Collections.Immutable;
using UniHub.Core;
using UniHub.Shared;

namespace UniHub.Ipc.Tests;

public sealed class UnifiedLiveTests
{
    private sealed class DisconnectedPeer : IHubIpcClient
    {
        public ValueTask<HubSnapshot> PullAsync(CancellationToken cancellationToken = default)
            => ValueTask.FromException<HubSnapshot>(new InvalidOperationException("The pipe has been disconnected."));
        public ValueTask<Reply> ExecuteAsync(HubCommand command, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    [Fact]
    public async Task PipeDisconnectDuringAclCheckKeepsLocalSnapshotAndNeverInventsCpu()
    {
        using var rig = new LiveControlRig(additional: [Board(new Metric("nvme", "SSD", 48, "°C", 0))]);
        using var client = new UnifiedLiveHubClient(rig.Client, false, new DaemonViewClient(new DisconnectedPeer()));
        var first = await client.PullAsync();
        Assert.Equal("未连 Daemon", first.Devices["board"].Find<Telemetry>()!.Source);
        var second = await client.PullAsync();
        Assert.Equal("nvme", Assert.Single(second.Devices["board"].Find<Telemetry>()!.Metrics).Key);
        Assert.Empty(rig.Calls);
    }

    private static Device Board(params Metric[] metrics) => new("board", "msi", DeviceCategory.System,
        "CPU", "Board", ImmutableDictionary<CapabilityId, Slot>.Empty.Add(CapabilityId.Telemetry,
            new(new Telemetry("CIM", [.. metrics]), Access.Read)));

    [Fact]
    public async Task OnlyDaemonCpuIsCombinedWithLocalNvmeAndWindowsPower()
    {
        using var rig = new LiveControlRig(additional: [Board(new Metric("nvme", "SSD", 50, "°C", 0))]);
        bool online = true;
        var source = new LiveReadOnlyHubClient(new LiveSource("pipe", () => online ?
            [Board(new("tctl", "Tctl", 60, "°C", 1), new("package", "Power", 80, "W", 1),
                new("nvme", "SSD", 99, "°C", 0))] : []));
        using var client = new UnifiedLiveHubClient(rig.Client, false, source);
        var state = await client.PullAsync();
        Assert.DoesNotContain("network", state.Devices.Keys);
        var board = state.Devices["board"];
        Assert.NotNull(board.Find<PowerPlan>());
        Assert.Equal(new decimal[] { 60, 80, 50 }, board.Find<Telemetry>()!.Metrics.Select(m => m.Value));
        Assert.Empty(state.Devices["pointer"].Capabilities);
        online = false;
        Assert.Single((await client.PullAsync()).Devices["board"].Find<Telemetry>()!.Metrics);
        await client.ExecuteAsync(new SetMaintenance(true, "msi"));
        Assert.Equal(Outcome.Locked, (await client.ExecuteAsync(new Write("board", new SetPowerPlan(Plan.Saver, false)))).Outcome);
        Assert.Empty(rig.Calls);
    }

    [Fact]
    public async Task ReadOnlyBlocksEveryWriteAndScene()
    {
        using var rig = new LiveControlRig();
        using var client = new UnifiedLiveHubClient(rig.Client, true);
        var state = await client.PullAsync();
        Assert.Empty(state.Scenes);
        Assert.All(state.Devices.Values.SelectMany(d => d.Capabilities.Values), s => Assert.Equal(Access.Read, s.Access));
        Assert.All(state.Devices["display/oled"].Find<DisplayDdc>()!.Items.Values, v => Assert.Equal(Access.Read, v.Access));
        HubCommand[] commands = [new ApplyScene("night"), new Write("display/oled", new SetVcp(16, 10)),
            new Write("audio", new PatchEndpoint("speaker", 1)), new Write("display", new SetHdr("oled", true))];
        foreach (var cmd in commands) Assert.Equal(Outcome.Locked, (await client.ExecuteAsync(cmd)).Outcome);
        Assert.Empty(rig.Calls);
    }

    [Fact]
    public async Task SceneRevertsOnlyOwnedValuesAndRespectsMaintenance()
    {
        using var rig = new LiveControlRig();
        using var client = new UnifiedLiveHubClient(rig.Client, false);
        await client.PullAsync();
        Assert.True((await client.ExecuteAsync(new ApplyScene("night"))).Success);
        Assert.Equal(25, rig.Values[16]);
        Assert.True((await client.ExecuteAsync(new RevertScene())).Success);
        Assert.Equal(50, rig.Values[16]);
        await client.ExecuteAsync(new ApplyScene("day"));
        rig.Values[16] = 43;
        Assert.Single((await client.ExecuteAsync(new RevertScene())).Skipped);
        Assert.Equal(43, rig.Values[16]);
        await client.ExecuteAsync(new ApplyScene("night"));
        await client.ExecuteAsync(new SetMaintenance(true, "sony"));
        Assert.Single((await client.ExecuteAsync(new RevertScene())).Skipped);
        Assert.Equal(25, rig.Values[16]);
    }

    [Fact]
    public async Task CinemaTimeoutRestoresAndClearsTheScene()
    {
        using var rig = new LiveControlRig();
        using var client = new UnifiedLiveHubClient(rig.Client, false);
        var original = rig.Current;
        var reply = await client.ExecuteAsync(new ApplyScene("cinema"));
        Assert.True(reply.Success);
        Assert.NotNull(reply.State.DisplayConfirmationDeadline);
        rig.Clock.Advance(TimeSpan.FromSeconds(15));
        Assert.Null((await client.PullAsync()).ActiveScene);
        Assert.Equal(original, rig.Current);
    }

    [Fact]
    public async Task CaptureEndpointUsesSharedHeadsetAndAudioLocks()
    {
        var headset = new Device("headset", "sony", DeviceCategory.Audio, "HID", "Headset",
            ImmutableDictionary<CapabilityId, Slot>.Empty);
        using var rig = new LiveControlRig(sessionMode: true, additional: [headset]);
        rig.Port = rig.Port with { Label = "INZONE H9 II - Chat", Flow = Adapter.WindowsAudio.Flow.Capture };
        using var client = new UnifiedLiveHubClient(rig.Client, false);
        var snapshot = await client.PullAsync();
        var mic = Assert.Single(snapshot.Devices["audio"].Find<AudioRouting>()!.Endpoints.Values);
        Assert.Equal(headset.Id, mic.LinkedDevice);
        Assert.True(mic.Capture);
        var change = new Write("audio", new PatchEndpoint(mic.Id, Muted: true));
        await client.ExecuteAsync(new SetMaintenance(true, "sony"));
        Assert.Equal(Outcome.Locked, (await client.ExecuteAsync(change)).Outcome);
        await client.ExecuteAsync(new SetMaintenance(false, "sony"));
        await client.ExecuteAsync(new SetReleased("headset", true));
        Assert.Equal(Outcome.Locked, (await client.ExecuteAsync(change)).Outcome);
        Assert.Empty(rig.Calls);
        await client.ExecuteAsync(new SetReleased("headset", false));
        Assert.True((await client.ExecuteAsync(change)).Success);
        Assert.True(rig.Port.Muted);
    }

    [Fact]
    public async Task ManualEditSurvivesSceneExitAndUnapprovedVcpRemainsReadOnly()
    {
        using var rig = new LiveControlRig();
        using var client = new UnifiedLiveHubClient(rig.Client, false);
        await client.ExecuteAsync(new ApplyScene("night"));
        Assert.True((await client.ExecuteAsync(new Write("display/oled", new SetVcp(16, 44)))).Success);
        Assert.True((await client.ExecuteAsync(new RevertScene())).Success);
        Assert.Equal(44, rig.Values[16]);
        Assert.True((await client.ExecuteAsync(new Write("display/oled", new SetVcp(98, 10)))).Success);
        Assert.Equal(10, rig.Values[98]);
        Assert.Equal(Outcome.Locked, (await client.ExecuteAsync(new Write("display/oled", new SetVcp(214, 4)))).Outcome);
        Assert.Equal(1, rig.Values[214]);
    }

    [Fact]
    public async Task FailedSceneReadbackStaysLockedAfterRestart()
    {
        var folder = Directory.CreateTempSubdirectory("unified-");
        try
        {
            var store = new StatePersistence(folder.FullName);
            using (var rig = new LiveControlRig(persistence: store) { VcpOffset = 2 })
            using (var client = new UnifiedLiveHubClient(rig.Client, false))
                Assert.Equal(Outcome.ReadbackMismatch, (await client.ExecuteAsync(new ApplyScene("night"))).Outcome);
            using var next = new LiveControlRig(persistence: store);
            using var session = new UnifiedLiveHubClient(next.Client, false);
            Assert.Equal(Outcome.Locked, (await session.ExecuteAsync(new ApplyScene("night"))).Outcome);
            Assert.Empty(next.Calls);
        }
        finally { folder.Delete(true); }
    }
}
