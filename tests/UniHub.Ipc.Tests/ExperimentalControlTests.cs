using System.Collections.Immutable;
using Microsoft.Extensions.Time.Testing;
using UniHub.Shared;
using UniHub.Transport;
using static UniHub.Shared.ExperimentalOperation;

namespace UniHub.Ipc.Tests;

public sealed class ExperimentalControlTests : IDisposable
{
    const string Id = "peripheral/logitech/receiver/1";
    static readonly ExperimentalDeviceFingerprint Fingerprint = new(0x046D, 0xC547, new('A', 64), "fw1", "app1");
    static GrantExperimentalConsent Grant => new(Id, Fingerprint, [LogitechDpi, LogitechPollingRate]);
    static ApplyExperimentalChange Change => new(Id, Fingerprint, "arrival", LogitechDpi, 1600);
    static ExperimentalDeviceState State(HubSnapshot s) => s.ExperimentalDevices![Id];

    sealed class Mouse : IExperimentalPeripheralSource
    {
        public ExperimentalReading Seen = new(Id, Fingerprint, "arrival", true, false, 800,
            [new(100, 3200, 50)], 1000, [125, 500, 1000]) { HostMode = true };
        public ExperimentalReading? Actual;
        public int Tier = 2;
        public bool Disconnected, Ignore, Throw, FailSave, Lost, NoRegistry, Degraded;
        public ExperimentalEntry? Saved;
        public readonly List<string> Packets = [];
        public int Writes => Packets.Count(x => x.StartsWith("SET", StringComparison.Ordinal));
        public ImmutableDictionary<string, ExperimentalReading> Observations => NoRegistry
            ? ImmutableDictionary<string, ExperimentalReading>.Empty
            : ImmutableDictionary<string, ExperimentalReading>.Empty.Add(Seen.DeviceId, Seen);
        public void BindGuard(Func<string, string, bool> canRead, Func<CancellationToken> poll) { }
        public ImmutableArray<ExperimentalEntry> Load() => Saved == null ? [] : [Saved];
        public void Save(ExperimentalEntry entry)
        {
            if (FailSave) throw new IOException();
            Saved = entry;
        }
        public ImmutableArray<Device> Read() =>
            [new(Seen.DeviceId["peripheral/".Length..], "logitech", DeviceCategory.Pointer, "read", "mouse",
                ImmutableDictionary<CapabilityId, Slot>.Empty
                    .Add(CapabilityId.Dpi, new(new Dpi([Seen.Dpi ?? 800], 0, new(100, 3200, 50)),
                        Access.Read, Degraded ? Health.Degraded : Health.Healthy, Tier))
                    .Add(CapabilityId.PollingRate, new(new PollingRate(Seen.Hertz ?? 1000, Seen.Rates, "USB"),
                        Access.Read, Tier: Tier)), !Disconnected)];
        public ExperimentalReading? ReadCurrent(string id, Func<bool> admitted)
        {
            Assert.True(admitted());
            Packets.Add("GET");
            return Disconnected ? null : Actual ?? Seen;
        }
        public (Outcome Outcome, int? Actual) Apply(ExperimentalReading baseline, ExperimentalOperation operation,
            int target, Func<bool> admitted)
        {
            Assert.True(admitted());
            Assert.NotNull(Saved!.Undo);
            Assert.Equal(Seen, baseline);
            Packets.Add("SET " + target);
            if (Throw) throw new IOException();
            if (!Ignore) Seen = operation == LogitechDpi ? Seen with { Dpi = target } : Seen with { Hertz = target };
            Packets.Add("GET");
            return (Outcome.Applied, Lost ? null : Seen.Current(operation));
        }
    }

    readonly Mouse mouse = new();
    readonly LiveControlRig rig;
    readonly FakeTimeProvider clock = new();
    readonly LiveControls controls;
    readonly LiveControlledHubClient client;
    public ExperimentalControlTests()
    {
        LiveControls? config = null;
        rig = new(configure: c => config = c);
        controls = config!;
        client = Create(mouse);
    }

    LiveControlledHubClient Create(Mouse source, IReadbackLockStore? safety = null) =>
        new(controls, safety, [], new ReadOnlySources(source)) { ExperimentClock = clock };

    async Task GrantNow()
    {
        await client.PullAsync();
        var reply = await client.ExecuteAsync(Grant);
        Assert.True(reply.Success);
        Assert.True(State(reply.State).Consented);
        Assert.Equal(clock.GetUtcNow(), mouse.Saved!.Consent!.GrantedAtUtc);
        Assert.Equal(0, mouse.Writes);
        mouse.Packets.Clear();
    }

    async Task<ExperimentalPendingConfirm> Start()
    {
        await GrantNow();
        var reply = await client.ExecuteAsync(Change);
        Assert.True(reply.Success);
        return Assert.IsType<ExperimentalPendingConfirm>(State(reply.State).PendingConfirm);
    }

    [Fact]
    public async Task NoGrantNoPackets()
    {
        Assert.False(State(await client.PullAsync()).Consented);
        Assert.False((await client.ExecuteAsync(Change)).Success);
        Assert.Empty(mouse.Packets);
    }

    [Theory]
    [InlineData("unreviewed")]
    [InlineData("pack")]
    [InlineData("noIdentity")]
    [InlineData("noVersion")]
    [InlineData("noConnection")]
    [InlineData("noCurrent")]
    [InlineData("conflict")]
    [InlineData("onboard")]
    [InlineData("degraded")]
    public async Task RejectsUntrustedOrUnavailable(string reason)
    {
        mouse.Seen = reason switch
        {
            "unreviewed" => mouse.Seen with { Reviewed = false },
            "noIdentity" => mouse.Seen with { Fingerprint = null },
            "noVersion" => mouse.Seen with { Fingerprint = Fingerprint with { FirmwareVersion = "" } },
            "noConnection" => mouse.Seen with { Connection = "" },
            "noCurrent" => mouse.Seen with { Dpi = null },
            "conflict" => mouse.Seen with { Conflict = true },
            "onboard" => mouse.Seen with { HostMode = false },
            _ => mouse.Seen
        };
        mouse.NoRegistry = reason == "pack";
        mouse.Degraded = reason == "degraded";
        var initial = await client.PullAsync();
        Assert.False(initial.Devices[Id].CanControlNow);
        Assert.False((await client.ExecuteAsync(Grant)).Success);
        Assert.False((await client.ExecuteAsync(Change)).Success);
        Assert.Null(mouse.Saved);
        Assert.Equal(0, mouse.Writes);
        if (reason is "conflict" or "pack") Assert.Empty(mouse.Packets);
    }

    [Theory]
    [InlineData("firmware")]
    [InlineData("app")]
    [InlineData("unit")]
    [InlineData("vid")]
    [InlineData("pid")]
    [InlineData("arrival")]
    [InlineData("unknown")]
    public async Task IdentityChangeDoesNotReviveOldPermission(string field)
    {
        await GrantNow();
        var prior = mouse.Seen;
        mouse.Seen = field switch
        {
            "firmware" => prior with { Fingerprint = Fingerprint with { FirmwareVersion = "fw2" } },
            "app" => prior with { Fingerprint = Fingerprint with { AppVersion = "app2" } },
            "unit" => prior with { Fingerprint = Fingerprint with { DeviceIdentityHash = new('B', 64) } },
            "vid" => prior with { Fingerprint = Fingerprint with { VendorId = 1 } },
            "pid" => prior with { Fingerprint = Fingerprint with { ProductId = 2 } },
            "arrival" => prior with { Connection = "replug" },
            _ => prior with { Fingerprint = null }
        };
        var updated = State(await client.PullAsync());
        Assert.True(updated.RequiresReconsent);
        Assert.False(updated.Consented);
        mouse.Seen = prior;
        Assert.False((await client.ExecuteAsync(Change)).Success);
        Assert.Equal(0, mouse.Writes);
    }

    [Fact]
    public async Task MovedToAnotherReceiverSlotNeedsNewConsent()
    {
        await GrantNow();
        var other = Id[..^1] + "2";
        mouse.Seen = mouse.Seen with { DeviceId = other };
        var updated = (await client.PullAsync()).ExperimentalDevices![other];
        Assert.True(updated.RequiresReconsent);
        Assert.False((await client.ExecuteAsync(Change with { DeviceId = other })).Success);
        Assert.Equal(0, mouse.Writes);
    }

    [Fact]
    public async Task FreshUnitDifferentFromInventoryRejectsChange()
    {
        await GrantNow();
        mouse.Actual = mouse.Seen with { Fingerprint = Fingerprint with { DeviceIdentityHash = new('C', 64) } };
        var reply = await client.ExecuteAsync(Change);
        Assert.False(reply.Success);
        Assert.True(State(reply.State).RequiresReconsent);
        Assert.Equal(0, mouse.Writes);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task UnifiedCommandsNeverChangeTierAccessOrOrdinaryWrites(int tier)
    {
        mouse.Tier = tier;
        var unified = new UnifiedLiveHubClient(client, false);
        await unified.PullAsync();
        Assert.True((await unified.ExecuteAsync(Grant)).Success);
        var reply = await unified.ExecuteAsync(Change);
        Assert.True(reply.Success);
        Assert.NotNull(State(reply.State).PendingConfirm);
        Assert.All(reply.State.Devices[Id].Capabilities.Values, s =>
        {
            Assert.Equal(tier, s.Tier);
            Assert.Equal(Access.Read, s.Access);
        });
        Assert.DoesNotContain(reply.State.Scenes.SelectMany(s => s.Changes), w => w.DeviceId == Id);
        var ordinary = new Write(Id, new SetDpi([1200], 0));
        Assert.False((await unified.ExecuteAsync(ordinary)).Success);
        Assert.False((await client.ExecuteAsync(ordinary)).Success);
        Assert.Equal(1, mouse.Writes);
    }

    [Fact]
    public async Task ReadOnlySessionDeniesLocalCommands()
    {
        var unified = new UnifiedLiveHubClient(client, true);
        Assert.False((await unified.ExecuteAsync(Grant)).Success);
        Assert.Empty(mouse.Packets);
    }

    [Fact]
    public async Task GrantOnlyCoversApprovedSubset()
    {
        await client.PullAsync();
        Assert.False((await client.ExecuteAsync(Grant with { Operations = [] })).Success);
        Assert.False((await client.ExecuteAsync(Grant with { Operations = [(ExperimentalOperation)77] })).Success);
        Assert.False((await client.ExecuteAsync(Grant with { Fingerprint = Fingerprint with { AppVersion = "fake" } })).Success);
        Assert.True((await client.ExecuteAsync(Grant with { Operations = [LogitechDpi] })).Success);
        Assert.False((await client.ExecuteAsync(Change with { Operation = LogitechPollingRate, Target = 500 })).Success);
        Assert.Equal(0, mouse.Writes);
    }

    [Theory]
    [InlineData(800)]
    [InlineData(801)]
    [InlineData(-1)]
    [InlineData(5000)]
    public async Task NoSameValueOrInvalidWrite(int target)
    {
        await GrantNow();
        Assert.False((await client.ExecuteAsync(Change with { Target = target })).Success);
        Assert.Null(mouse.Saved!.Undo);
        Assert.Equal(0, mouse.Writes);
    }

    [Fact]
    public async Task ConfirmDeadlineAndOperationAreBoundToThisChange()
    {
        var p = await Start();
        Assert.Equal<string>(["GET", "SET 1600", "GET"], mouse.Packets);
        Assert.Equal(clock.GetUtcNow().AddSeconds(15), p.DeadlineUtc);
        Assert.False((await client.ExecuteAsync(Change)).Success);
        Assert.False((await client.ExecuteAsync(new ConfirmExperimentalChange(Id, LogitechPollingRate, p.DeadlineUtc))).Success);
        Assert.False((await client.ExecuteAsync(new RevertExperimentalChange(Id, p.Operation, p.DeadlineUtc.AddTicks(-1)))).Success);
        clock.Advance(TimeSpan.FromSeconds(14));
        Assert.True((await client.ExecuteAsync(new ConfirmExperimentalChange(Id, p.Operation, p.DeadlineUtc))).Success);
        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(1, mouse.Writes);
        Assert.Null(mouse.Saved!.Undo);
        Assert.Null(State(client.Snapshot()).PendingConfirm);
    }

    [Theory]
    [InlineData("manual")]
    [InlineData("timeout")]
    [InlineData("revoke")]
    [InlineData("leave")]
    public async Task RestoreRequiresFreshGetAndIndependentVerification(string kind)
    {
        var p = await Start();
        if (kind == "manual")
            Assert.True((await client.ExecuteAsync(new RevertExperimentalChange(Id, p.Operation, p.DeadlineUtc))).Success);
        if (kind == "revoke")
        {
            Assert.True((await client.ExecuteAsync(new RevokeExperimentalConsent(Id))).Success);
            Assert.Null(mouse.Saved!.Consent);
        }
        if (kind == "timeout")
        {
            clock.Advance(TimeSpan.FromSeconds(14));
            Assert.Equal(1, mouse.Writes);
            clock.Advance(TimeSpan.FromSeconds(1));
        }
        if (kind == "leave") Assert.True((await client.PrepareLeaveAsync()).Allowed);
        Assert.Equal<string>(["GET", "SET 1600", "GET", "GET", "SET 800", "GET"], mouse.Packets);
        Assert.Null(mouse.Saved!.Undo);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(2, mouse.Writes);
    }

    [Theory]
    [InlineData("disconnect")]
    [InlineData("external")]
    [InlineData("conflict")]
    [InlineData("maintenance")]
    [InlineData("release")]
    [InlineData("fault")]
    [InlineData("otherMouse")]
    public async Task UnsafeTimeoutStopsWithoutRetry(string reason)
    {
        await Start();
        if (reason == "disconnect") mouse.Disconnected = true;
        if (reason == "external") mouse.Seen = mouse.Seen with { Dpi = 1000 };
        if (reason == "otherMouse") mouse.Actual = mouse.Seen with { Fingerprint = Fingerprint with { FirmwareVersion = "new" } };
        if (reason == "conflict") mouse.Seen = mouse.Seen with { Conflict = true };
        if (reason == "maintenance") await client.ExecuteAsync(new SetMaintenance(true, "logitech"));
        if (reason == "release") await client.ExecuteAsync(new SetReleased(Id, true));
        if (reason == "fault") { mouse.Degraded = true; await client.PullAsync(); }
        clock.Advance(TimeSpan.FromSeconds(15));
        var state = State(client.Snapshot());
        Assert.Null(state.PendingConfirm);
        Assert.NotNull(state.RecoveryNotice);
        Assert.Equal("Unconfirmed", state.NoticeCode);
        if (reason == "conflict") Assert.Equal(3, mouse.Packets.Count);
        if (reason == "fault") Assert.True(state.BlockedByFaultLock);
        mouse.Disconnected = false;
        mouse.Seen = mouse.Seen with { Dpi = 1600, Conflict = false };
        clock.Advance(TimeSpan.FromMinutes(5));
        await client.PullAsync();
        Assert.Equal(1, mouse.Writes);
    }

    [Fact]
    public async Task FailedLeaveIsReportedAndSecondAttemptDoesNotRetryHardware()
    {
        await Start();
        mouse.Seen = mouse.Seen with { Dpi = 1200 };
        var blocked = await client.PrepareLeaveAsync();
        Assert.False(blocked.Allowed);
        Assert.Contains("尚未确认恢复", blocked.BlockedReason);
        Assert.Equal("试验恢复", Assert.Single(blocked.Steps, s => !s.Succeeded).Name);
        Assert.Contains(blocked.Steps, s => s.Name == "显示回滚" && s.Succeeded);
        Assert.True((await client.PrepareLeaveAsync()).Allowed);
        Assert.NotNull(mouse.Saved!.Undo);
        Assert.Equal(1, mouse.Writes);
    }

    [Fact]
    public async Task RevokeEvenWhenUndoCannotBeVerified()
    {
        await Start();
        mouse.Disconnected = true;
        Assert.False((await client.ExecuteAsync(new RevokeExperimentalConsent(Id))).Success);
        Assert.Null(mouse.Saved!.Consent);
        Assert.NotNull(mouse.Saved.Undo);
        Assert.Equal(1, mouse.Writes);
    }

    [Theory]
    [InlineData("mismatch")]
    [InlineData("missing")]
    [InlineData("exception")]
    public async Task UnverifiedSetLocksUntilExplicitReadOnlyRetry(string failure)
    {
        await GrantNow();
        mouse.Ignore = failure == "mismatch";
        mouse.Lost = failure == "missing";
        mouse.Throw = failure == "exception";
        var reply = await client.ExecuteAsync(Change);
        Assert.Equal(Outcome.ReadbackMismatch, reply.Outcome);
        Assert.Contains("1600", reply.Message);
        Assert.Contains(mouse.Ignore ? "800" : "未知", reply.Message);
        Assert.True(State(reply.State).BlockedByFaultLock);
        Assert.Null(State(reply.State).PendingConfirm);
        Assert.False((await client.ExecuteAsync(Change)).Success);
        Assert.False((await client.ExecuteAsync(new RecoverExperimentalChange(Id, LogitechDpi))).Success);
        Assert.True((await client.ExecuteAsync(new DismissExperimentalRecovery(Id, LogitechDpi))).Success);
        Assert.True(State(await client.PullAsync()).BlockedByFaultLock);
        Assert.True((await client.ExecuteAsync(new RetryExperimentalRead(Id))).Success);
        Assert.False(State(client.Snapshot()).BlockedByFaultLock);
        Assert.Equal(1, mouse.Writes);
    }

    [Fact]
    public async Task FailedCompensationPersistsFault()
    {
        await Start();
        mouse.Ignore = true;
        clock.Advance(TimeSpan.FromSeconds(15));
        Assert.True(State(client.Snapshot()).BlockedByFaultLock);
        Assert.Equal(LogitechDpi, mouse.Saved!.Fault);
        Assert.Equal(2, mouse.Writes);
        clock.Advance(TimeSpan.FromSeconds(45));
        Assert.Equal(2, mouse.Writes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CrashLeavesNoticeOnlyUntilExplicitDecision(bool restore)
    {
        await GrantNow();
        Assert.True((await client.ExecuteAsync(Change with { Operation = LogitechPollingRate, Target = 500 })).Success);
        var after = new Mouse { Saved = mouse.Saved, Seen = mouse.Seen };
        var newClock = new FakeTimeProvider();
        using var restarted = new LiveControlledHubClient(controls, null, [], new ReadOnlySources(after))
            { ExperimentClock = newClock };
        var state = State(await restarted.PullAsync());
        Assert.Null(state.PendingConfirm);
        Assert.NotNull(state.RecoveryNotice);
        newClock.Advance(TimeSpan.FromMinutes(1));
        Assert.Empty(after.Packets);
        Assert.False((await restarted.ExecuteAsync(new RecoverExperimentalChange(Id, LogitechDpi))).Success);
        Assert.Equal(0, after.Writes);
        HubCommand choice = restore ? new RecoverExperimentalChange(Id, LogitechPollingRate)
            : new DismissExperimentalRecovery(Id, LogitechPollingRate);
        Assert.True((await restarted.ExecuteAsync(choice)).Success);
        Assert.Equal(restore ? 1 : 0, after.Writes);
        Assert.Equal(restore ? 1000 : 500, after.Seen.Hertz);
        Assert.Null(after.Saved!.Undo);
    }

    [Fact]
    public async Task FailedJournalWriteBlocksSet()
    {
        await GrantNow();
        mouse.FailSave = true;
        var reply = await client.ExecuteAsync(Change);
        Assert.False(reply.Success);
        Assert.True(State(reply.State).BlockedByFaultLock);
        Assert.Equal(0, mouse.Writes);
    }

    private sealed class Safety : IReadbackLockStore
    {
        public bool Active;
        public int Clears;
        public ImmutableHashSet<ReadbackLock> LoadLocks() =>
            Active ? [new(Id, CapabilityId.Dpi)] : [];
        public bool TryClear(ReadbackLock failure) { Clears++; return false; }
        public bool TryRecord(ReadbackLock failure) => throw new InvalidOperationException();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OrdinaryFaultBeforeGrantOrDuringCountdownIsNeverCleared(bool before)
    {
        var safety = new Safety { Active = before };
        using var local = Create(mouse, safety);
        await local.PullAsync();
        if (before)
        {
            Assert.False((await local.ExecuteAsync(Grant)).Success);
            Assert.Empty(mouse.Packets);
        }
        else
        {
            Assert.True((await local.ExecuteAsync(Grant)).Success);
            Assert.True((await local.ExecuteAsync(Change)).Success);
            safety.Active = true;
            clock.Advance(TimeSpan.FromSeconds(15));
            Assert.Equal(1, mouse.Writes);
            Assert.NotNull(State(local.Snapshot()).RecoveryNotice);
        }
        Assert.True(State(local.Snapshot()).BlockedByFaultLock);
        Assert.False((await local.ExecuteAsync(new RetryExperimentalRead(Id))).Success);
        Assert.Equal(0, safety.Clears);
    }

    [Fact]
    public async Task LostIdentityCannotBeResurrectedByCachedSlot()
    {
        await GrantNow();
        mouse.NoRegistry = true;
        Assert.True(State(await client.PullAsync()).RequiresReconsent);
        mouse.NoRegistry = false;
        Assert.False(State(await client.PullAsync()).Consented);
        Assert.False((await client.ExecuteAsync(Change)).Success);
        Assert.Empty(mouse.Packets);
    }

    [Fact]
    public async Task RealReplyShowsVerifiedValueAndRestoredValue()
    {
        await GrantNow();
        var applied = (await client.ExecuteAsync(Change)).State;
        Assert.Equal(1600, Assert.Single(applied.Devices[Id].Find<Dpi>()!.Stages));
        var p = State(applied).PendingConfirm!;
        var restored = await client.ExecuteAsync(new RevertExperimentalChange(Id, p.Operation, p.DeadlineUtc));
        Assert.Equal(800, Assert.Single(restored.State.Devices[Id].Find<Dpi>()!.Stages));
        Assert.Equal(Access.Read, restored.State.Devices[Id].Capabilities[CapabilityId.Dpi].Access);
    }

    [Fact]
    public async Task ExplicitRecoveryWillNotClobberExternalChangesAfterRestart()
    {
        await Start();
        var after = new Mouse { Saved = mouse.Saved, Seen = mouse.Seen with { Dpi = 1300 } };
        using var restarted = Create(after);
        await restarted.PullAsync();
        var reply = await restarted.ExecuteAsync(new RecoverExperimentalChange(Id, LogitechDpi));
        Assert.False(reply.Success);
        Assert.Equal("Unconfirmed", State(reply.State).NoticeCode);
        Assert.Equal<string>(["GET"], after.Packets);
        Assert.NotNull(after.Saved!.Undo);
    }

    public void Dispose() => rig.Dispose();
}
