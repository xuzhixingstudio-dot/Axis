using UniHub.MockSandbox;
using UniHub.Shared;
using UniHub.Transport;

namespace UniHub.Ipc.Tests;

public sealed class MacroRoutingTests
{
    private static async Task<T> Wire<T>(T value)
    {
        using var stream = new MemoryStream();
        await Frames.WriteAsync(stream, value);
        stream.Position = 0;
        return await Frames.ReadAsync<T>(stream);
    }

    [Fact]
    public async Task BankAndCommandsSurviveStrictV1FramesAndLegacyDeviceOmitsBank()
    {
        using var mock = new MockHubClient();
        var device = (await mock.PullAsync()).Devices["he"];
        var copy = await Wire(device);
        var bank = copy.OnboardMacroBank!;
        Assert.Equal(device.OnboardMacroBank!.Slots[0].Steps.ToArray(), bank.Slots[0].Steps.ToArray());
        var edit = new WriteMacroSlot("he", 0, bank.Slots[0].Steps, OnboardMacroRepeatMode.Once, bank.LastSyncedUtc, true);
        var actual = Assert.IsType<WriteMacroSlot>(await Wire<HubCommand>(edit));
        Assert.Equal(edit.Steps.ToArray(), actual.Steps.ToArray());
        Assert.Equal(edit.ExpectedSyncUtc, actual.ExpectedSyncUtc);
        Assert.True(actual.Confirmed);
        Assert.Equal(new PullMacros("he"), await Wire<HubCommand>(new PullMacros("he")));
        using var stream = new MemoryStream();
        await Frames.WriteAsync(stream, device with { OnboardMacroBank = null });
        Assert.DoesNotContain("OnboardMacroBank", System.Text.Encoding.UTF8.GetString(stream.ToArray()));
        stream.Position = 0;
        Assert.Null((await Frames.ReadAsync<Device>(stream)).OnboardMacroBank);
    }

    [Fact]
    public async Task TrustedHandlerReceivesOnlyConfirmedCurrentEditsAndPublishesReadback()
    {
        using var mock = new MockHubClient();
        var device = (await mock.PullAsync()).Devices["he"];
        var bank = device.OnboardMacroBank!;
        int calls = 0;
        var binding = new LivePeripheral("he", device.VendorKey, _ => device, _ => Outcome.Invalid, () => { }, () => { })
        {
            PullMacros = () => bank,
            WriteMacroSlot = edit =>
            {
                calls++;
                var result = mock.Simulation.Execute(edit);
                device = result.State.Devices["he"];
                bank = device.OnboardMacroBank!;
                return (result.Outcome, bank);
            }
        };
        using var rig = new LiveControlRig(bindings: [binding]);
        using var hub = new UnifiedLiveHubClient(rig.Client, false);
        await hub.PullAsync();
        var command = new WriteMacroSlot("he", 1, [], OnboardMacroRepeatMode.Once, bank.LastSyncedUtc);
        Assert.Equal(Outcome.ConfirmationRequired, (await hub.ExecuteAsync(command)).Outcome);
        Assert.Equal(Outcome.Invalid, (await hub.ExecuteAsync(command with { SlotIndex = 99, Confirmed = true })).Outcome);
        var confirmed = command with { Confirmed = true };
        var result = await hub.ExecuteAsync(confirmed);
        Assert.Equal(Outcome.Applied, result.Outcome);
        Assert.True(result.State.Devices["he"].OnboardMacroBank!.Slots[1].IsEmpty);
        Assert.Equal(Outcome.Locked, (await hub.ExecuteAsync(confirmed)).Outcome);
        Assert.True((await hub.ExecuteAsync(new PullMacros("he"))).Success);
        await hub.ExecuteAsync(new SetReleased("he", true));
        Assert.Equal(Outcome.Locked, (await hub.ExecuteAsync(confirmed with { ExpectedSyncUtc = bank.LastSyncedUtc })).Outcome);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task NoReadbackCannotReportSuccess()
    {
        using var mock = new MockHubClient();
        var device = (await mock.PullAsync()).Devices["he"];
        var binding = new LivePeripheral("he", device.VendorKey, _ => device, _ => Outcome.Invalid, () => { }, () => { })
        {
            WriteMacroSlot = _ => (Outcome.Applied, null),
            PullMacros = () => device.OnboardMacroBank!
        };
        using var rig = new LiveControlRig(bindings: [binding]);
        await rig.Pull();
        var command = new WriteMacroSlot("he", 1, [], OnboardMacroRepeatMode.Once, device.OnboardMacroBank!.LastSyncedUtc, true);
        var reply = await rig.Send(command);
        Assert.Equal(Outcome.ReadbackMismatch, reply.Outcome);
        Assert.NotNull(reply.State.Devices["he"].OnboardMacroBank!.ReadOnlyReason);
        Assert.Equal(Outcome.Locked, (await rig.Send(command)).Outcome);
        Assert.Null((await rig.Send(new PullMacros("he"))).State.Devices["he"].OnboardMacroBank!.ReadOnlyReason);
    }
}
