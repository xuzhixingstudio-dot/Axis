using System.Collections.Immutable;
using Microsoft.Extensions.Time.Testing;
using UniHub.Adapter.WindowsDisplay;
using UniHub.Ipc;
using UniHub.SessionAgent;
using UniHub.Transport;

namespace UniHub.Adapter.Session.Tests;

public sealed class DisplayLeaveTests
{
    private static readonly Layout Desktop = new("panel",
        ImmutableDictionary<string, ScreenState>.Empty.Add("panel", new(true, false)));
    private static readonly Layout Game = Desktop with { Screens = Desktop.Screens.SetItem("panel", new(true, true)) };
    private static DisplayTopology Topology(Layout layout) => new([new("panel", "panel", 1920, 1080, 60, true)], layout);

    [Fact]
    public void FailedRollbackRetainsOwnerAndAllowsRetryEvenWhenLocked()
    {
        bool unlocked = true, fail = true;
        var layout = Desktop;
        using var host = new DisplayHost(new DisplayPreview(() => Topology(layout), next => layout = next,
            () => () => layout = fail ? throw new IOException() : Desktop, new FakeTimeProvider()), () => unlocked);
        var owner = Guid.NewGuid();
        Assert.True(host.Execute(new(owner, PreviewAction.Begin, Game)).Accepted);
        unlocked = false;
        Assert.Equal(new(false, null, true), host.Execute(new(owner, PreviewAction.Restore)));
        Assert.False(host.Execute(new(Guid.NewGuid(), PreviewAction.Restore)).Accepted);
        Assert.Same(Game, layout);
        fail = false;
        Assert.Equal(new(true, null, false), host.Execute(new(owner, PreviewAction.Restore)));
        Assert.Same(Desktop, layout);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AgentRejectsSilentRollbackFailureOrStillPendingDeadline(bool failed)
    {
        using var host = new DisplayHost(new Unresolved(failed), () => true);
        var owner = Guid.NewGuid();
        Assert.True(host.Execute(new(owner, PreviewAction.Begin, Game)).Accepted);
        var result = host.Execute(new(owner, PreviewAction.Restore));
        Assert.False(result.Accepted);
        Assert.Equal(failed, result.Failed);
        Assert.Equal(!failed, result.Deadline.HasValue);
    }

    private sealed class Unresolved(bool failed) : IDisplayPreview
    {
        public DateTimeOffset? Deadline { get; private set; }
        public bool RollbackFailed { get; private set; }
        public DisplayTopology Read() => Topology(Desktop);
        public void Preview(Layout layout) => Deadline = DateTimeOffset.UtcNow.AddSeconds(15);
        public bool Confirm() => false;
        public void Rollback()
        {
            RollbackFailed = failed;
            if (failed) Deadline = null;
        }
        public void Dispose() { }
    }

    [Fact]
    public void AgentRetainsIndependentTimerWhenHostOnlyQueriesStatus()
    {
        var clock = new FakeTimeProvider();
        var layout = Desktop;
        using var host = new DisplayHost(new DisplayPreview(() => Topology(layout), next => layout = next,
            () => () => layout = Desktop, clock), () => true);
        var owner = Guid.NewGuid();
        var begin = host.Execute(new(owner, PreviewAction.Begin, Game));
        clock.Advance(TimeSpan.FromSeconds(14));
        Assert.Equal(begin, host.Execute(new(owner, PreviewAction.Status)));
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(new(true, null, false), host.Execute(new(owner, PreviewAction.Status)));
        Assert.Same(Desktop, layout);
    }
}
