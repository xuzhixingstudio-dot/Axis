using UniHub.Core;
using UniHub.Shared;

namespace UniHub.Ipc.Tests;

public sealed class LivePersistenceTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("UniHub-Locks-");
    private StatePersistence Store => new(directory.FullName);
    private string FilePath => Path.Combine(directory.FullName, "state.json");
    public void Dispose() => directory.Delete(true);

    [Fact]
    public async Task FaultsSurviveRestartWithoutLockingOtherVcpCodes()
    {
        const string monitor = "display/oled";
        using (var first = new LiveControlRig(persistence: Store) { VcpOffset = 1, IgnoreAudio = true })
        {
            await first.Pull();
            Assert.False(File.Exists(FilePath));
            Assert.Equal(Outcome.ReadbackMismatch, (await first.Put(monitor, new SetVcp(16, 51))).Outcome);
            Assert.Single(Store.Load().State.DegradedVcps);
            Assert.True(Store.TrySavePosition(new(12, 34)));
            Assert.Equal(Outcome.ReadbackMismatch, (await first.Put("audio", new PatchEndpoint("speaker", 20))).Outcome);
            Assert.Single(Store.Load().State.DegradedCapabilities);
            Assert.Equal(new FloatingHudPosition(12, 34), Store.Load().State.FloatingHudPosition);
        }

        using var next = new LiveControlRig(persistence: Store);
        await next.Pull();
        var state = await next.Pull();
        var audio = state.Devices["audio"].Capabilities[CapabilityId.AudioRouting];
        var items = state.Devices[monitor].Find<DisplayDdc>()!.Items;
        Assert.Equal((Access.Read, Health.Degraded), (audio.Access, audio.Health));
        Assert.Equal((Access.Read, Health.Degraded), (items[16].Access, items[16].Health));
        Assert.Equal(Outcome.Locked, (await next.Put(monitor, new SetVcp(16, 60))).Outcome);
        Assert.Equal(Outcome.Locked, (await next.Put("audio", new PatchEndpoint("speaker", 20))).Outcome);
        Assert.Empty(next.Calls);
        Assert.True((await next.Put(monitor, new SetVcp(18, 60))).Success);
    }

    [Fact]
    public async Task DamagedLedgerBlocksAllWritesAndCannotBeOverwrittenByHud()
    {
        File.WriteAllText(FilePath, "{");
        using var rig = new LiveControlRig(persistence: Store);
        await rig.Pull();
        Assert.Equal(Outcome.Locked, (await rig.Put("display/oled", new SetVcp(16, 60))).Outcome);
        Assert.Equal(Outcome.Locked, (await rig.Put("audio", new PatchEndpoint("speaker", 20))).Outcome);
        Assert.Empty(rig.Calls);
        Assert.False(Store.TrySavePosition(new(1, 2)));
        Assert.Equal("{", File.ReadAllText(FilePath));
    }

    [Fact]
    public async Task FailedSaveLocksSessionAndReportsMissingSafetyState()
    {
        using var rig = new LiveControlRig(persistence: Store) { VcpOffset = 1 };
        await rig.Pull();
        using var guard = File.Open(Path.Combine(directory.FullName, "state.lock"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var reply = await rig.Put("display/oled", new SetVcp(16, 51));
        Assert.Equal(Outcome.ReadbackMismatch, reply.Outcome);
        Assert.NotEmpty(reply.State.Live!.Unavailable);
        Assert.Equal(Outcome.Locked, (await rig.Put("audio", new PatchEndpoint("speaker", 20))).Outcome);
        Assert.Single(rig.Calls);
        guard.Dispose();
        rig.Dispose();
        Assert.Single(Store.Load().State.DegradedVcps);
    }
}
