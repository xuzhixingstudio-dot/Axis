using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.Json;
using UniHub.UI;
using Kind = UniHub.Shared.OnboardMacroStepKind;
using Mode = UniHub.Shared.OnboardMacroRepeatMode;

namespace UniHub.Core.Tests;

[Collection("UI language")]
public sealed class OnboardMacroTests : HubTest
{
    private OnboardMacroBank Bank(string id = "he") => Device(id).OnboardMacroBank!;
    private WriteMacroSlot Edit(string id = "he") =>
        new(id, 0, MacroDraft.Combo([224, 225], 4), Mode.Once, Bank(id).LastSyncedUtc, true);
    static string Source([CallerFilePath] string path = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "../../src"));

    [Fact]
    public void NullBankDoesNotChangeExistingWireShape()
    {
        var d = new Device("kbd", "", DeviceCategory.Keyboard, "", "", ImmutableDictionary<CapabilityId, Slot>.Empty);
        var legacy = JsonSerializer.Serialize(d);
        Assert.DoesNotContain("OnboardMacroBank", legacy);
        Assert.Null(JsonSerializer.Deserialize<Device>(legacy)!.OnboardMacroBank);
        var json = JsonSerializer.Serialize(d with { OnboardMacroBank = Bank() });
        Assert.Equal(Bank().Slots[0].Steps.ToArray(), JsonSerializer.Deserialize<Device>(json)!.OnboardMacroBank!.Slots[0].Steps.ToArray());
        Assert.Equal(legacy, JsonSerializer.Serialize(JsonSerializer.Deserialize<Device>(legacy)));
    }

    [Fact]
    public async Task MockClientReadsBackOnlyTargetAndPreservesAssignments()
    {
        var before = (await Client.PullAsync()).Devices["he"].OnboardMacroBank!;
        var command = Edit();
        Assert.True((await Client.ExecuteAsync(command)).Success);
        var actual = (await Client.ExecuteAsync(new PullMacros("he"))).State.Devices["he"].OnboardMacroBank!;
        Assert.Equal(command.Steps, actual.Slots[0].Steps);
        Assert.Equal(before.Slots[0].AssignedTargets, actual.Slots[0].AssignedTargets);
        Assert.Equal(before.Slots[1], actual.Slots[1]);
        Assert.Equal(actual.UsedBytes, actual.Slots.Sum(s => s.EstimatedBytes));
        Assert.True(actual.LastSyncedUtc > before.LastSyncedUtc);
        Assert.Equal(Outcome.Locked, (await Client.ExecuteAsync(command)).Outcome);
        Run(Edit() with { Steps = [] });
        Assert.True(Bank().Slots[0].IsEmpty);
    }

    [Fact]
    public void MismatchDoesNotChangeBankOrPermanentlyLockIt()
    {
        var before = Bank();
        Sim.FailNextReadback("he", CapabilityId.OnboardMacros);
        Run(Edit(), Outcome.ReadbackMismatch);
        Assert.Same(before, Bank());
        Run(Edit());
    }

    [Fact]
    public void MockRefusesUnconfirmedOversizedUnsupportedAndReleased()
    {
        Run(Edit() with { Confirmed = false }, Outcome.ConfirmationRequired);
        Run(Edit() with { SlotIndex = -1 }, Outcome.Invalid);
        Run(Edit() with { SlotIndex = Bank().Slots.Length }, Outcome.Invalid);
        Run(Edit() with { RepeatMode = Mode.Toggle }, Outcome.Invalid);
        Run(Edit() with { Steps = [new(Kind.Text, Text: new string('x', 1024))] }, Outcome.Invalid);
        Run(Edit() with { Steps = [.. Enumerable.Repeat(new OnboardMacroStep(Kind.KeyTap, 4), 129)] }, Outcome.Invalid);
        Run(new SetReleased("he", true));
        Run(Edit(), Outcome.Locked);
        Run(new PullMacros("he"), Outcome.Locked);
        Sim.SimulateConnection("he", false);
        Run(Edit(), Outcome.Disconnected);
    }

    [Fact]
    public void ComboOnlyAcceptsOneChordWithoutSequencesOrDelays()
    {
        var caps = Bank("mouse").Capabilities;
        Assert.True(caps.SupportsComboOnly);
        Assert.Contains("未开放多步序列宏", caps.NotesZh);
        Assert.Contains("does not expose multi-step macros", caps.NotesEn);
        Assert.True(caps.Available);
        Run(Edit("mouse"));
        Run(Edit("mouse") with { Steps = [new(Kind.KeyTap, 4), new(Kind.KeyTap, 5)] }, Outcome.Invalid);
        Run(Edit("mouse") with { Steps = [new(Kind.DelayMs, DelayMs: 5)] }, Outcome.Invalid);
        Run(Edit("mouse") with { Steps = [new(Kind.KeyDown, 4), new(Kind.KeyTap, 5), new(Kind.KeyUp, 4)] }, Outcome.Invalid);
        Assert.False((caps with { HardwarePlaybackOnly = false }).Accepts(0, [], Mode.Once));
        Assert.False((caps with { SupportsComboOnly = false }).Available);
    }

    [Fact]
    public void RejectUnbalancedOrAmbiguousSteps()
    {
        var caps = Bank().Capabilities;
        Assert.False(caps.Accepts(0, default, Mode.Once));
        Assert.False(caps.Accepts(0, [null!], Mode.Once));
        Assert.False(caps.Accepts(0, [new(Kind.KeyDown, 4)], Mode.Once));
        Assert.False(caps.Accepts(0, [new(Kind.KeyUp, 4)], Mode.Once));
        Assert.False(caps.Accepts(0, [new(Kind.KeyTap, 4, Text: "x")], Mode.Once));
        Assert.False(caps.Accepts(0, [new(Kind.KeyDown, 4), new(Kind.KeyTap, 4), new(Kind.KeyUp, 4)], Mode.Once));
        Assert.False(caps.Accepts(0, [new(Kind.DelayMs, DelayMs: -1)], Mode.Once));
        Assert.False(caps.Accepts(0, [new(Kind.Text, Text: "a\0b")], Mode.Once));
        var mouse = caps with { SupportedStepKinds = [Kind.MouseButtonDown, Kind.MouseButtonUp, Kind.MouseButtonClick] };
        Assert.True(mouse.Accepts(0, [new(Kind.MouseButtonDown, MouseButton: 4), new(Kind.MouseButtonUp, MouseButton: 4)], Mode.Once));
        Assert.False(mouse.Accepts(0, [new(Kind.MouseButtonClick, MouseButton: 0)], Mode.Once));
    }

    [Fact]
    public void JsonIsUntrustedSequenceOnly()
    {
        var draft = new MacroDraft(Edit().Steps, Mode.Once);
        var json = draft.Export();
        Assert.DoesNotContain("DeviceId", json);
        Assert.Contains("KeyTap", json);
        Assert.Equal(draft.Steps.ToArray(), MacroDraft.Import(json, Bank().Capabilities, 0).Steps.ToArray());
        Assert.Throws<JsonException>(() => MacroDraft.Import(json.Replace("Once", "Toggle"), Bank().Capabilities, 0));
        Assert.Throws<JsonException>(() => MacroDraft.Import(json.Insert(1, "\"Confirmed\":true,"), Bank().Capabilities, 0));
        Assert.Throws<JsonException>(() => MacroDraft.Import(json.Insert(1, "\"Steps\":[],"), Bank().Capabilities, 0));
        Assert.Throws<JsonException>(() => MacroDraft.Import("null", Bank().Capabilities, 0));
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(100, 3)]
    [InlineData(null, 3)]
    public void CaptureFiltersAutorepeatAndUnmatchedRelease(int? fixedMs, int count)
    {
        var capture = new MacroCapture(4, fixedMs);
        Assert.True(capture.Append(4, false, 10));
        Assert.True(capture.Append(4, true, 20));
        Assert.True(capture.Append(4, true, 25));
        Assert.Empty(capture.Finished);
        Assert.True(capture.Append(4, false, 50));
        Assert.Equal(count, capture.Finished.Length);
        Assert.Equal(Kind.KeyDown, capture.Finished[0].Kind);
        Assert.Equal(Kind.KeyUp, capture.Finished[^1].Kind);
        if (count == 3) Assert.Equal(fixedMs ?? 30, capture.Finished[1].DelayMs);
    }

    [Fact]
    public void CaptureLimitDropsOnlyPartialChord()
    {
        var capture = new MacroCapture(3, 0);
        Assert.True(capture.Append(4, true, 1));
        Assert.True(capture.Append(4, false, 2));
        Assert.True(capture.Append(224, true, 3));
        Assert.False(capture.Append(5, true, 4));
        Assert.Equal(new ushort[] { 4, 4 }, capture.Finished.Select(s => s.HidUsage));
        Assert.Equal(new ushort[] { 224, 225, 4, 225, 224 }, Edit().Steps.Select(s => s.HidUsage));
        Assert.Equal(4, MacroDraft.Usage(65, false, 0));
        Assert.Equal(228, MacroDraft.Usage(17, true, 0));
        Assert.Equal(229, MacroDraft.Usage(16, false, 54));
        Assert.Equal(0, MacroDraft.Usage(255, false, 0));
    }

    [Fact]
    public void StudioOnlyCapturesLocalEventsAndNeverInjects()
    {
        var source = Source();
        foreach (var path in Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains("/obj/") && !p.Contains("/bin/") && !p.Contains("\\obj\\") && !p.Contains("\\bin\\")))
        {
            var text = File.ReadAllText(path);
            Assert.DoesNotMatch(@"(?i)\b(SendInput|mouse_event|keybd_event|WH_KEYBOARD_LL|SetWindowsHookEx\w*)\b", text);
        }
        var panel = File.ReadAllText(Path.Combine(source, "UniHub.UI", "MacroStudioPanel.cs"));
        foreach (string required in new[] { "record.PreviewKeyDown", "record.PreviewKeyUp", "record.LostFocus",
            "WindowActivationState.Deactivated", "GetForegroundWindow() == hwnd", "record.FocusState", "record.Unloaded" })
            Assert.Contains(required, panel);
        Assert.DoesNotContain("root.AddHandler", panel);
        Assert.DoesNotMatch(@"Color\.From|#[0-9a-fA-F]{6}|[\u3400-\u9fff]", panel);
    }

    [Fact]
    public void StudioFollowsLanguageSwitch()
    {
        var previous = Loc.Current;
        try
        {
            Loc.Select(new(Language.Zh));
            Assert.Equal("板载宏工作室", Loc.MacroTitle.Text);
            Assert.Equal("纯硬件板载存储 · 零软件注入", Loc.MacroSafety.Text);
            Assert.Equal("按下", Loc.MacroAction(Kind.KeyDown));
            Loc.Select(new(Language.En));
            Assert.Equal("Onboard Macro Studio", Loc.MacroTitle.Text);
            Assert.Equal("0 steps · 1 byte", Loc.MacroSize(0, 1));
            Assert.Equal("1 step · 4 bytes", Loc.MacroSize(1, 4));
            Assert.Equal("Press", Loc.MacroAction(Kind.KeyDown));
            Assert.Equal("Hardware playback only · No input injection", Loc.MacroSafety.Text);
            Assert.Equal("While held", Loc.MacroMode(Mode.WhileHeld));
        }
        finally { Loc.Select(new(previous)); }
    }
}
