using System.Diagnostics;
using System.Drawing;
using UniHub.SessionAgent;

namespace UniHub.Ipc.Tests;

public sealed class AgentTests
{
    [Theory]
    [InlineData(true, false, false, false, true, FullScreenKind.Exclusive)]
    [InlineData(true, false, false, false, false, FullScreenKind.Borderless)]
    [InlineData(true, false, false, true, false, FullScreenKind.None)]
    [InlineData(false, false, false, false, true, FullScreenKind.None)]
    [InlineData(true, true, false, false, true, FullScreenKind.None)]
    [InlineData(true, false, true, false, false, FullScreenKind.None)]
    public void FullscreenRequiresVisibleForegroundOnItsOwnMonitor(bool visible, bool minimized,
        bool shell, bool caption, bool d3d, FullScreenKind expected)
    {
        Rectangle monitor = new(-1920, 0, 1920, 1080);
        Assert.Equal(expected, FullScreenDetector.Classify(monitor, monitor, visible, minimized, shell, caption, d3d));
        Assert.Equal(FullScreenKind.None, FullScreenDetector.Classify(new(-1920, 0, 1920, 1040),
            monitor, visible, minimized, shell, caption, d3d));
    }

    [Fact]
    public void CanInstallAndRemoveOutOfContextHook()
    {
        using var monitor = new ForegroundMonitor();
        Assert.Equal(SessionEventKind.Foreground, monitor.Current().Kind);
    }

    [Fact]
    public void OnlyRegisteredManualActionsStartWithoutShellOrArguments()
    {
        List<ProcessStartInfo> started = [];
        var deck = new MacroDeck(() => true, started.Add);
        Assert.False(deck.Execute("macroDeck.calculator", ActionOrigin.Scene));
        Assert.False(deck.Execute("calc.exe", ActionOrigin.ManualButton));
        Assert.False(deck.Execute("macroDeck.calculator /x", ActionOrigin.ManualButton));
        Assert.False(deck.Execute("bad.ps1", ActionOrigin.ManualButton));
        Assert.False(new MacroDeck(() => false, started.Add).Execute("macroDeck.notepad", ActionOrigin.ManualButton));
        Assert.True(deck.Execute("macroDeck.calculator", ActionOrigin.ManualButton));
        var info = Assert.Single(started);
        Assert.Equal(Path.Combine(Environment.SystemDirectory, "calc.exe"), info.FileName);
        Assert.False(info.UseShellExecute);
        Assert.Empty(info.Arguments);
        Assert.Empty(info.ArgumentList);
    }
}
