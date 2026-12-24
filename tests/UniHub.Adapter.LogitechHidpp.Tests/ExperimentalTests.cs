using static UniHub.Shared.ExperimentalOperation;

namespace UniHub.Adapter.LogitechHidpp.Tests;

public sealed class ExperimentalTests
{
    static Receiver Mouse(ushort model = 0x4074) => new()
    {
        DeviceModel = model, Rate = 0x8060, Mask = 0x8B, Interval = 1
    };

    [Theory]
    [InlineData(0xC547, 0x4074, 1)]
    [InlineData(0xC08B, 0xC08B, 255)]
    public async Task IdentityIsBoundToUnitParentSlotAndVersion(ushort pid, ushort model, byte slot)
    {
        var peer = Mouse(model);
        var receiver = new ReadOnlyReceiver(pid);
        var s = Assert.Single(await receiver.ReadAsync(_ => true, _ => peer, default));
        Assert.Equal(0, peer.Writes);
        Assert.Equal(Access.Read, s.DpiAccess);
        var identity = Assert.IsType<ExperimentalIdentity>(s.Identity);
        var fp = identity.Fingerprint(pid, slot, "parent", "app");
        Assert.Equal(64, fp.DeviceIdentityHash.Length);
        Assert.NotEqual(fp, identity.Fingerprint(pid, slot, "other", "app"));
        Assert.NotEqual(fp, identity.Fingerprint(pid, 2, "parent", "app"));
        Assert.NotEqual(fp, identity.Fingerprint(pid, slot, "parent", "new"));
        Assert.All(peer.Requests.Where(r => r[2] == 8), r => Assert.Equal(2, r[3] >> 4));
    }

    [Theory]
    [InlineData(0xC547, 0xC08B)]
    [InlineData(0xC08B, 0x4074)]
    [InlineData(0xC547, 0xBEEF)]
    [InlineData(0xC548, 0x4074)]
    [InlineData(0xC52B, 0x4074)]
    public async Task ReceiverOrUnreviewedPairCannotAuthorize(ushort pid, ushort model)
    {
        var peer = Mouse(model);
        var result = await new ReadOnlyReceiver(pid).ExchangeAsync(pid == 0xC08B ? (byte)255 : (byte)1,
            () => true, () => peer, default, LogitechDpi, 800, 1600, _ => true);
        Assert.Null(result.State.Identity);
        Assert.Equal(0, peer.Writes);
    }

    [Theory]
    [InlineData("slot")]
    [InlineData("firmware")]
    [InlineData("unit")]
    [InlineData("onboard")]
    [InlineData("same")]
    [InlineData("changed")]
    [InlineData("consent")]
    public async Task RechecksBeforeSet(string failure)
    {
        var peer = failure == "onboard" ? new Receiver { DeviceModel = 0x4074, HostMode = false } : Mouse();
        if (failure == "slot") peer.Swap = true;
        if (failure == "firmware") peer.Version = 0;
        if (failure == "unit") peer.Unit = 0;
        if (failure == "changed") peer.Dpi = 1000;
        var result = await new ReadOnlyReceiver(0xC547).ExchangeAsync(1, () => true, () => peer, default,
            LogitechDpi, 800, failure == "same" ? 800 : 1600, _ => failure != "consent");
        Assert.NotEqual(Outcome.Applied, result.Outcome);
        Assert.Equal(0, peer.Writes);
        Assert.True(peer.Disposed);
    }

    [Theory]
    [InlineData(LogitechDpi, 800, 1600, 4, 3)]
    [InlineData(LogitechPollingRate, 1000, 500, 5, 2)]
    public async Task OnlyOneSetBetweenTwoIndependentGets(ExperimentalOperation op, int prior, int target,
        byte feature, int fn)
    {
        var peer = Mouse();
        var receiver = new ReadOnlyReceiver(0xC547);
        var result = await receiver.ExchangeAsync(1, () => true, () => peer, default, op, prior, target, _ => true);
        Assert.Equal(Outcome.Applied, result.Outcome);
        Assert.Equal(target, result.Actual);
        Assert.Equal(1, peer.Writes);
        var packets = peer.Requests.Where(r => r[2] == feature).Select(r => r[3] >> 4).ToArray();
        Assert.Equal<int>([fn - 1, fn, fn - 1], packets[^3..]);
        Assert.Equal(Access.Read, result.State.DpiAccess);
        Assert.Equal(Access.Read, result.State.RateAccess);
    }

    [Fact]
    public async Task ActiveManagerEvenBeforeOpeningSendsNothing()
    {
        var peer = Mouse();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new ReadOnlyReceiver(0xC547).ExchangeAsync(1, () => false, () => peer, default,
                LogitechDpi, 800, 1600, _ => true));
        Assert.Empty(peer.Requests);
    }

    [Fact]
    public async Task ManagerStartingDuringPreflightStopsFollowingReports()
    {
        var peer = Mouse();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new ReadOnlyReceiver(0xC547).ExchangeAsync(1, () => peer.Requests.Count < 5, () => peer, default,
                LogitechDpi, 800, 1600, _ => true));
        Assert.Equal(5, peer.Requests.Count);
        Assert.Equal(0, peer.Writes);
    }
}
