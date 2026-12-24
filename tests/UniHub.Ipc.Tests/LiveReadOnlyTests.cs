using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.Ipc.Tests;

public sealed class LiveReadOnlyTests
{
    private static Device Sample(Capability value, Access access = Access.Read) =>
        new("screen", "test", DeviceCategory.Display, "test", "screen",
            ImmutableDictionary<CapabilityId, Slot>.Empty.Add(value.Id, new(value, access)));

    private static Device Monitor(Access itemAccess = Access.Read) =>
        Sample(new DisplayDdc(ImmutableDictionary<byte, Vcp>.Empty.Add(16,
            new Vcp(16, "Brightness", 75, new(0, 100, 1), itemAccess))));

    [Fact]
    public async Task AllCommandsAreLockedWithoutCallingTheProbeAgain()
    {
        int reads = 0;
        var client = new LiveReadOnlyHubClient(new LiveSource("monitor", () => { reads++; return [Monitor()]; }));
        var snapshot = await client.PullAsync();
        Assert.NotNull(snapshot.Live);
        Assert.False(snapshot.ThermalWatchdogActive);
        Assert.Empty(snapshot.Scenes);
        HubCommand[] commands = [
            new Write("screen", new SetVcp(16, 0)), new Write("audio", new PatchEndpoint("a", 0, true, true, true)),
            new Write("power", new SetPowerPlan(Plan.Performance, false)), new SetMaintenance(true),
            new SetReleased("screen", true), new SetCompetitive(true), new SetPolicyConfig(true),
            new ApplyScene("demo"), new RevertScene(), new RestoreBaseline(), new ResolveDisplay(true)
        ];
        foreach (var command in commands)
        {
            var reply = await client.ExecuteAsync(command);
            Assert.Equal(Outcome.Locked, reply.Outcome);
            Assert.Same(snapshot, reply.State);
            if (command is Write) Assert.Same(command, Assert.Single(reply.Skipped));
        }
        Assert.Equal(75, snapshot.Devices["screen"].Find<DisplayDdc>()!.Items[16].Value);
        Assert.Equal(1, reads);
    }

    [Fact]
    public async Task MissingSourcesNeverFallBackToSandbox()
    {
        var client = new LiveReadOnlyHubClient();
        var snapshot = await client.PullAsync();
        Assert.NotNull(snapshot.Live);
        Assert.Empty(snapshot.Devices);
        Assert.Equal(Outcome.Locked, (await client.ExecuteAsync(new RestoreBaseline())).Outcome);
    }

    [Fact]
    public async Task InvalidAndFailedSourcesAreIsolatedAndCanRecover()
    {
        bool failed = true;
        var client = new LiveReadOnlyHubClient(
            new("ddc", () => [Monitor(Access.ReadWrite)]),
            new("slot", () => [Sample(new Telemetry("gpu", []), Access.ReadWrite)]),
            new("policy", () => [Sample(new AudioRouting(ImmutableDictionary<string, Endpoint>.Empty, "", true))]),
            new("audio", () => failed ? throw new IOException() : [Monitor() with { Id = "recovered" }]),
            new("healthy", () => [Monitor()]));
        var first = await client.PullAsync();
        Assert.Equal<string>(["ddc", "slot", "policy", "audio"], first.Live!.Unavailable);
        Assert.Single(first.Devices);
        failed = false;
        Assert.Contains("recovered", (await client.PullAsync()).Devices.Keys);
    }

    [Fact]
    public async Task SlowInventoryIsCachedWhileFastReadingsRefresh()
    {
        int slow = 0, fast = 0;
        var client = new LiveReadOnlyHubClient(
            new("inventory", () => { slow++; return [Monitor()]; }, TimeSpan.FromMinutes(1)),
            new("gpu", () => [Sample(new Telemetry("gpu", [], ++fast)) with { Id = "gpu" }]));
        await client.PullAsync();
        var latest = await client.PullAsync();
        Assert.Equal(1, slow);
        Assert.Equal(2, latest.Devices["gpu"].Find<Telemetry>()!.Samples);
    }
}
