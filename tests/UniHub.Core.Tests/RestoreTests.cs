using System.Collections.Immutable;

namespace UniHub.Core.Tests;

public sealed class RestoreTests : HubTest
{
    [Fact]
    public void ConfirmedHdrRoundTripDoesNotRestartDisplayPreview()
    {
        var original = Get<DisplayTopology>("displays").Layout;
        Put("displays", new SetHdr("desktop", true));
        Run(new ResolveDisplay(true));
        Put("displays", new SetHdr("desktop", false));
        Run(new ResolveDisplay(true));

        Assert.Null(Run(new RestoreBaseline()).State.DisplayConfirmationDeadline);
        Put("displays", new SetLayout(original with { Screens = original.Screens.Reverse().ToImmutableDictionary() }));
        Assert.Null(State.DisplayConfirmationDeadline);
    }

    [Fact]
    public void EqualPeripheralValuesNeedNoWritesUnderMaintenance()
    {
        Run(new RestoreBaseline()); // Align the monitor's initial brightness with its baseline.
        var rgb = Get<Rgb>("he");
        Put("he", new SetRgb(rgb.Colors.SetItem(Zone.Main, rgb.Palette[2]), 60));
        Put("he", new SetRgb(rgb.Colors.Reverse().ToImmutableDictionary(), rgb.Brightness));

        var dpi = Get<Dpi>("mouse");
        Put("mouse", new SetDpi(dpi.Stages.SetItem(0, 500), 0));
        Put("mouse", new SetDpi(dpi.Stages.ToArray().ToImmutableArray(), dpi.ActiveIndex));

        var eq = Get<Eq>("headset");
        Put("headset", new SetEq(eq.Bands.Reverse().ToImmutableArray()));
        Put("headset", new SetEq(eq.Bands.ToArray().ToImmutableArray()));

        var remap = Get<OnboardRemap>("he");
        Put("he", new SetRemap(remap.Bindings.Add(new(0, Key.A), Key.Left), true));
        var bindings = remap.Bindings.WithComparers(
            EqualityComparer<LayerKey>.Create((a, b) => a == b, k => k.GetHashCode()));
        Put("he", new SetRemap(bindings, remap.LockWin));

        var trigger = Get<RapidTrigger>("he").Settings;
        Put("he", new ApplyTrigger(trigger with { Keys = trigger.Keys.Add(Key.W, trigger.Default) }));
        // A distinct comparer keeps the empty dictionary from sharing the baseline singleton.
        var keys = trigger.Keys.WithComparers(EqualityComparer<Key>.Create((a, b) => a == b, k => (int)k));
        Put("he", new ApplyTrigger(trigger with { Keys = keys }));

        Run(new SetMaintenance(true));
        Assert.Empty(Run(new RestoreBaseline()).Skipped);
    }
}
