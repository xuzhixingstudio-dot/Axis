namespace UniHub.Adapter.LogitechHidpp.Tests;

public class DriverTests
{
    private static Driver Approved(Receiver peer) => new(Link.Usb, peer, (_, _) => true);

    [Theory]
    [InlineData(0xC547, Link.Lightspeed)]
    [InlineData(0xC54D, Link.Lightspeed)]
    [InlineData(0xC539, Link.Lightspeed)]
    [InlineData(0xC548, Link.Bolt)]
    [InlineData(0xC52B, Link.Unifying)]
    [InlineData(0xC08B, Link.Usb)]
    public void TransportLayoutAndIdentity(ushort product, Link link)
    {
        Assert.True(Probe.Matches(0x046D, product, 0xFF00, 7, 7));
        Assert.True(Probe.Matches(0x046D, product, 0xFF00, 20, 20));
        Assert.False(Probe.Matches(0x046D, product, 0xFF00, 7, 20));
        Assert.False(Probe.Matches(0x046D, product, 1, 7, 7));
        Assert.False(Probe.Matches(0x0451, 0xACE1, 0xFF00, 7, 7));
        Assert.Equal(link, Probe.Classify(product));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task PullUsesDiscoveredIndicesAndUtf8ByteOffsets(bool useLong, bool noSet)
    {
        var peer = new Receiver { LongRequests = useLong, NoSet = noSet, Sensors = 2 };
        peer.Replies.Enqueue([16, 1, 0, 0, 0, 0, 0]); // unrelated event
        using var driver = new Driver(Link.Usb, peer);
        var snapshot = Assert.Single(await driver.ScanAsync());
        Assert.Equal(new Version(4, 2), snapshot.Protocol);
        Assert.Equal(Receiver.Model, snapshot.Model);
        Assert.Equal(4, snapshot.Features[0x2201]);
        Assert.Equal(!noSet, snapshot.Features.ContainsKey(0xABCD));
        Assert.Equal(2, snapshot.Sensors.Length);
        Assert.Equal(800, snapshot.Sensors[1].Current);
        Assert.Equal(new Battery(50, true), snapshot.Power!.Battery);
        Assert.Equal(1000, snapshot.Polling!.Hz);
        Assert.Equal(Access.Read, snapshot.DpiAccess);
        Assert.Equal(Outcome.Locked, (await driver.WriteDpiAsync(snapshot, 0, 400)).Outcome);
        Assert.Equal(0, peer.Writes);
        Assert.All(peer.Requests, r => Assert.Equal(255, r[1]));
        Assert.Equal(new byte[] { 0, 16 }, peer.Requests.Where(r => r[2] == 3 && r[3] >> 4 == 1).Select(r => r[4]));
    }

    [Theory]
    [InlineData(0x1000, 80, null)]
    [InlineData(0x1001, null, 4096)]
    [InlineData(0x1004, null, null)]
    public async Task BatteryOnlyUsesSupportedUnits(ushort id, int? percent, int? mv)
    {
        using var driver = Approved(new Receiver { Battery = id, HasPercent = false });
        var power = (await driver.PullAsync(255)).Power!;
        Assert.Equal((id, percent, mv), (power.Feature, power.Percent, power.Millivolts));
    }

    [Fact]
    public async Task ScanSeparatesSleepingEmptyAndAwakeSlots()
    {
        var peer = new Receiver { SlotErrors = { [1] = 9, [2] = 8, [4] = 4, [5] = 1 } };
        using var driver = new Driver(Link.Bolt, peer, (slot, _) => slot == 6);
        var slots = await driver.ScanAsync();
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, slots.Select(s => s.DeviceIndex));
        Assert.Equal(new[] { Presence.SleepingOrUnreachable, Presence.Empty, Presence.Awake,
            Presence.SleepingOrUnreachable, Presence.Unsupported, Presence.Awake }, slots.Select(s => s.Presence));
        Assert.Equal(Error.ResourceError, slots[0].Error);
        Assert.Equal(Error.HostUnavailable, slots[3].Error);
        Assert.Equal(Access.Read, slots[2].RateAccess);
        Assert.Equal(Access.ReadWrite, slots[5].RateAccess);
        Assert.Equal(Outcome.Applied, (await driver.WriteRateAsync(slots[5], new(8000))).Outcome);
        Assert.Equal(6, peer.Requests[^2][1]);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => driver.PullAsync(255));
    }

    [Fact]
    public async Task DpiRejectsUnpulledStaleForgedOrUnsupportedTargetsThenVerifiesWithGet()
    {
        var peer = new Receiver { Sensors = 2 };
        using var driver = Approved(peer);
        var fake = new Snapshot(255, Presence.Awake) { DpiAccess = Access.ReadWrite };
        Assert.Equal(Outcome.Locked, (await driver.WriteDpiAsync(fake, 0, 800)).Outcome);
        var old = await driver.PullAsync(255);
        var state = await driver.PullAsync(255);
        Assert.Equal(Outcome.Locked, (await driver.WriteDpiAsync(old, 0, 400)).Outcome);
        Assert.Equal(Outcome.Locked, (await driver.WriteDpiAsync(state with { }, 0, 400)).Outcome);
        Assert.Equal(Outcome.Invalid, (await driver.WriteDpiAsync(state, 2, 400)).Outcome);
        Assert.Equal(Outcome.Invalid, (await driver.WriteDpiAsync(state, 1, 425)).Outcome);
        Assert.Equal(Outcome.Invalid, (await driver.WriteDpiAsync(state, 0, 25650)).Outcome);
        var result = await driver.WriteDpiAsync(state, 1, 1600);
        Assert.Equal(Outcome.Applied, result.Outcome);
        Assert.Equal(1600, result.Actual);
        Assert.Equal(1600, result.State.Sensors[1].Current);
        Assert.Equal(1, peer.Writes);
        Assert.Equal(new byte[] { 1, 6, 64 }, peer.Requests[^2][4..]);
        Assert.Equal(3, peer.Requests[^2][3] >> 4);
        Assert.Equal(2, peer.Requests[^1][3] >> 4);
        Assert.Equal(1, peer.Requests[^1][4]);
    }

    [Fact]
    public async Task DpiMismatchPersistsAcrossPollingUntilSuccessfulExplicitRead()
    {
        var peer = new Receiver { IgnoreWrites = true };
        using var driver = Approved(peer);
        var result = await driver.WriteDpiAsync(await driver.PullAsync(255), 0, 1600);
        Assert.Equal(Outcome.ReadbackMismatch, result.Outcome);
        Assert.Equal(800, result.Actual);
        Assert.Contains("1600", result.State.Warning);
        Assert.Contains("800", result.State.Warning);
        Assert.Equal(Access.ReadWrite, result.State.RateAccess);
        var polled = await driver.PullAsync(255);
        Assert.Equal(Access.Read, polled.DpiAccess);
        Assert.Equal(Outcome.Locked, (await driver.WriteDpiAsync(polled, 0, 1600)).Outcome);
        peer.SlotErrors[255] = 9;
        Assert.Equal(Presence.SleepingOrUnreachable, (await driver.RetryAsync(255, CapabilityId.Dpi)).Presence);
        peer.SlotErrors.Clear();
        Assert.Equal(Access.Read, (await driver.PullAsync(255)).DpiAccess);
        peer.IgnoreWrites = false;
        var fresh = await driver.RetryAsync(255, CapabilityId.Dpi);
        Assert.Null(fresh.Warning);
        Assert.Equal(1, peer.Writes);
        Assert.Equal(Outcome.Applied, (await driver.WriteDpiAsync(fresh, 0, 1600)).Outcome);
    }

    [Theory]
    [InlineData(0x8060, 0x8B, 1, 250, 4, 2)]
    [InlineData(0x8061, 0x48, 3, 8000, 6, 3)]
    public async Task RatesUseCorrectMaskFunctionAndWireCode(ushort feature, byte mask, byte current,
        int target, byte code, int set)
    {
        var peer = new Receiver { Rate = feature, Mask = mask, Interval = current };
        using var driver = Approved(peer);
        var state = await driver.PullAsync(255);
        Assert.Equal(Outcome.Invalid, (await driver.WriteRateAsync(state, new(2000))).Outcome);
        var result = await driver.WriteRateAsync(state, new(target));
        Assert.Equal(Outcome.Applied, result.Outcome);
        Assert.Equal(target, result.State.Polling!.Hz);
        Assert.Equal(code, peer.Requests[^2][4]);
        Assert.Equal(set, peer.Requests[^2][3] >> 4);
        Assert.Equal(set - 1, peer.Requests[^1][3] >> 4);
        Assert.Equal(1, peer.Writes);
    }

    [Fact]
    public async Task RateMismatchOnlyDowngradesRate()
    {
        var peer = new Receiver { IgnoreWrites = true };
        using var driver = Approved(peer);
        var result = await driver.WriteRateAsync(await driver.PullAsync(255), new(8000));
        Assert.Equal(Outcome.ReadbackMismatch, result.Outcome);
        Assert.Equal(1000, result.Actual);
        Assert.Equal(Access.Read, result.State.RateAccess);
        Assert.Equal(Access.ReadWrite, result.State.DpiAccess);
        Assert.Equal(Access.Read, (await driver.RetryAsync(255, CapabilityId.Dpi)).RateAccess);
        Assert.Equal(Access.ReadWrite, (await driver.RetryAsync(255, CapabilityId.PollingRate)).RateAccess);
    }

    [Fact]
    public async Task TimeoutAfterSetInvalidatesBaselineAndDoesNotRepeatWrite()
    {
        var peer = new Receiver { LoseReadback = true };
        using var driver = Approved(peer);
        var state = await driver.PullAsync(255);
        var result = await driver.WriteDpiAsync(state, 0, 1600);
        Assert.Equal(Outcome.Disconnected, result.Outcome);
        Assert.Null(result.Actual);
        Assert.Contains("1600", result.State.Warning);
        Assert.Equal(Outcome.Locked, (await driver.WriteDpiAsync(state, 0, 400)).Outcome);
        Assert.Equal(Access.Read, (await driver.PullAsync(255)).DpiAccess);
        Assert.Equal(1, peer.Writes);
    }

    [Fact]
    public async Task ExternalChangeOrRemappingStopsWrite()
    {
        var peer = new Receiver();
        using var driver = Approved(peer);
        var state = await driver.PullAsync(255);
        peer.Dpi = 400;
        var conflict = await driver.WriteDpiAsync(state, 0, 1600);
        Assert.Equal(Outcome.Locked, conflict.Outcome);
        Assert.Equal(400, conflict.Actual);
        peer.ChangedIndex = true;
        Assert.Equal(Outcome.Disconnected, (await driver.WriteDpiAsync(conflict.State, 0, 1600)).Outcome);
        Assert.Equal(0, peer.Writes);
    }

    [Fact]
    public async Task ReleaseInterruptsOutstandingReadAndDoesNotReopen()
    {
        var peer = new Receiver { Block = true };
        using var driver = Approved(peer);
        var read = driver.PullAsync(255);
        await peer.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(2));
        driver.Release();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
        Assert.True(peer.Disposed);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => driver.PullAsync(255));
        Assert.Single(peer.Requests);
    }

    [Fact]
    public async Task ReservedIndexNeverDispatched()
    {
        var peer = new Receiver { BadSet = true };
        using var driver = Approved(peer);
        Assert.Equal(Presence.Failed, (await driver.PullAsync(255)).Presence);
        Assert.All(peer.Requests, r => Assert.Equal(0, r[2]));
    }

    [Fact]
    public async Task UnrecognizedRateRetainsBatteryAndDpi()
    {
        using var driver = Approved(new Receiver { Interval = 7 });
        var state = await driver.PullAsync(255);
        Assert.Equal(Presence.Awake, state.Presence);
        Assert.Equal(50, state.Power!.Percent);
        Assert.Null(state.Polling);
        Assert.Equal(Access.Read, state.RateAccess);
        Assert.Equal(Access.ReadWrite, state.DpiAccess);
        Assert.Contains("PollingRate", state.Warning);
    }

    [Fact]
    public async Task RevokedPermissionAndChangedMaskPreventSet()
    {
        var peer = new Receiver();
        bool allowed = true;
        using var driver = new Driver(Link.Usb, peer, (_, _) => allowed);
        var state = await driver.PullAsync(255);
        allowed = false;
        Assert.Equal(Outcome.Locked, (await driver.WriteRateAsync(state, new(8000))).Outcome);
        allowed = true;
        peer.Mask = 8;
        var result = await driver.WriteRateAsync(state, new(8000));
        Assert.Equal(Outcome.Invalid, result.Outcome);
        Assert.Equal(1000, Assert.Single(result.State.Polling!.Options));
        Assert.Equal(0, peer.Writes);
    }

    [Fact]
    public async Task SleepInvalidatesOldSnapshotEvenAfterWake()
    {
        var peer = new Receiver();
        using var driver = Approved(peer);
        var old = await driver.PullAsync(255);
        peer.SlotErrors[255] = 9;
        var sleeping = await driver.PullAsync(255);
        Assert.Empty(sleeping.Sensors);
        Assert.Null(sleeping.Power);
        peer.SlotErrors.Clear();
        Assert.Equal(Outcome.Locked, (await driver.WriteDpiAsync(old, 0, 400)).Outcome);
        Assert.Equal(0, peer.Writes);
    }
}
