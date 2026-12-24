namespace UniHub.Adapter.QmkVia.Tests;

public class ReadOnlyKeyboardTests
{
    private sealed class Reports : MemoryStream
    {
        internal readonly List<byte> Commands = [];
        internal bool Closed, Cancelled;
        internal byte Version = 12, Layers = 4;
        internal bool Wrong, Short, Block;
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> bytes, CancellationToken token = default)
        {
            Assert.True(token.CanBeCanceled);
            Assert.Equal(33, bytes.Length);
            Assert.Equal(0, bytes.Span[0]);
            Assert.False(bytes.Span[2..].ContainsAnyExcept((byte)0));
            Commands.Add(bytes.Span[1]);
            return ValueTask.CompletedTask;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> bytes, CancellationToken token = default)
        {
            Assert.True(token.CanBeCanceled);
            if (Block)
            {
                try { await Task.Delay(Timeout.Infinite, token); }
                catch (OperationCanceledException) { Cancelled = true; throw; }
            }
            bytes.Span[1] = Wrong ? (byte)0xFF : Commands[^1];
            if (Commands[^1] == 1) bytes.Span[3] = Version;
            else bytes.Span[2] = Layers;
            return Short ? 32 : 33;
        }

        protected override void Dispose(bool disposing) { Closed = true; base.Dispose(disposing); }
    }

    [Theory]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    public async Task ExactlyTwoQueriesNoKeysMacrosOrEeprom(byte version)
    {
        var peer = new Reports { Version = version };
        var state = await ReadOnlyKeyboard.ReadAsync(() => peer, () => true, default);
        Assert.Equal(new byte[] { 1, 17 }, peer.Commands);
        Assert.Equal(version, state.Version);
        Assert.Equal(4, state.Layers);
        Assert.Empty(state.Keycodes);
        Assert.Null(state.Lights);
        Assert.True(peer.Closed);
    }

    [Theory]
    [InlineData("version")]
    [InlineData("short")]
    [InlineData("wrong")]
    [InlineData("layers")]
    public async Task NoRetryOrPartialSummary(string invalid)
    {
        var peer = new Reports { Version = invalid == "version" ? (byte)13 : (byte)12,
            Short = invalid == "short", Wrong = invalid == "wrong", Layers = 0 };
        var error = await Record.ExceptionAsync(() => ReadOnlyKeyboard.ReadAsync(() => peer, () => true, default));
        Assert.True(error is IOException or NotSupportedException or InvalidDataException);
        Assert.Equal(invalid == "layers" ? 2 : 1, peer.Commands.Count);
        Assert.True(peer.Closed);
    }

    [Fact]
    public async Task ConflictAfterVersionPreventsSecondQuery()
    {
        var peer = new Reports();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ReadOnlyKeyboard.ReadAsync(() => peer, () => peer.Commands.Count == 0, default));
        Assert.Equal(1, Assert.Single(peer.Commands));
        Assert.True(peer.Closed);
    }

    [Fact]
    public async Task CancellationReachesStreamAndDisposes()
    {
        var peer = new Reports { Block = true };
        using var stop = new CancellationTokenSource();
        var task = ReadOnlyKeyboard.ReadAsync(() => peer, () => true, stop.Token);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.True(peer.Cancelled);
        Assert.True(peer.Closed);
        Assert.Single(peer.Commands);
    }
}
