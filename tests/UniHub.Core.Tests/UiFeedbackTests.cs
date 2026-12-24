using System.Collections.Immutable;
using UniHub.UI;

namespace UniHub.Core.Tests;

[Collection("UI language")]
public sealed class UiFeedbackTests
{
    static Device DeviceOf(DeviceCategory category, params Capability[] capabilities) =>
        new("device", "", category, "", "Example", capabilities.ToImmutableDictionary(c => c.Id, c => new Slot(c, Access.ReadWrite)));

    static PointerPro Mouse => new(null, null, null, null, null, null, [], new(false, 1000, 2000),
        ImmutableDictionary<string, string>.Empty, true);

    [Fact]
    public void UnitlessFanCountAndPolicyUseDifferentReadings()
    {
        Assert.Equal("3", UiPolicy.TelemetryText(new("fanCount", "Fans", 3, "", 0)));
        Assert.Equal("0 RPM", UiPolicy.TelemetryText(new("fan", "Speed", 0, "RPM", 0)));
        Assert.Equal("Auto", UiPolicy.TelemetryText(new("fanPolicy1", "Policy", 0, "", 0, "Auto")));
        Assert.Equal("PCIe 3.0 x16", UiPolicy.TelemetryText(new("pcie", "Link", 16, "lanes", 0, "PCIe 3.0 x16")));
    }

    [Fact]
    public async Task TimingOnlyEditSurvivesRefreshAndOnlyMatchingReadbackClearsIt()
    {
        using var hub = new MockHubClient();
        var state = await hub.PullAsync();
        var board = state.Devices["system"];
        var fan = board.Find<FanCurve>()!.Channels[2] with { FollowsTemperature = true };
        var drafts = new FanDrafts();
        var draft = drafts.For(board, 2, fan);
        Assert.Equal((false, false), draft.Buttons(true, true));
        var buttons = (false, false);
        draft.Changed += () => buttons = draft.Buttons(true, true);
        Assert.Equal(1, draft.Timing.RiseC);
        draft.Timing = draft.Timing with { RiseC = 3 };
        draft.Touch();
        Assert.Equal((true, true), buttons);
        Assert.Equal((false, true), draft.Buttons(false, true));
        Assert.NotSame(draft, drafts.For(board, 1, fan));
        Assert.NotSame(draft, drafts.For(board with { Id = "board-2" }, 2, fan));
        drafts.Observe(state);
        Assert.Same(draft, drafts.For(board, 2, fan));
        Assert.True(draft.Dirty);
        var request = draft.Request(2, false);
        Assert.Equal(fan.Source, request.Source);
        Assert.Equal(fan.Curve.ToArray(), request.Nodes.ToArray());
        Assert.Equal(new FanTiming(RiseC: 3), request.Timing);
        Assert.True(request.ValidFor(fan.MinimumDuty));
        Assert.Null(draft.Request(2, true).Timing);
        draft.Observe(board, fan with { Timing = new(RiseC: 2) });
        Assert.Equal(3, draft.Timing.RiseC);
        Assert.True(draft.Dirty);
        draft.Observe(board, fan with { Timing = request.Timing });
        Assert.False(draft.Dirty);
        Assert.Equal((false, false), buttons);
        Assert.Same(draft, drafts.For(board, 2, fan));
        Assert.Equal(3, draft.Timing.RiseC);
    }

    [Fact]
    public void AllDampingFieldsAndExternalChangesUseTheSameDraftAndPointList()
    {
        var board = DeviceOf(DeviceCategory.System);
        var fan = new FanChannel("fan", "CPU Tctl", 30, [new(30, 30), new(50, 60), new(80, 100)]);
        var draft = new FanDraft(board, fan);
        var points = draft.Points;
        foreach (var timing in new FanTiming[] { new(FallC: 5), new(StepUpMs: 600), new(StepDownMs: 1000) })
        {
            draft.Timing = timing;
            Assert.True(draft.Dirty);
            Assert.Equal(timing, draft.Request(0, false).Timing);
            draft.Reset();
            Assert.False(draft.Dirty);
        }
        draft.Points[1] = new(60, 70);
        draft.Observe(board, fan with { Source = "PCH" });
        Assert.Equal(70, points[1].DutyPercent);
        draft.Reset();
        Assert.Equal("PCH", draft.Source);
        Assert.Same(points, draft.Points);
        Assert.Equal(60, points[1].DutyPercent);
        draft.Observe(board, fan);
        Assert.Equal("CPU Tctl", draft.Source);
        Assert.False(draft.Dirty);
    }

    [Fact]
    public async Task PartialUndoRetainsFailedAndDependentStepsAndNeverReplaysSuccess()
    {
        using var hub = new MockHubClient();
        var snapshot = await hub.PullAsync();
        var ledger = new UndoLedger();
        Write first = new("board", new SetLightEffect(LightEffect.Static, 0, "A"));
        Write failed = new("board", new SetLightEffect(LightEffect.Static, 0, "B"));
        Write later = new("board", new SetLightEffect(LightEffect.Static, 0, "C"));
        Write other = new("keyboard", new SetStaticBrightness(60, true));
        ledger.RecordBatch([first, failed, later, other], 0);
        var original = ledger.Current!;
        var attempts = new List<Write>();
        var result = await ledger.Restore(original, step =>
        {
            Assert.Same(original, ledger.Current);
            attempts.Add(step);
            return Task.FromResult<Reply>(new(step == failed ? Outcome.ReadbackMismatch : Outcome.Applied, snapshot, []));
        });
        Assert.Equal([first, failed, other], attempts);
        Assert.False(result.Complete);
        Assert.Equal(Loc.PartialUndo.Format(2, 2), result.Message);
        Assert.NotEqual(Loc.Undone.Text, result.Message);
        Assert.Equal([failed, later], ledger.Current!.Steps.ToArray());
        attempts.Clear();
        var retried = await ledger.Restore(ledger.Current, step =>
        {
            attempts.Add(step);
            return Task.FromResult<Reply>(new(Outcome.Applied, snapshot, []));
        });
        Assert.Equal([failed, later], attempts);
        Assert.Equal(Loc.Undone.Text, retried.Message);
        Assert.Null(ledger.Current);
        Assert.False(new UndoLedger.Result(2, 0, 1).Complete);
    }

    [Fact]
    public void ZoneUndoCannotRestoreOtherZonesOrRam()
    {
        var light = new Lighting("board", "A / static #102030\nB / static #304050", false, false)
            { Zones = "A|B", SupportsEffects = true, EffectsWritable = true };
        var device = DeviceOf(DeviceCategory.System, light);
        var undo = Appearance.Undo(device, new SetLightEffect(LightEffect.Static, 0, "B"));
        Assert.Equal(new SetLightEffect(LightEffect.Static, 0x304050, "B"), Assert.Single(undo));
        Assert.Empty(Appearance.Undo(device, new SetLightEffect(LightEffect.Static, 0, "unknown")));
        Assert.Equal(undo.ToArray(), Appearance.Undo(device, new LightsOff("B")).ToArray());
        Assert.Empty(Appearance.Undo(device, new LightsOff("unknown")));
        Assert.NotEqual(WriteQueue.SlotOf(new LightsOff("A")), WriteQueue.SlotOf(new LightsOff("B")));
    }

    [Fact]
    public async Task LateReadCannotShowAToastOnTheNewPage()
    {
        var scope = new FeedbackScope();
        var release = new TaskCompletionSource();
        var early = scope.Capture(async () => { Assert.True(scope.Visible); await release.Task; Assert.False(scope.Visible); });
        var queued = scope.Capture(() => { Assert.False(scope.Visible); return Task.CompletedTask; });
        var work = early();
        scope.Navigate();
        release.SetResult();
        await work;
        await queued();
        Assert.True(scope.Visible);
        Assert.Equal(0, FeedbackScope.Evict([true, true, true, true, false]));
        Assert.Equal(1, FeedbackScope.Evict([true, false, true, true, false]));
    }

    [Fact]
    public void RetryReadIdentifiesTheSameDeviceCapabilityAndField()
    {
        var source = FaultSource.Of(new Write("left", new SetDisplayTuning(DisplayTuning.PixelShift, 1)));
        var retry = new RetryRead("left", CapabilityId.DisplayDdc, (byte)DisplayTuning.PixelShift);
        Assert.Equal(source, FaultSource.Of(retry));
        Assert.NotEqual(source, FaultSource.Of(retry with { Code = DisplayMenu.Preset }));
        Assert.NotEqual(source, FaultSource.Of(retry with { DeviceId = "right" }));
        Assert.NotEqual(source, FaultSource.Of(retry with { Capability = CapabilityId.FanCurve }));
    }

    [Fact]
    public void SyncingAndFailureNeverLeakAcrossDevices()
    {
        var reads = new DeviceReads();
        reads.Start("mouse");
        Assert.True(reads.Busy("mouse"));
        Assert.False(reads.Busy("keyboard"));
        reads.Start("keyboard");
        reads.Finish("mouse", false);
        Assert.True(reads.Failed("mouse"));
        Assert.True(reads.Busy("keyboard"));
        reads.Finish("keyboard", true);
        Assert.False(reads.AnyBusy);
        Assert.False(reads.Failed("keyboard"));
        Assert.True(reads.Failed("mouse"));
        reads.Start("mouse");
        reads.Finish("mouse", true);
        Assert.False(reads.Failed("mouse"));
    }

    [Fact]
    public void MonitorProtectionIsPlaybackOnlyAndIndependentOfCurrentVolume()
    {
        var monitor = new Endpoint("out", "Studio", 100, false, 80) { DefaultSwitchRestriction = "Windows" };
        var mic = monitor with { Capture = true };
        Assert.True(UiPolicy.ProtectedOutput(monitor));
        Assert.True(UiPolicy.ProtectedOutput(monitor with { Volume = 10 }));
        Assert.True(UiPolicy.ProtectedOutput(monitor with { SoftLimit = null }));
        Assert.False(UiPolicy.ProtectedOutput(monitor with { DefaultSwitchRestriction = null }));
        Assert.False(UiPolicy.ProtectedOutput(mic));
        Assert.Empty(UiPolicy.Playback(new(ImmutableDictionary<string, Endpoint>.Empty.Add(mic.Id, mic), "", true)));
        Assert.Contains("Windows", Loc.ProtectedAudio.Zh);
        Assert.Contains("Windows", Loc.ProtectedAudio.En);
        Assert.Contains("不是音量上限", Loc.StudioMonitorsConfirmAbove80DefaultsVerified.Zh);
        Assert.Contains("not a volume limit", Loc.StudioMonitorsConfirmAbove80DefaultsVerified.En);
    }

    [Fact]
    public void MissingDpiNeedsReceiverEvidenceAndGenericMiceKeepGenericControls()
    {
        var generic = DeviceOf(DeviceCategory.Pointer, new FirmwareHealth("1", "GET"));
        Assert.False(UiPolicy.ProfessionalPointer(generic));
        Assert.False(UiPolicy.SleepingPointer(generic));
        var pointer = Mouse with { ReceiverOnline = true, MouseSleeping = true };
        var asleep = DeviceOf(DeviceCategory.Pointer, pointer);
        Assert.True(UiPolicy.ProfessionalPointer(asleep));
        Assert.Equal(Loc.ReceiverSleeping.Text, UiPolicy.Pending(asleep));
        var headset = DeviceOf(DeviceCategory.Audio) with { HeadsetConnected = false };
        Assert.Equal(Loc.OnlineAndWaiting.Format(1, 3, 2),
            Appearance.DesktopStatus([asleep, headset, generic]).Peripherals);
        Assert.Equal(Loc.Online.Format(1, 2),
            Appearance.DesktopStatus([asleep with { Connected = false }, generic]).Peripherals);
        Assert.False(UiPolicy.SleepingPointer(asleep with { Connected = false }));
        Assert.False(UiPolicy.SleepingPointer(DeviceOf(DeviceCategory.Pointer, Mouse with { ReceiverOnline = true, ReceiverFirmware = "1.2" })));
        Assert.False(UiPolicy.SleepingPointer(DeviceOf(DeviceCategory.Pointer, Mouse with { MouseSleeping = true })));
        Assert.False(UiPolicy.SleepingPointer(DeviceOf(DeviceCategory.Pointer, Mouse)));
        Assert.False(UiPolicy.SleepingPointer(DeviceOf(DeviceCategory.Pointer, pointer with { MouseSleeping = false }, new Dpi([800], 0, new(100, 1600, 1)))));
        Assert.Equal(Loc.ReceiverWaiting.Text, UiPolicy.Pending(DeviceOf(DeviceCategory.Audio) with { HeadsetConnected = false }));
        Assert.Equal(Loc.ReadbackUnavailable.Text, UiPolicy.Pending(DeviceOf(DeviceCategory.Audio) with { Details = ["receiver"] }));
        Assert.Null(UiPolicy.Pending(DeviceOf(DeviceCategory.Audio, new Battery(70, false))));
    }

    [Fact]
    public void EachButtonAndLayerRequiresItsOwnReading()
    {
        var binding = new PointerBinding(PointerButton.Left, false, ButtonAction.Mouse, 1);
        var pointer = Mouse with { Buttons = [binding] };
        Assert.Equal(binding, UiPolicy.Binding(pointer, PointerButton.Left, false));
        Assert.Null(UiPolicy.Binding(pointer, PointerButton.Left, true));
        Assert.Null(UiPolicy.Binding(pointer, PointerButton.Right, false));
    }

    [Fact]
    public void BothTvInputCommandsAskAndPanelOffIsDistinctFromStandby()
    {
        Assert.True(UiPolicy.RequiresApproval(ScreenAction.Hdmi));
        Assert.True(UiPolicy.RequiresApproval(ScreenAction.SwitchInput));
        Assert.False(UiPolicy.RequiresApproval(ScreenAction.Volume));
        var tv = new DisplayNetworkControl("Screen Off · HDMI 1", false, 1);
        Assert.False(UiPolicy.HasWakeAddress(tv));
        Assert.True(UiPolicy.HasWakeAddress(tv with { Mac = "02:00:00:00:00:01" }));
        Assert.True(UiPolicy.PanelOff(tv));
        Assert.False(UiPolicy.Standby(tv));
        Assert.True(UiPolicy.Standby(tv with { Status = "Power Off" }));
        Assert.False(UiPolicy.PanelOff(tv with { Status = "Active Standby" }));
    }

    [Fact]
    public void AdvancedReadbackAndReceiverStatesFollowLanguage()
    {
        var previous = Loc.Current;
        try
        {
            var pointer = DeviceOf(DeviceCategory.Pointer, Mouse with { Rotation = new(true, -7) });
            var batch = new ApplyKeyBatch(1, [new SetKeyDeadzone(1, .1m, .2m, true)]);
            foreach (var language in new[] { Language.Zh, Language.En })
            {
                Loc.Select(new(language));
                Assert.Equal(("5°", "-7°"), ConsoleLabels.Readback(pointer, new SetPointerRotation(new(true, 5))));
                Assert.Equal(Loc.Unknown.Text, ConsoleLabels.Readback(null, batch).Actual);
                Assert.Equal(Loc.ReceiverWaiting.Text, UiPolicy.Pending(DeviceOf(DeviceCategory.Audio) with { HeadsetConnected = false }));
                Assert.Equal(Loc.ReceiverSleeping.Text, UiPolicy.Pending(DeviceOf(DeviceCategory.Pointer,
                    Mouse with { ReceiverOnline = true, MouseSleeping = true })));
                Assert.Equal(Loc.DataExpired.Text + " · 12:00:00", Loc.Reported("上次设备状态已过期 · 12:00:00"));
                Assert.Equal(Loc.ManualStopped.Text, Loc.Reported("手动 · 未检测到转速"));
            }
        }
        finally { Loc.Select(new(previous)); }
    }

    [Fact]
    public void DisplayChoiceAndUndoMessagesFollowLanguage()
    {
        var previous = Loc.Current;
        try
        {
            foreach (var language in new[] { Language.Zh, Language.En })
            {
                Loc.Select(new(language));
                var shift = new Vcp((byte)DisplayTuning.PixelShift, "0xFD", 1, new(0, 3, 1), Access.ReadWrite, Options: [0, 1, 2, 3]);
                var monitor = new DisplayDdc(ImmutableDictionary<byte, Vcp>.Empty.Add(shift.Code, shift));
                Assert.Equal(Loc.PixelShift.Text, DisplayMenu.Label(shift));
                Assert.Equal(Loc.Low.Text, DisplayMenu.Value(monitor, shift.Code, 1));
                Assert.Equal(Loc.Standard.Text, DisplayMenu.Value(monitor, DisplayMenu.Preset, 0));
                Assert.IsType<SetDisplayTuning>(DisplayMenu.Command(shift.Code, 1));
                Assert.Equal(language == Language.Zh ? "已恢复 2 项，1 项未恢复" : "Restored 2 · 1 not restored", new UndoLedger.Result(2, 1, 0).Message);
            }
        }
        finally { Loc.Select(new(previous)); }
    }
}
