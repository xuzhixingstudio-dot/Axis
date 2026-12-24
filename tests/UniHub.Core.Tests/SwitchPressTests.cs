using System.Reflection;
using Press = (bool Live, decimal Mm, bool Actuated, decimal Anchor, bool Reset);

namespace UniHub.Core.Tests;

public sealed class SwitchPressTests
{
    // The test target is portable net10.0. Bind just the pure method from the solution build,
    // without starting WinUI or making the core project depend on the Windows UI.
    private delegate Press SamplePress(Press prior, Travel travel, bool rapid, decimal mm,
        bool foreground = true, bool start = false);
    private static readonly SamplePress Sample = LoadSample();
    private static readonly Travel Settings = new(1.5m, .1m, .2m, .15m, .15m);

    private static SamplePress LoadSample()
    {
        var output = new DirectoryInfo(AppContext.BaseDirectory);
        var configuration = output.Parent!.FullName;
        while (output != null && !File.Exists(Path.Combine(output.FullName, "UniHub.sln"))) output = output.Parent;
        Assert.NotNull(output);
        // The host output includes WinRT.Runtime, needed by the UI module initializer.
        // Mirror the actual bin/configuration tree, including isolated BaseOutputPath builds.
        var relative = Path.GetRelativePath(Path.Combine(output.FullName, "tests", "UniHub.Core.Tests"), configuration);
        var bin = Path.Combine(output.FullName, "src", "UniHub.Host", relative);
        var path = Assert.Single(Directory.GetDirectories(bin, "net*-windows*")
            .Select(folder => Path.Combine(folder, "win-x64", "UniHub.UI.dll")), File.Exists);
        var type = Assembly.LoadFrom(path).GetType("UniHub.UI.SwitchPress", throwOnError: true)!;
        return type.GetMethod("Sample")!.CreateDelegate<SamplePress>();
    }

    private static Press Start() => Sample(default, Settings, true, 0, start: true);

    [Fact]
    public void PausedRejectsMotionAndBackgroundStart()
    {
        Assert.Equal(default, Sample(default, Settings, true, 3));
        Assert.Equal(default, Sample(default, Settings, true, 3, foreground: false, start: true));
        Assert.Equal(default, Sample(default, Settings with { Actuation = .1m }, true, 3, start: true));
    }

    [Fact]
    public void FixedTriggerSwitchesOnlyAtTheConfiguredPoint()
    {
        var below = Sample(Start(), Settings, false, 1.499m);
        Assert.True(below.Live);
        Assert.False(below.Actuated);
        var down = Sample(below, Settings, false, 1.5m);
        Assert.True(down.Actuated);
        Assert.False(Sample(down, Settings, false, 1.499m).Actuated);
    }

    [Fact]
    public void DeadZonesLimitBothTravelAndRapidTriggerExtrema()
    {
        var bottom = Sample(Start(), Settings, true, 5);
        Assert.Equal(3.85m, bottom.Mm);
        Assert.Equal(3.85m, bottom.Anchor);
        Assert.True(Sample(bottom, Settings, true, 3.8m).Actuated);
        var top = Sample(bottom, Settings, true, .15m);
        Assert.Equal(0m, top.Mm);
        Assert.Equal(0m, top.Anchor);
        Assert.False(top.Actuated);
        Assert.False(Sample(top, Settings, true, .25m).Actuated);
        Assert.Equal(0m, Sample(top, Settings, true, -1).Mm);
    }

    [Fact]
    public void RapidTriggerUsesPeakForReleaseAndTroughForNextPress()
    {
        var down = Sample(Start(), Settings, true, 1.8m);
        var peak = Sample(down, Settings, true, 3);
        var held = Sample(peak, Settings, true, 2.801m);
        Assert.True(held.Actuated);
        var released = Sample(held, Settings, true, 2.8m);
        Assert.False(released.Actuated);
        Assert.True(released.Reset);
        var trough = Sample(released, Settings, true, .8m);
        var shortPress = Sample(trough, Settings, true, .899m);
        Assert.False(shortPress.Actuated);
        var again = Sample(shortPress, Settings, true, .9m);
        Assert.True(again.Actuated);
        Assert.False(again.Reset);
    }

    [Fact]
    public void LosingForegroundClearsStateAndFocusAloneCannotResume()
    {
        var down = Sample(Start(), Settings, true, 3);
        Assert.True(down.Actuated);
        var paused = Sample(down, Settings, true, 3, foreground: false);
        Assert.Equal(default, paused);
        Assert.Equal(default, Sample(paused, Settings, true, 3));
        Assert.Equal(Start(), Sample(paused, Settings, true, 3, start: true));
    }
}
