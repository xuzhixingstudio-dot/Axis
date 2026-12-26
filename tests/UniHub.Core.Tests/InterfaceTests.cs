using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using UniHub.UI;

namespace UniHub.Core.Tests;

/// <summary>Incremental updates, the write queue, undo and the shared templates. All of it runs without WinUI.</summary>
public sealed class InterfaceTests : IDisposable
{
    readonly MockHubClient client = new();
    public void Dispose() => client.Dispose();
    HubSnapshot State => client.PullAsync().Result;

    // ---- Binder ----

    [Fact]
    public void BindingsWriteOnlyChangesAndRegionsKeepUntouchedParts()
    {
        var binder = new Binder();
        int value = 1, key = 1, applied = 0, built = 0, inner = 0;
        binder.Bind(() => value, _ => applied++);
        binder.Region(() => key, () => { built++; binder.Bind(() => value, _ => inner++); });
        Assert.Equal((1, 1, 1), (applied, built, inner));
        binder.Refresh();
        Assert.Equal((1, 1, 1), (applied, built, inner));
        value = 2;
        binder.Refresh();
        Assert.Equal((2, 1, 2), (applied, built, inner));
        key = 2;
        binder.Refresh();
        // The old part is gone together with its bindings, so the value is applied once and not twice.
        Assert.Equal((2, 2, 3), (applied, built, inner));
        value = 3;
        binder.Refresh();
        Assert.Equal((3, 2, 4), (applied, built, inner));
        Assert.Equal(2, binder.Rebuilt);
    }

    [Fact]
    public void NothingIsRebuiltUnderADrag()
    {
        var binder = new Binder();
        int key = 1, live = 0, built = 0;
        bool held = false;
        var shown = new List<int>();
        binder.Region(() => key, () => built++);
        binder.Bind(() => live, shown.Add);
        binder.Bind(() => live, _ => Assert.False(held), held: () => held);
        (key, live, held) = (2, 5, true);
        binder.Refresh(structural: false);
        Assert.Equal(1, built);
        Assert.Equal([0, 5], shown);
        held = false;
        binder.Refresh();
        Assert.Equal(2, built);
    }

    [Fact]
    public void RequestedValuesStayUntilTheDeviceAnswersAndThenSnapToTheReadback()
    {
        var binder = new Binder();
        int hardware = 40, knob = 0;
        bool pending = false;
        binder.Bind(() => hardware, v => knob = v, lane: "device");
        // The user asks for 80. Pulls that arrive meanwhile still carry 40 and must not move the knob.
        (knob, pending) = (80, true);
        binder.Refresh(pending: _ => pending);
        Assert.Equal(80, knob);
        // Refused: the snapshot never changed, yet the knob has to come back.
        pending = false;
        binder.Refresh(pending: _ => pending, settled: "device");
        Assert.Equal(40, knob);
        // Another device settling leaves it alone.
        knob = 80;
        binder.Refresh(settled: "other");
        Assert.Equal(80, knob);
        binder.Refresh(settled: WriteQueue.Everything);
        Assert.Equal(40, knob);
    }

    [Fact]
    public void AValueSettledDuringADragIsAppliedAfterwards()
    {
        var binder = new Binder();
        int knob = 0;
        bool held = false;
        binder.Bind(() => 40, v => knob = v, lane: "device", held: () => held);
        (knob, held) = (70, true);
        binder.Refresh(settled: "device");
        Assert.Equal(70, knob);
        held = false;
        binder.Refresh();
        Assert.Equal(40, knob);
    }

    [Fact]
    public void DragGuardReleasesOnceAndNeverGoesNegative()
    {
        int released = 0;
        void Count() => released++;
        DragGuard.Released += Count;
        try
        {
            DragGuard.Exit();
            DragGuard.Enter();
            DragGuard.Enter();
            DragGuard.Exit();
            Assert.True(DragGuard.Active);
            Assert.Equal(0, released);
            DragGuard.Exit();
            Assert.False(DragGuard.Active);
            Assert.Equal(1, released);
        }
        finally { DragGuard.Released -= Count; }
    }

    [Fact]
    public void OnlyAnUnaccompaniedLeftPressCanBeginASliderWrite()
    {
        Assert.True(ControlDisplay.StartsSliderDrag(left: true, right: false, middle: false));
        Assert.False(ControlDisplay.StartsSliderDrag(left: false, right: true, middle: false));
        Assert.False(ControlDisplay.StartsSliderDrag(left: false, right: false, middle: true));
        Assert.False(ControlDisplay.StartsSliderDrag(left: true, right: true, middle: false));
        Assert.False(ControlDisplay.StartsSliderDrag(left: true, right: false, middle: true));
    }

    [Fact]
    public void LettingGoOfASliderWhereItStartedIsNoWrite()
    {
        Assert.False(ControlDisplay.Changed(40, 40));
        Assert.True(ControlDisplay.Changed(40, 41));
        Assert.Equal([28d, 28, 34, 34, 40, 40], new[] { 26d, 30, 32, 36, 38, 44 }.Select(ControlDisplay.Height));
    }

    // ---- Queue ----

    [Fact]
    public async Task PendingRestoresForDifferentModelsNeverReplaceEachOther()
    {
        var queue = new WriteQueue();
        var gate = new TaskCompletionSource();
        var ran = new List<string>();
        queue.Post("busy", "read", () => gate.Task);
        const string a = "1234:0001", b = "1234:0002";
        foreach (var id in new[] { a, b })
            queue.Post(WriteQueue.Everything, WriteQueue.SlotOf(new RestoreIgnoredDevices([id])),
                () => { ran.Add(id); return Task.CompletedTask; });
        Assert.Empty(ran);
        gate.SetResult();
        await Until(() => !queue.Busy);
        Assert.Equal([a, b], ran);
        var both = WriteQueue.SlotOf(new RestoreIgnoredDevices([a, b]));
        Assert.Equal(both, WriteQueue.SlotOf(new RestoreIgnoredDevices([b, a])));
        Assert.False(WriteQueue.Replaces(WriteQueue.SlotOf(new RestoreIgnoredDevices([a])), both));
        Assert.NotEqual(both, WriteQueue.SlotOf(new IgnoreUnmatchedDevices([a, b])));
    }

    [Fact]
    public async Task OneDeviceWritesInOrderAndKeepsOnlyTheLatestTarget()
    {
        var queue = new WriteQueue();
        var gate = new TaskCompletionSource();
        var ran = new List<string>();
        var drained = new List<string>();
        queue.Drained += drained.Add;
        Task Write(string name) { ran.Add(name); return Task.CompletedTask; }
        queue.Post("a", "level", async () => { ran.Add("a1"); await gate.Task; });
        queue.Post("a", "level", () => Write("a2"));
        queue.Post("a", "mode", () => Write("mode"));
        queue.Post("a", "level", () => Write("a3"));
        // Another device is not held up.
        queue.Post("b", "level", () => Write("b1"));
        Assert.Equal(["a1", "b1"], ran);
        Assert.True(queue.Pending("a"));
        Assert.False(queue.Pending("b"));
        gate.SetResult();
        await Until(() => !queue.Busy);
        Assert.Equal(["a1", "b1", "mode", "a3"], ran);
        Assert.Equal(["b", "a"], drained);
    }

    [Fact]
    public async Task ScenesRunAloneAndInTheOrderTheyWereAsked()
    {
        var queue = new WriteQueue();
        var gate = new TaskCompletionSource();
        var ran = new List<string>();
        Task Write(string name) { ran.Add(name); return Task.CompletedTask; }
        queue.Post("a", "level", async () => { ran.Add("a"); await gate.Task; });
        queue.Post(WriteQueue.Everything, "scene", () => Write("scene"));
        queue.Post("b", "level", () => Write("b"));
        Assert.Equal(["a"], ran);
        Assert.True(queue.Pending("b"));
        gate.SetResult();
        await Until(() => !queue.Busy);
        Assert.Equal(["a", "scene", "b"], ran);
    }

    [Fact]
    public async Task AFailedWriteIsReportedAndTheNextOneStillRuns()
    {
        var queue = new WriteQueue();
        var failures = new List<string>();
        bool ran = false;
        queue.Failed += e => failures.Add(e.Message);
        queue.Post("a", "1", () => throw new InvalidOperationException("no"));
        queue.Post("a", "2", () => { ran = true; return Task.CompletedTask; });
        await Until(() => !queue.Busy);
        Assert.Equal(["no"], failures);
        Assert.True(ran);
        queue.Close();
        queue.Post("a", "3", () => throw new InvalidOperationException("closed"));
        Assert.False(queue.Busy);
    }

    [Fact]
    public void OnlyCommandsForTheSameSettingReplaceEachOther()
    {
        Assert.True(WriteQueue.Replaces(WriteQueue.SlotOf(new RestoreAuto()), WriteQueue.SlotOf(new SetDuty(1, 60))));
        Assert.False(WriteQueue.Replaces(WriteQueue.SlotOf(new SetDuty(1, 60)), WriteQueue.SlotOf(new RestoreAuto())));
        Assert.False(WriteQueue.Replaces(WriteQueue.SlotOf(new RestoreAuto()), WriteQueue.SlotOf(new SetTemperatureTarget(80))));
        Assert.Equal(WriteQueue.SlotOf(new SetDuty(2, 60)), WriteQueue.SlotOf(new FollowTemperature(2)));
        Assert.NotEqual(WriteQueue.SlotOf(new SetVcp(16, 1)), WriteQueue.SlotOf(new SetVcp(18, 1)));
        // Volume and mute of one endpoint are separate requests, neither may swallow the other.
        Assert.NotEqual(WriteQueue.SlotOf(new PatchEndpoint("x", Volume: 1)), WriteQueue.SlotOf(new PatchEndpoint("x", Muted: true)));
        Assert.NotEqual(WriteQueue.SlotOf(new SetOnboard(OnboardField.Color, 1)), WriteQueue.SlotOf(new SetOnboard(OnboardField.Actuation, 1)));
    }

    // ---- Direct looks and undo ----

    [Fact]
    public void OnlyLooksSkipTheConfirmation()
    {
        Patch[] direct = [new SetStaticBrightness(10), new SetOnboard(OnboardField.Color, 1), new SetKeyboardEffect(KeyboardEffect.Breathing), new SetMemoryLight(MemoryAction.Off),
            new SetLightEffect(LightEffect.Static, 1), new StaticColor(1), new LightsOff()];
        Patch[] guarded = [new SetDuty(1, 60), new FollowTemperature(1), new RestoreAuto(), new SetVcp(96, 15), new SetDisplaySizeMode(true), new PatchEndpoint("x", Volume: 90),
            new SetOnboard(OnboardField.Actuation, 100), new SetKeyBinding(1, false, 2), new SetKeyActuation(1, 1), new SetKeyboardEffect(KeyboardEffect.Static, AnalogLight: true),
            new SetIndicators(IndicatorMode.Off, IndicatorMode.Off, IndicatorMode.Off), new SetPowerLimit(300), new SetPowerPlan(Plan.Performance, false)];
        Assert.All(direct, p => Assert.True(Appearance.Direct(p), p.ToString()));
        Assert.All(guarded, p => { Assert.False(Appearance.Direct(p), p.ToString()); Assert.Equal(p, Appearance.Approve(p)); });
        Assert.True(Assert.IsType<SetStaticBrightness>(Appearance.Approve(new SetStaticBrightness(10))).Confirmed);
    }

    public static TheoryData<string> Looks => [.. LookPatches.Keys];
    static readonly Dictionary<string, Patch> LookPatches = new()
    {
        ["effect"] = new SetKeyboardEffect(KeyboardEffect.Breathing), ["effect dim"] = new SetKeyboardEffect(KeyboardEffect.Breathing, Brightness: 7),
        ["memory"] = new SetMemoryLight(MemoryAction.Breathing, 0xA9C9FF, 1), ["one stick"] = new SetMemoryLight(MemoryAction.Off, Dimm: 2), ["zones"] = new SetRgb(Enum.GetValues<Zone>().ToImmutableDictionary(z => z, _ => 0x38BDF8u), 20)
    };

    [Theory]
    [MemberData(nameof(Looks))]
    public async Task UndoBringsBackExactlyWhatWasThere(string name)
    {
        var change = LookPatches[name];
        // Not every sandbox device offers every look. The one that does must return to the same state.
        var before = State.Devices.Values.First(d => d.Capabilities.TryGetValue(change.Id, out var s) && s.Access == Access.ReadWrite && d.Connected && !Appearance.Undo(d, change).IsEmpty);
        if (before.Find<Rgb>() is { } rgb && change is SetRgb) change = new SetRgb(rgb.Colors, rgb.Brightness == 20 ? 30 : 20);
        var reply = await client.ExecuteAsync(new Write(before.Id, Appearance.Approve(change)));
        Assert.True(reply.Success, reply.Message ?? reply.Outcome.ToString());
        Assert.NotEqual(Print(before, change.Id), Print(reply.State.Devices[before.Id], change.Id));
        foreach (var step in Appearance.Undo(before, change))
        {
            Assert.True(Appearance.Direct(step));
            reply = await client.ExecuteAsync(new Write(before.Id, step));
            Assert.True(reply.Success, step + " " + reply.Outcome);
        }
        Assert.Equal(Print(before, change.Id), Print(reply.State.Devices[before.Id], change.Id));
    }
    static string Print(Device d, CapabilityId id) => string.Join("\n", d.Capabilities.Values.Where(s => s.Value.Id == id || s.Value is StaticBrightness).Select(s => s.Value switch
    {
        Lighting l => string.Join("|", l.Memory?.Modules.Select(m => $"{m.Dimm}{m.Mode}{m.Color}" + (m.Mode is "静态" or "熄灯" ? "" : m.Speed)) ?? []),
        KeyboardMatrix m => m.CurrentEffect + string.Join("|", m.Effects.Select(e => $"{e.Effect}{e.Brightness}{e.Color}{e.Speed}{e.Direction}")),
        Rgb r => r.Brightness + string.Join("|", r.Colors.OrderBy(c => c.Key)),
        var other => other.ToString()
    }));

    static Device At(int percent, uint? color = null) => new("k", "v", DeviceCategory.Keyboard, "", "keyboard",
        ImmutableDictionary<CapabilityId, Slot>.Empty.Add(CapabilityId.StaticBrightness, new(new StaticBrightness(percent) { Color = color }, Access.ReadWrite)));

    [Fact]
    public void KeyboardLightUndoNamesTheEarlierValueOrOffersNothing()
    {
        Assert.Equal(new SetStaticBrightness(80, true), Assert.Single(Appearance.Undo(At(80), new SetStaticBrightness(3))));
        Assert.Equal(new SetOnboard(OnboardField.Color, 0x123456, true), Assert.Single(Appearance.Undo(At(80, 0x123456), new SetOnboard(OnboardField.Color, 1))));
        // An unread color cannot be restored, so no undo is offered.
        Assert.Empty(Appearance.Undo(At(80), new SetOnboard(OnboardField.Color, 1)));
    }

    [Fact]
    public async Task ABurstIsTakenBackAsOneStep()
    {
        var ledger = new UndoLedger();
        var now = DateTimeOffset.UnixEpoch;
        ledger.Record(At(80), new SetStaticBrightness(60), now);
        ledger.Record(At(60), new SetStaticBrightness(30), now.AddSeconds(1));
        Assert.Equal(80, Assert.IsType<SetStaticBrightness>(Assert.Single(ledger.Current!.Steps).Change).Percent);
        ledger.Record(At(30), new SetStaticBrightness(10), now.AddSeconds(20));
        Assert.Equal(30, Assert.IsType<SetStaticBrightness>(Assert.Single(ledger.Current!.Steps).Change).Percent);
        var state = await client.PullAsync();
        Assert.True((await ledger.Restore(ledger.Current, _ => Task.FromResult<Reply>(new(Outcome.Applied, state, [])))).Complete);
        Assert.Null(ledger.Current);
    }

    [Fact]
    public void ZoneModesAreReadInBothLanguages()
    {
        var zones = Appearance.Zones("JRGB1 · JRGB2 / 静态 #10B981\nPIPE / breathing #000000\nCOVER / 出厂模式 10 #000000\nnoise");
        Assert.Equal(["JRGB1", "JRGB2", "PIPE", "COVER"], zones.Select(z => z.Zone));
        Assert.Equal([true, true, false, true], zones.Select(z => z.Lit));
        Assert.Equal(Appearance.LightKind.Breathing, Appearance.Kind(zones[2].Mode));
    }

    [Fact]
    public void AFailedReadbackNamesTargetAndActualValue()
    {
        Assert.Equal(("3%", "80%"), ConsoleLabels.Readback(At(80), new SetStaticBrightness(3)));
        Assert.Null(ConsoleLabels.Readback(null, new SetStaticBrightness(3)).Actual);
    }

    // ---- Motion and templates ----

    [Fact]
    public void SpringsKeepBlueprintDampingAndCalibratedCompositionPeriods()
    {
        void Near(Spring s, double damping, double period) { Assert.Equal(damping, s.Damping, 2); Assert.InRange(s.PeriodMs, period - 1, period + 1); }
        Near(MotionSpec.Detent, .94, 30);
        Near(MotionSpec.Glide, .92, 34);
        Near(MotionSpec.Chassis, .98, 35);
        Near(MotionSpec.Ceremony, .90, 43);
        // Nothing rings after a click.
        Near(MotionSpec.Press, 1, 26);
        Assert.Equal(.97, MotionSpec.ScaleWhenPressed(120));
        Assert.Equal(6, 400 * (1 - MotionSpec.ScaleWhenPressed(400)), 6);
    }

    [Theory]
    [InlineData("3a3", false)]
    [InlineData("3a2", true)]
    public void TemplatesAreCompleteAndTakeEveryColorFromThePalette(string theme, bool quiet)
    {
        var raw = StyleSheet.Read();
        Assert.DoesNotMatch(@"#[0-9A-Fa-f]{6}", raw);
        var filled = StyleSheet.Fill(raw, StyleSheet.Tokens(new(theme), quiet));
        Assert.DoesNotContain("{{", filled);
        var root = XDocument.Parse(filled).Root!;
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        Assert.Equal(["Button", "Rail", "Picker", "PickerItem"], root.Elements().Select(e => (string?)e.Attribute(x + "Key")));
        // Compiled-only XAML features would fail at run time.
        Assert.DoesNotContain("x:Bind", filled);
        Assert.DoesNotContain("StaticResource", filled);
        // Every part a visual state or the code reaches for exists.
        foreach (var style in root.Elements())
        {
            var names = style.Descendants().Select(e => (string?)e.Attribute(x + "Name")).OfType<string>().ToHashSet();
            var used = style.Descendants().SelectMany(e => new[] { (string?)e.Attribute("Storyboard.TargetName"), ((string?)e.Attribute("Target"))?.Split('.')[0] }).OfType<string>();
            Assert.All(used, name => Assert.Contains(name, names));
        }
        Assert.All(["Face", "Veil", "Sink", "Off", "Rim", "Lift", "Dot", "Stage"], part => Assert.Contains($"x:Name=\"{part}\"", raw));
        if (quiet) Assert.All(root.Descendants().Attributes("GeneratedDuration"), a => Assert.Equal("0:0:0", a.Value));
    }

    [Fact]
    public void InterfaceUsesOneVocabularyOneMotionSourceAndThreeButtonHeights()
    {
        static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
        string[] plates = ["", "INPUT", "AUDIO", "DISPLAY", "LIGHT", "THERMAL", "POWER", "SENSOR", "SCENE", "SAFETY", "SYSTEM"];
        foreach (var file in Directory.GetFiles(Path.Combine(Here(), "../../src/UniHub.UI"), "*.cs"))
        {
            var name = Path.GetFileName(file);
            var text = File.ReadAllText(file);
            foreach (Match m in Regex.Matches(text, @"\bHeading\([^\n]*?, ""([^""]*)""\)")) Assert.Contains(m.Groups[1].Value, plates);
            foreach (var line in text.Split('\n').Where(l => l.Contains("Btn(") && !l.Contains("tile: true")))
                foreach (Match m in Regex.Matches(line, @"height: (\d+)")) Assert.True(m.Groups[1].Value is "28" or "34" or "40", $"{name}: {line.Trim()}");
            // One owner for compositor animation, and never the XAML translation facade beside it.
            if (name != "Motion.cs") Assert.DoesNotContain("ElementCompositionPreview", text);
            Assert.DoesNotMatch(@"\.(Translation|TranslationTransition|ScaleTransition)\s*=", text);
        }
    }

    static async Task Until(Func<bool> done)
    {
        for (int i = 0; i < 200 && !done(); i++) await Task.Delay(5);
        Assert.True(done());
    }
}
