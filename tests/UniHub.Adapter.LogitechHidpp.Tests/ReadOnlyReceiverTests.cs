namespace UniHub.Adapter.LogitechHidpp.Tests;

public class ReadOnlyReceiverTests
{
    [Fact]
    public async Task FirstPollTargetsOneSlotAndOnlyReadFunctions()
    {
        var peer = new Receiver();
        var item = Assert.Single(await new ReadOnlyReceiver(0xC547).ReadAsync(_ => true, _ => peer, default));
        Assert.All(peer.Requests, r => Assert.Equal(1, r[1]));
        Assert.DoesNotContain(peer.Requests, r => r[2] == 2);
        Assert.True(peer.Disposed);
        Assert.Equal(0, peer.Writes);
        Assert.Equal(DeviceCategory.Pointer, item.Category);
        Assert.Equal(Receiver.Model, item.Model);
        Assert.Equal(new Battery(50, true), item.Power!.Battery);
        Assert.Equal(800, item.Sensors[0].Current);
        Assert.Equal(1000, item.Polling!.Hz);
        Assert.Equal(Access.Read, item.DpiAccess);
        Assert.Equal(Access.Read, item.RateAccess);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    public async Task SleepingAndEmptySlotsAreBackedOff(byte error)
    {
        long time = 1;
        var receiver = new ReadOnlyReceiver(0xC548) { Clock = () => time };
        for (byte slot = 1; slot <= 6; slot++)
        {
            var peer = new Receiver { SlotErrors = { [slot] = error } };
            Assert.Empty(await receiver.ReadAsync(_ => true, _ => peer, default));
            Assert.Equal(slot, Assert.Single(peer.Requests)[1]);
            Assert.True(peer.Disposed);
        }
        time += 59_999;
        Assert.Empty(await receiver.ReadAsync(_ => true, _ => throw new InvalidOperationException(), default));
        time++;
        var awake = new Receiver();
        Assert.Equal(1, Assert.Single(await receiver.ReadAsync(_ => true, _ => awake, default)).DeviceIndex);
    }

    [Fact]
    public async Task ConfirmedSlotPrecedesUnknownSlotsWhenRefreshIsDue()
    {
        long time = 100;
        var receiver = new ReadOnlyReceiver(0xC52B) { Clock = () => time };
        await receiver.ReadAsync(_ => true, _ => new Receiver { SlotErrors = { [1] = 9 } }, default);
        await receiver.ReadAsync(_ => true, _ => new Receiver(), default);
        time += 60_000;
        var peer = new Receiver();
        await receiver.ReadAsync(_ => true, _ => peer, default);
        Assert.All(peer.Requests, packet => Assert.Equal(2, packet[1]));
    }

    [Fact]
    public async Task CachedBatteryNeverReopensBeforeSixtySeconds()
    {
        long time = 1;
        var receiver = new ReadOnlyReceiver(0xC08B) { Clock = () => time };
        await receiver.ReadAsync(_ => true, _ => new Receiver(), default);
        time += 59_999;
        var cached = await receiver.ReadAsync(_ => true, _ => throw new InvalidOperationException(), default);
        Assert.Equal(50, Assert.Single(cached).Power!.Percent);
        time++;
        var next = new Receiver { Battery = 0x1000 };
        Assert.Equal(80, Assert.Single(await receiver.ReadAsync(_ => true, _ => next, default)).Power!.Percent);
        Assert.Single(next.Requests, r => r[2] == 1);
        Assert.True(next.Disposed);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task WrongReplyAbortsWithoutConsumingQueuedGoodReply(int error)
    {
        var peer = new Receiver();
        var mismatch = new byte[] { 16, 255, 0, 0, 0, 0, 0 };
        mismatch[error == 4 ? 0 : error] = 1;
        peer.Replies.Enqueue(mismatch);
        Assert.Empty(await new ReadOnlyReceiver(0xC08B).ReadAsync(_ => true, _ => peer, default));
        Assert.Single(peer.Requests);
        Assert.Single(peer.Replies);
        Assert.True(peer.Disposed);
    }

    [Fact]
    public async Task RevocationBetweenPacketsDisposesAndStopsDiscovery()
    {
        var peer = new Receiver();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ReadOnlyReceiver(0xC547)
            .ReadAsync(_ => peer.Requests.Count == 0, _ => peer, default));
        Assert.Single(peer.Requests);
        Assert.True(peer.Disposed);
    }

    [Fact]
    public async Task ReceiverBudgetCancelsThePendingReadAndClosesChannel()
    {
        var receiver = new ReadOnlyReceiver(0xC547) { Budget = TimeSpan.FromMilliseconds(80) };
        var peer = new Receiver { Block = true };
        var work = receiver.ReadAsync(_ => true, _ => peer, default);
        await peer.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => work.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.True(peer.Disposed);
        Assert.Single(peer.Requests);
    }

    [Fact]
    public async Task OneInFlightAndDifferentReceiverCanProceed()
    {
        var a = new ReadOnlyReceiver(0xC547);
        var b = new ReadOnlyReceiver(0xC547);
        using var cancel = new CancellationTokenSource();
        var waiting = new Receiver { Block = true };
        var first = a.ReadAsync(_ => true, _ => waiting, cancel.Token);
        await waiting.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var second = new Receiver();
        var queued = a.ReadAsync(_ => true, _ => second, default);
        Assert.Single(await b.ReadAsync(_ => true, _ => new Receiver(), default));
        Assert.Empty(second.Requests);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.True(waiting.Disposed);
        Assert.Equal(2, Assert.Single(await queued).DeviceIndex);
        Assert.True(second.Disposed);
    }

    [Fact]
    public async Task AnotherSlotsTimeoutDoesNotHideAnOnlineMouse()
    {
        var receiver = new ReadOnlyReceiver(0xC547) { Budget = TimeSpan.FromMilliseconds(100) };
        await receiver.ReadAsync(_ => true, _ => new Receiver(), default);
        var peer = new Receiver { Block = true };
        var state = await receiver.ReadAsync(_ => true, _ => peer, default);
        Assert.Equal(2, Assert.Single(peer.Requests)[1]);
        Assert.True(peer.Disposed);
        Assert.Equal(1, Assert.Single(state).DeviceIndex);
    }

    private sealed class Pending : MemoryStream
    {
        public bool Reading, Cancelled;
        public override async ValueTask<int> ReadAsync(Memory<byte> bytes, CancellationToken token = default)
        {
            Reading = true;
            try { await Task.Delay(Timeout.Infinite, token); return 0; }
            finally { Reading = false; Cancelled = token.IsCancellationRequested; }
        }
    }

    [Fact]
    public async Task CancelReachesAndDrainsBothPendingReadsBeforeReturn()
    {
        using var stop = new CancellationTokenSource();
        using var shortPipe = new Pending();
        using var longPipe = new Pending();
        var task = WindowsReports.ReceiveAsync(shortPipe, longPipe, stop.Token).AsTask();
        Assert.True(shortPipe.Reading && longPipe.Reading);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.False(shortPipe.Reading || longPipe.Reading);
        Assert.True(shortPipe.Cancelled && longPipe.Cancelled);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SuccessfulReplyAlsoDrainsOtherCollection(bool useLong)
    {
        using var waiting = new Pending();
        using var reply = new MemoryStream(new byte[useLong ? 20 : 7]);
        var bytes = await WindowsReports.ReceiveAsync(useLong ? waiting : reply, useLong ? reply : waiting, default);
        Assert.Equal(reply.Length, bytes.Length);
        Assert.False(waiting.Reading);
        Assert.True(waiting.Cancelled);
    }

    [Fact]
    public async Task TwoSimultaneousReportsCannotBeMistakenForOneReply()
    {
        using var a = new MemoryStream(new byte[7]);
        using var b = new MemoryStream(new byte[20]);
        await Assert.ThrowsAsync<IOException>(() => WindowsReports.ReceiveAsync(a, b, default).AsTask());
    }
}
