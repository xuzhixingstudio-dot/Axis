using UniHub.Shared;

namespace UniHub.Ipc.Tests;

public sealed class LiveControlTests
{
    private const string Oled = "display/oled";
    private static Vcp Item(HubSnapshot state, byte code = 16) => state.Devices[Oled].Find<DisplayDdc>()!.Items[code];

    [Fact]
    public async Task AudioUsesFreshLevelAndConfirmsOnlyLoudIncreasesOrUnmute()
    {
        using var rig = new LiveControlRig();
        Assert.Equal(90, (await rig.Pull()).Devices["audio"].Find<AudioRouting>()!.Endpoints["speaker"].Volume);
        Assert.Empty(rig.Calls);
        Assert.True((await rig.Put("audio", new PatchEndpoint("speaker", 85))).Success);
        Assert.True((await rig.Put("audio", new PatchEndpoint("speaker", Muted: true))).Success);
        Assert.Equal(Outcome.ConfirmationRequired, (await rig.Put("audio", new PatchEndpoint("speaker", Muted: false))).Outcome);
        Assert.True((await rig.Put("audio", new PatchEndpoint("speaker", 80, false))).Success);
        Assert.Equal(Outcome.ConfirmationRequired, (await rig.Put("audio", new PatchEndpoint("speaker", 81))).Outcome);
        Assert.True((await rig.Put("audio", new PatchEndpoint("speaker", 81, ConfirmLoud: true))).Success);
        rig.Port = rig.Port with { Volume = 95 };
        Assert.True((await rig.Put("audio", new PatchEndpoint("speaker", 91))).Success);
        Assert.Equal(["volume=85", "mute=True", "volume=80", "mute=False", "volume=81", "volume=91"], rig.Calls);
    }

    [Fact]
    public async Task PolicyDisabledRejectsCombinedPatchAndReportsBuild()
    {
        using var rig = new LiveControlRig();
        await rig.Pull();
        var reply = await rig.Put("audio", new PatchEndpoint("speaker", 31, MakeDefault: true));
        Assert.Equal(Outcome.PolicyDisabled, reply.Outcome);
        Assert.Contains("IPolicyConfig", reply.Message);
        Assert.Contains(Environment.OSVersion.Version.Build.ToString(), reply.Message);
        Assert.Equal(Outcome.PolicyDisabled, (await rig.Send(new SetPolicyConfig(true))).Outcome);
        Assert.Equal(Outcome.Invalid, (await rig.Put("audio", new PatchEndpoint("speaker", 101))).Outcome);
        Assert.Empty(rig.Calls);
    }

    [Fact]
    public async Task FailedReductionCannotUnmuteOrUnlockOnPull()
    {
        using var rig = new LiveControlRig { IgnoreAudio = true };
        rig.Port = rig.Port with { Muted = true };
        await rig.Pull();
        Assert.Equal(Outcome.ReadbackMismatch, (await rig.Put("audio", new PatchEndpoint("speaker", 20, false))).Outcome);
        var slot = (await rig.Pull()).Devices["audio"].Capabilities[CapabilityId.AudioRouting];
        Assert.Equal(Access.Read, slot.Access);
        Assert.Equal(Health.Degraded, slot.Health);
        Assert.Equal(Outcome.Locked, (await rig.Put("audio", new PatchEndpoint("speaker", 25))).Outcome);
        Assert.Equal(["volume=20"], rig.Calls);
    }

    [Theory]
    [InlineData(0x10, 55)]
    [InlineData(0x12, 25)]
    [InlineData(0x60, 17)]
    [InlineData(0x62, 80)]
    public async Task OnlyApprovedReadablePanelFeaturesWrite(byte code, int value)
    {
        using var rig = new LiveControlRig();
        var state = await rig.Pull();
        Assert.Equal(Access.Read, Item(state, 0xd6).Access);
        var reply = await rig.Put(Oled, new SetVcp(code, value));
        Assert.True(reply.Success);
        Assert.Equal(value, Item(reply.State, code).Value);
        Assert.Equal(value, Item(await rig.Pull(), code).Value);
        Assert.Equal(Outcome.Invalid, (await rig.Put(Oled, new SetVcp(96, 16))).Outcome);
        Assert.Equal(Outcome.Invalid, (await rig.Put(Oled, new SetVcp(16, 101))).Outcome);
        foreach (byte locked in new byte[] { 0x14, 0xd6, 0xff })
            Assert.Equal(Outcome.Locked, (await rig.Put(Oled, new SetVcp(locked, 1))).Outcome);
        Assert.Single(rig.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OneUnitMismatchOrExceptionPermanentlyLocksOnlyThatVcp(bool throws)
    {
        using var rig = new LiveControlRig { ThrowVcp = throws, VcpOffset = 1 };
        await rig.Pull();
        Assert.Equal(Outcome.ReadbackMismatch, (await rig.Put(Oled, new SetVcp(16, 51))).Outcome);
        rig.ThrowVcp = false;
        rig.VcpOffset = 0;
        await rig.Send(new SetReleased(Oled, true));
        await rig.Send(new SetReleased(Oled, false));
        var item = Item(await rig.Pull());
        Assert.Equal(Health.Degraded, item.Health);
        Assert.Equal(Access.Read, item.Access);
        Assert.Equal(Outcome.Locked, (await rig.Put(Oled, new SetVcp(16, 60))).Outcome);
        Assert.True((await rig.Put(Oled, new SetVcp(18, 60))).Success);
        Assert.Equal(2, rig.Calls.Count);
    }

    [Fact]
    public async Task RevalidatesPanelIdentityClonesAndReadableCodeBeforeWrite()
    {
        using var rig = new LiveControlRig();
        await rig.Pull();
        rig.Model = "Unknown";
        Assert.False((await rig.Put(Oled, new SetVcp(16, 20))).Success);
        rig.Model = "SDM27Q102*30";
        await rig.Pull();
        rig.Clone = true;
        Assert.False((await rig.Put(Oled, new SetVcp(16, 20))).Success);
        rig.Clone = false;
        await rig.Pull();
        rig.Values.Remove(16);
        Assert.False((await rig.Put(Oled, new SetVcp(16, 20))).Success);
        Assert.Empty(rig.Calls);
    }

    [Fact]
    public async Task ConsecutivePreviewsKeepOriginalUntilExactRenewedDeadlineWithoutPolling()
    {
        using var rig = new LiveControlRig();
        var original = rig.Current;
        await rig.Pull();
        var reply = await rig.Put("display", new SetHdr("oled", true));
        Assert.Equal(rig.Clock.GetUtcNow().AddSeconds(15), reply.State.DisplayConfirmationDeadline);
        rig.Clock.Advance(TimeSpan.FromSeconds(12));
        var extended = rig.Current with { Screens = rig.Current.Screens.SetItem("tv", new(true, false)) };
        Assert.True((await rig.Put("display", new SetLayout(extended))).Success);
        rig.Clock.Advance(TimeSpan.FromMilliseconds(14999));
        Assert.Equal(extended, rig.Current);
        rig.Clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(original, rig.Current);
        var expired = (await rig.Send(new ResolveDisplay(true))).State;
        Assert.False(expired.Devices["display"].Find<DisplayTopology>()!.Layout.Screens["oled"].Hdr);
        Assert.Null((await rig.Pull()).DisplayConfirmationDeadline);
        Assert.False((await rig.Send(new ResolveDisplay(true))).Success);
        Assert.Equal(["display", "display", "restore"], rig.Calls);
    }

    [Fact]
    public async Task ConfirmAndImmediateRollbackUseLastConfirmedLayout()
    {
        using var rig = new LiveControlRig();
        await rig.Pull();
        Assert.Equal(Outcome.Invalid, (await rig.Put("display", new SetHdr("tv", true))).Outcome);
        Assert.True((await rig.Put("display", new SetHdr("oled", true))).Success);
        Assert.True((await rig.Send(new ResolveDisplay(true))).Success);
        rig.Clock.Advance(TimeSpan.FromSeconds(16));
        Assert.True(rig.Current.Screens["oled"].Hdr);
        await rig.Put("display", new SetHdr("oled", false));
        Assert.True((await rig.Send(new ResolveDisplay(false))).Success);
        Assert.True(rig.Current.Screens["oled"].Hdr);
    }

    [Fact]
    public async Task DisplayMismatchRollsBackAndLocksEvenAfterRefresh()
    {
        using var rig = new LiveControlRig { IgnoreDisplay = true };
        await rig.Pull();
        Assert.Equal(Outcome.ReadbackMismatch, (await rig.Put("display", new SetHdr("oled", true))).Outcome);
        Assert.Equal(["display", "restore"], rig.Calls);
        Assert.Equal(Health.Degraded, (await rig.Pull()).Devices["display"].Capabilities[CapabilityId.DisplayTopology].Health);
        Assert.Equal(Outcome.Locked, (await rig.Put("display", new SetHdr("oled", true))).Outcome);
    }

    [Fact]
    public async Task TimeoutFailureIsVisibleAndRollbackCanBeRetried()
    {
        using var rig = new LiveControlRig { FailRestore = true };
        await rig.Pull();
        await rig.Put("display", new SetHdr("oled", true));
        rig.Clock.Advance(TimeSpan.FromSeconds(15));
        Assert.True((await rig.Pull()).Live!.DisplayRollbackFailed);
        Assert.Equal(Health.Degraded, (await rig.Pull()).Devices["display"].Capabilities[CapabilityId.DisplayTopology].Health);
        rig.FailRestore = false;
        Assert.True((await rig.Send(new ResolveDisplay(false))).Success);
        Assert.False(rig.Current.Screens["oled"].Hdr);
    }

    [Fact]
    public async Task PowerUsesStandardGuidAndMismatchLatchesWithoutBlockingNetwork()
    {
        using var rig = new LiveControlRig();
        await rig.Pull();
        Assert.Equal(Outcome.Invalid, (await rig.Put("network", new SetPowerPlan(Plan.Saver, true))).Outcome);
        var reply = await rig.Put("network", new SetPowerPlan(Plan.Performance, false));
        Assert.True(reply.Success);
        Assert.Null(reply.Message);
        Assert.Equal(Plan.Performance, reply.State.Devices["network"].Find<PowerPlan>()!.Mode);
        Assert.True((await rig.Put("network", new SetPowerPlan(Plan.Saver, false))).Success);
        rig.IgnorePower = true;
        var change = new SetPowerPlan(Plan.Balanced, false);
        Assert.Equal(Outcome.ReadbackMismatch, (await rig.Put("network", change)).Outcome);
        var slot = (await rig.Pull()).Devices["network"].Capabilities[CapabilityId.PowerPlan];
        Assert.Equal(Health.Degraded, slot.Health);
        Assert.Equal(Access.Read, slot.Access);
        Assert.Equal(Outcome.Locked, (await rig.Put("network", change)).Outcome);
        Assert.True((await rig.Put("network", new WakeTv())).Success);
        var packet = Assert.Single(rig.Packets);
        Assert.Equal(102, packet.Length);
        Assert.All(packet[..6], b => Assert.Equal(255, b));
        for (int i = 6; i < 102; i += 6) Assert.Equal(Convert.FromHexString("02ABCDEF1234"), packet[i..(i + 6)]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("invalid")]
    [InlineData("00:00:00:00:00:00")]
    [InlineData("FF:FF:FF:FF:FF:FF")]
    [InlineData("01:AB:CD:EF:12:34")]
    public async Task MissingOrInvalidWakeTargetNeverSends(string? mac)
    {
        using var rig = new LiveControlRig(mac);
        await rig.Pull();
        Assert.Equal(Outcome.Locked, (await rig.Put("network", new WakeTv())).Outcome);
        Assert.Empty(rig.Packets);
    }

    [Fact]
    public async Task ReleaseVendorAndGlobalMaintenanceBlockAllCorrespondingWrites()
    {
        using var rig = new LiveControlRig();
        await rig.Pull();
        Write[] commands = [new("audio", new PatchEndpoint("speaker", 20)), new(Oled, new SetVcp(16, 20)),
            new("display", new SetHdr("oled", true)), new("network", new SetPowerPlan(Plan.Saver, false)), new("network", new WakeTv())];
        foreach (var w in commands)
        {
            await rig.Send(new SetReleased(w.DeviceId, true));
            Assert.Equal(HandleState.Released, (await rig.Pull()).Devices[w.DeviceId].Handle);
            Assert.Equal(Outcome.Locked, (await rig.Send(w)).Outcome);
            await rig.Send(new SetReleased(w.DeviceId, false));
        }
        await rig.Send(new SetMaintenance(true, "SONY"));
        Assert.Equal(Outcome.Locked, (await rig.Send(commands[1])).Outcome);
        Assert.Equal(HandleState.Acquired, (await rig.Pull()).Devices["audio"].Handle);
        await rig.Send(new SetMaintenance(true));
        foreach (var w in commands) Assert.Equal(Outcome.Locked, (await rig.Send(w)).Outcome);
        await rig.Send(new SetMaintenance(false));
        Assert.Equal(Outcome.Locked, (await rig.Send(commands[1])).Outcome);
        Assert.Empty(rig.Calls);
        Assert.Empty(rig.Packets);
    }

    [Theory]
    [InlineData("all")]
    [InlineData("sony")]
    [InlineData("monitor")]
    [InlineData("session")]
    public async Task MaintenanceRestoresPendingPreviewBeforeLockAndCancelsTimer(string scope)
    {
        using var rig = new LiveControlRig();
        await rig.Pull();
        await rig.Put("display", new SetHdr("oled", true));
        var locked = await rig.Send(scope switch
        {
            "sony" => new SetMaintenance(true, "sony"),
            "monitor" => new SetReleased(Oled, true),
            "session" => new SetReleased("display", true),
            _ => new SetMaintenance(true)
        });
        Assert.Null(locked.State.DisplayConfirmationDeadline);
        Assert.False(rig.Current.Screens["oled"].Hdr);
        Assert.Equal(Outcome.Locked, (await rig.Put("display", new SetHdr("oled", true))).Outcome);
        Assert.Equal(Outcome.Locked, (await rig.Put(Oled, new SetVcp(16, 61))).Outcome);
        rig.Clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(["display", "restore"], rig.Calls);
    }

    [Fact]
    public async Task ClosingWithPendingChangesRestoresOnce()
    {
        using var rig = new LiveControlRig();
        await rig.Pull();
        await rig.Put("display", new SetHdr("oled", true));
        rig.Client.Dispose();
        rig.Clock.Advance(TimeSpan.FromSeconds(16));
        Assert.False(rig.Current.Screens["oled"].Hdr);
        Assert.Equal(["display", "restore"], rig.Calls);
    }

    [Fact]
    public async Task UnknownDevicesPeripheralPatchesScenesAndTierTwoStayClosed()
    {
        using var rig = new LiveControlRig();
        await rig.Pull();
        HubCommand[] blocked = [new Write("gpu", new SetPowerPlan(Plan.Performance, false)),
            new Write("pointer", new SetDpi([800], 0)), new Write("unknown", new WakeTv()),
            new Write("audio", new SetVcp(16, 20)), new ApplyScene("tv"), new RestoreBaseline(), new SetCompetitive(true)];
        foreach (var command in blocked) Assert.False((await rig.Send(command)).Success);
        Assert.Empty(rig.Calls);
        Assert.Empty(rig.Packets);
    }
}
