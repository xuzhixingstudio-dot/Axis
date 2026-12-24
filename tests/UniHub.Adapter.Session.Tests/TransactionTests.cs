using Microsoft.Extensions.Time.Testing;
using UniHub.Adapter.WindowsDisplay;

namespace UniHub.Adapter.Session.Tests;

public sealed class TransactionTests
{
    private readonly FakeTimeProvider clock = new();
    private string state = "desktop";
    private readonly List<string> writes = [];

    private DisplayTransaction<string> Create() => new(() => state, next =>
    {
        state = next;
        writes.Add(next);
    }, clock);

    [Fact]
    public void ConfirmCancelsTimerAndNextPreviewUsesConfirmedBaseline()
    {
        using var transaction = Create();
        transaction.Preview("tv");
        clock.Advance(TimeSpan.FromMilliseconds(14999));
        Assert.True(transaction.Confirm());
        Assert.Null(transaction.Deadline);
        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal("tv", state);
        transaction.Preview("hdr");
        transaction.Rollback();
        Assert.Equal(["tv", "hdr", "tv"], writes);
    }

    [Fact]
    public void ManualRollbackRunsExactlyOnce()
    {
        using var transaction = Create();
        transaction.Preview("tv");
        transaction.Rollback();
        transaction.Rollback();
        Assert.False(transaction.Confirm());
        Assert.Null(transaction.Deadline);
        clock.Advance(TimeSpan.FromSeconds(16));
        Assert.Equal(["tv", "desktop"], writes);
    }

    [Fact]
    public void UnconfirmedPreviewExpiresAtExactlyFifteenSeconds()
    {
        using var transaction = Create();
        transaction.Preview("hdr");
        Assert.Equal(clock.GetUtcNow().AddSeconds(15), transaction.Deadline);
        clock.Advance(TimeSpan.FromMilliseconds(14999));
        Assert.Equal("hdr", state);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal("desktop", state);
        Assert.False(transaction.Confirm());
        Assert.Null(transaction.Deadline);
    }

    [Fact]
    public void ConsecutivePreviewsRenewDeadlineButKeepInitialBaseline()
    {
        using var transaction = Create();
        transaction.Preview("tv");
        clock.Advance(TimeSpan.FromSeconds(12));
        transaction.Preview("hdr");
        clock.Advance(TimeSpan.FromSeconds(14));
        Assert.Equal("hdr", state);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(["tv", "hdr", "desktop"], writes);
    }

    [Fact]
    public void DisposalCancelsPendingPreview()
    {
        var transaction = Create();
        transaction.Preview("tv");
        transaction.Dispose();
        Assert.Throws<ObjectDisposedException>(() => transaction.Preview("hdr"));
        clock.Advance(TimeSpan.FromSeconds(16));
        Assert.Equal(["tv", "desktop"], writes);
    }

    [Fact]
    public void PartialApplyRestoresOriginalImmediately()
    {
        using var transaction = new DisplayTransaction<string>(() => state, value =>
        {
            state = value;
            if (value == "tv") throw new IOException();
        }, clock);
        Assert.Throws<IOException>(() => transaction.Preview("tv"));
        Assert.Equal("desktop", state);
        Assert.Null(transaction.Deadline);
    }

    [Fact]
    public void FailedTimeoutRollbackRemainsObservableAndRetryable()
    {
        bool disconnected = true;
        using var transaction = new DisplayTransaction<string>(() => state, value =>
        {
            if (value == "desktop" && disconnected) throw new IOException();
            state = value;
        }, clock);
        transaction.Preview("hdr");
        clock.Advance(TimeSpan.FromSeconds(15));
        Assert.IsType<IOException>(transaction.RollbackError);
        Assert.False(transaction.Confirm());
        Assert.Throws<InvalidOperationException>(() => transaction.Preview("tv"));
        disconnected = false;
        transaction.Rollback();
        Assert.Null(transaction.RollbackError);
        Assert.Equal("desktop", state);
    }
}
