using System.Collections.Immutable;
using UniHub.Host;
using UniHub.Shared;
using UniHub.Transport;

namespace UniHub.Ipc.Tests;

public class PeripheralSourceTests
{
#if HIDPP_PROBE
    [Theory]
    [InlineData("lghub.exe")]
    [InlineData("LGHUB_AGENT.EXE")]
    [InlineData("lghub_updater.exe")]
    [InlineData("logioptionsplus.exe")]
    [InlineData("logioptionsplus_agent.exe")]
    [InlineData("logioptionsplus_updater.exe")]
    [InlineData("lcore.exe")]
    [InlineData("setpoint.exe")]
    [InlineData("LGHUBUpdaterService")]
    [InlineData("LogiOptionsPlusUpdaterService")]
    [InlineData("LogiOptionsPlusService")]
    [InlineData("LogiRegistryService")]
    [InlineData("LogiLampArrayService")]
    [InlineData("OnboardMemoryManager.exe")]
    [InlineData("LogitechServiceStatusUnknown")]
    public async Task LogitechManagerPreventsEitherProtocolStreamFromOpening(string manager)
    {
        var gate = new DesktopSession.PeripheralGate("logitech", _ => true, () => true,
            () => DesktopSession.Identify([manager]));
        int opens = 0;
        FileStream? Open() { opens++; return null; }
        var receiver = new Adapter.LogitechHidpp.ReadOnlyReceiver(0xC547);
        Assert.Empty(await receiver.ReadAsync(i => gate.Check(i.ToString()), Open, Open, default));
        Assert.Equal(0, opens);
        Assert.Contains("暂停 HID++", gate.Warning);
    }
#endif

#if VIA_PROBE
    [Theory]
    [InlineData("via.exe")]
    [InlineData("Vial")]
    [InlineData("Vial-GUI.exe")]
    [InlineData("VIA Helper.exe")]
    [InlineData("QMK Toolbox.exe")]
    [InlineData("keychron launcher")]
    public async Task KeyboardManagerPreventsOpenAndAllCommands(string manager)
    {
        var gate = new DesktopSession.PeripheralGate("via-raw", _ => true, () => true,
            () => DesktopSession.Identify([manager]));
        int opens = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Adapter.QmkVia.ReadOnlyKeyboard.ReadAsync(
            () => { opens++; return new MemoryStream(); }, () => gate.Check("kbd"), default));
        Assert.Equal(0, opens);
        Assert.Contains("暂停 VIA", gate.Warning);
    }
#endif

    [Fact]
    public void MatchExactNamesAndKeepTheOtherVendorAvailable()
    {
        var matched = DesktopSession.Identify(["lghub", "LGHUB.EXE", "viality", "notvia", "setpoint_backup"]);
        Assert.Equal("logitech", Assert.Single(matched).VendorKey);
        Assert.True(new DesktopSession.PeripheralGate("via-raw", _ => true, () => true, () => matched).Check("kbd"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReplugOrNewConflictInvalidatesTheRestOfThisExchange(bool replug)
    {
        bool active = true;
        var gate = new DesktopSession.PeripheralGate("logitech", _ => true, () => active || !replug,
            () => active || replug ? [] : DesktopSession.Identify(["lghub"]));
        Assert.True(gate.Check("a"));
        active = false;
        Assert.False(gate.Check("a"));
        active = true;
        Assert.False(gate.Check("a"));
    }

    [Fact]
    public void RevocationDuringConflictScanPreventsSend()
    {
        bool owned = true;
        var gate = new DesktopSession.PeripheralGate("logitech", _ => owned, () => true,
            () => { owned = false; return []; });
        Assert.False(gate.Check("a"));
    }

    [Fact]
    public void IdenticalReceiversUseSeparateParentsAndSameParentCollectionsShareKey()
    {
        var a = new InventoryEntry(new(0x046D, 0xC547, 1), @"USB\VID_046D&PID_C547\A");
        var b = new InventoryEntry(new(0x046D, 0xC547, 1), @"USB\VID_046D&PID_C547\B");
        var alsoA = new InventoryEntry(new(0x046D, 0xC547, 2), @"usb\vid_046d&pid_c547\a");
        Assert.NotNull(a.PhysicalGroupKey);
        Assert.NotEqual(a.PhysicalGroupKey, b.PhysicalGroupKey);
        Assert.Equal(a.PhysicalGroupKey, alsoA.PhysicalGroupKey);
        Assert.Null(new InventoryEntry(a.Fingerprint).PhysicalGroupKey);
    }

    private sealed class Source : IGuardedPeripheralSource
    {
        public Func<string, string, bool> Allowed = (_, _) => false;
        private Func<CancellationToken> currentPoll = () => default;
        public Action<CancellationToken>? OnRead;
        public void BindGuard(Func<string, string, bool> canRead, Func<CancellationToken> poll) =>
            (Allowed, currentPoll) = (canRead, poll);
        public readonly List<string> Sent = [];
        public ImmutableArray<Device> Read()
        {
            OnRead?.Invoke(currentPoll());
            var devices = ImmutableArray.CreateBuilder<Device>();
            foreach (var (vendor, id) in new[] { ("logitech", "a/1"), ("logitech", "b/1"), ("via-raw", "kbd") })
            {
                if (!Allowed(vendor, id)) continue;
                Sent.Add(id);
                devices.Add(new Device(id, vendor, id == "kbd" ? DeviceCategory.Keyboard : DeviceCategory.Pointer,
                    "read", "test", ImmutableDictionary<CapabilityId, Slot>.Empty.Add(CapabilityId.Battery,
                        new(new Battery(80, false), Access.Read))));
            }
            return devices.ToImmutable();
        }
    }

    [Theory]
    [InlineData("vendor")]
    [InlineData("global")]
    [InlineData("release")]
    public async Task GuardChecksCurrentStateBetweenPacketsAndPreservesUnrelatedReceivers(string pause)
    {
        LiveControls? controls = null;
        using var rig = new LiveControlRig(configure: config => controls = config);
        var source = new Source();
        using var local = new LiveControlledHubClient(controls!, null, [], new ReadOnlySources(source));
        await local.PullAsync();
        Assert.True(source.Allowed("logitech", "a/1"));
        HubCommand command = pause switch
        {
            "release" => new SetReleased("peripheral/a/1", true),
            "vendor" => new SetMaintenance(true, "Logitech"),
            _ => new SetMaintenance(true)
        };
        Assert.True((await local.ExecuteAsync(command)).Success);
        Assert.False(source.Allowed("logitech", "a/1"));
        Assert.Equal(pause == "release", source.Allowed("logitech", "b/1"));
        Assert.Equal(pause != "global", source.Allowed("via-raw", "kbd"));
        source.Sent.Clear();
        var state = await local.PullAsync();
        Assert.DoesNotContain("a/1", source.Sent);
        Assert.Equal(pause == "release", source.Sent.Contains("b/1"));
        Assert.Equal(pause != "global", source.Sent.Contains("kbd"));
        Assert.False(state.Devices["peripheral/a/1"].CanControlNow);
        Assert.NotEqual(HandleState.Acquired, state.Devices["peripheral/a/1"].Handle);
    }

    [Fact]
    public async Task CallerCancellationReachesTheRunningReader()
    {
        LiveControls? controls = null;
        using var rig = new LiveControlRig(configure: config => controls = config);
        using var cancel = new CancellationTokenSource();
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new Source
        {
            OnRead = token =>
            {
                started.TrySetResult(token);
                if (token.WaitHandle.WaitOne(TimeSpan.FromSeconds(2))) stopped.TrySetResult();
            }
        };
        using var local = new LiveControlledHubClient(controls!, null, [], new ReadOnlySources(source));
        var work = local.PullAsync(cancel.Token).AsTask();
        Assert.Equal(cancel.Token, await started.Task.WaitAsync(TimeSpan.FromSeconds(2)));
        cancel.Cancel();
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(2));
        try { await work; } catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task ShutdownRevokesPreviouslyAdmittedSource()
    {
        LiveControls? controls = null;
        using var rig = new LiveControlRig(configure: config => controls = config);
        var source = new Source();
        using var local = new LiveControlledHubClient(controls!, null, [], new ReadOnlySources(source));
        Assert.True(source.Allowed("via-raw", "kbd"));
        Assert.True((await local.PrepareLeaveAsync()).Allowed);
        Assert.False(source.Allowed("via-raw", "kbd"));
    }

    [Fact]
    public async Task NoSupplementHasWritePermissionOrCommandBinding()
    {
        LiveControls? controls = null;
        using var rig = new LiveControlRig(configure: config => controls = config);
        using var local = new LiveControlledHubClient(controls!, null, [], new ReadOnlySources(new Source()));
        var state = await local.PullAsync();
        var cards = state.Devices.Values.Where(d => d.Id.StartsWith("peripheral/", StringComparison.Ordinal)).ToArray();
        Assert.Equal(3, cards.Length);
        foreach (var card in cards)
        {
            Assert.All(card.Capabilities.Values, slot => Assert.Equal(Access.Read, slot.Access));
            Assert.Null(card.OnboardMacroBank);
            Assert.False(card.CanControlNow);
            Assert.False((await local.ExecuteAsync(new Write(card.Id, new SetPollingRate(8000)))).Success);
            Assert.False((await local.ExecuteAsync(new Write(card.Id, new SetDpi([1600], 0)))).Success);
        }
        Assert.Empty(rig.Calls);
    }
}
