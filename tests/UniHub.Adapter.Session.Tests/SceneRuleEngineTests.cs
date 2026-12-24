using UniHub.Ipc;
using UniHub.SessionAgent;

namespace UniHub.Adapter.Session.Tests;

public sealed class SceneRuleEngineTests
{
    private static readonly SessionReport Game = new(SessionEventKind.Foreground, 42, FullScreenKind.Borderless);

    [Fact]
    public void EntryAndExitPreserveActualFullscreenAndLatestBaseline()
    {
        var rules = new SceneRuleEngine(resolve: pid => pid == 42 ? "CS2.EXE" : "explorer");
        rules.ChangeSession(SessionEventKind.Ready);
        Assert.Equal(Game, rules.Observe(Game));
        Assert.True(rules.Competitive);
        Assert.Equal(2500, rules.Interval(1000));
        var desktop = new SessionReport(SessionEventKind.Foreground, 99);
        Assert.Equal(desktop, rules.Observe(desktop));
        Assert.False(rules.Competitive);
        Assert.Equal(1700, rules.Interval(1700));
    }

    [Fact]
    public void CustomListMatchesExactNamesAndDoesNotInventFullscreenOrRetainVanishedProcess()
    {
        string? name = "cs2";
        var rules = new SceneRuleEngine(["Example.exe"], _ => name);
        rules.ChangeSession(SessionEventKind.Ready);
        var windowed = Game with { FullScreen = FullScreenKind.None };
        rules.Observe(windowed);
        Assert.False(rules.Competitive);
        name = "ExampleLauncher";
        rules.Observe(windowed);
        Assert.False(rules.Competitive);
        name = "example";
        Assert.Equal(windowed, rules.Observe(windowed));
        Assert.True(rules.Competitive);
        name = null;
        rules.Observe(windowed);
        Assert.False(rules.Competitive);
    }

    [Theory]
    [InlineData(7, SessionEventKind.Locked)]
    [InlineData(2, SessionEventKind.SwitchedAway)]
    [InlineData(3, SessionEventKind.SwitchedAway)]
    [InlineData(4, SessionEventKind.SwitchedAway)]
    [InlineData(6, SessionEventKind.SwitchedAway)]
    public void LockDisconnectAndRemoteConnectStopSamplingUntilLocalUnlock(int reason, SessionEventKind kind)
    {
        int calls = 0;
        var rules = new SceneRuleEngine(resolve: _ => { calls++; return "cod"; });
        Assert.Null(rules.Observe(Game));
        rules.ChangeSession(SessionEventKind.Ready);
        rules.Observe(Game);
        Assert.True(rules.Competitive);
        Assert.Equal(kind, SceneRuleEngine.SessionSwitch(reason, true));
        rules.ChangeSession(kind);
        Assert.False(rules.Competitive);
        Assert.Null(rules.Observe(Game));
        Assert.Equal(1, calls);
        Assert.Equal(SessionEventKind.SwitchedAway, SceneRuleEngine.SessionSwitch(8, false));
        Assert.Equal(SessionEventKind.Ready, SceneRuleEngine.SessionSwitch(8, true));
        rules.ChangeSession(SessionEventKind.Ready);
        Assert.False(rules.Competitive);
        rules.Observe(Game);
        Assert.True(rules.Competitive);
    }
}
