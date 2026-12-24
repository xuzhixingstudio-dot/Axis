using System.Collections.Immutable;
using Microsoft.Extensions.Time.Testing;
using UniHub.Daemon;
using UniHub.Host;
using UniHub.MockSandbox;
using UniHub.Shared;
using UniHub.Transport;

namespace UniHub.Ipc.Tests;

public sealed class ProfessionalTests
{
    private static async Task<T> RoundTrip<T>(T value)
    {
        using var buffer = new MemoryStream();
        await Frames.WriteAsync(buffer, value);
        buffer.Position = 0;
        return await Frames.ReadAsync<T>(buffer);
    }

    [Fact]
    public async Task LiveCommandsPreserveTheirTargetsAndBatchStopPublishesVerifiedState()
    {
        Assert.Equal(new LightsOff("A"), await RoundTrip<Patch>(new LightsOff("A")));
        Assert.Equal(new RefreshDisplayDdc(DisplayGroup.Color), await RoundTrip<Patch>(new RefreshDisplayDdc(DisplayGroup.Color)));
        using var mock = new MockHubClient();
        var device = (await mock.PullAsync()).Devices["he"];
        var matrix = device.Find<KeyboardMatrix>()!;
        var key = matrix.Keys[0];
        var edits = ImmutableArray.Create<MatrixEdit>(new SetKeyActuation(key.KeyId, 1.6m, true),
            new SetKeyDeadzone(matrix.Keys[1].KeyId, .1m, .2m, true));
        var command = await RoundTrip<HubCommand>(new Write("he", new ApplyKeyBatch(matrix.Profile, edits)));
        using var stop = new CancellationTokenSource();
        int calls = 0;
        CancellationToken received = default;
        var binding = new LivePeripheral("he", "test", _ => device, _ => Outcome.Invalid, () => { }, () => { })
        {
            ApplyKeys = (batch, token) =>
            {
                calls++;
                received = token;
                Assert.Equal(matrix.Profile, batch.Profile);
                Assert.Equal(edits.ToArray(), batch.Edits.ToArray());
                stop.Cancel();
                return Outcome.Partial;
            }
        };
        using var rig = new LiveControlRig(bindings: [binding]);
        rig.Readbacks["he"] = (before, _) => before with
        {
            Capabilities = before.Capabilities.SetItem(matrix.Id, new(matrix with
                { Keys = matrix.Keys.SetItem(0, key with { ActuationMm = 1.6m }) }, Access.ReadWrite))
        };
        using var hub = new UnifiedLiveHubClient(rig.Client, false);
        await hub.PullAsync();
        var reply = await hub.ExecuteAsync(command, stop.Token);
        Assert.Equal(1, calls);
        Assert.Equal(stop.Token, received);
        Assert.Equal(Outcome.Partial, reply.Outcome);
        Assert.Equal(1.6m, reply.State.Devices["he"].Find<KeyboardMatrix>()!.Keys[0].ActuationMm);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(129)]
    [InlineData(255)]
    public async Task ShortcutSurvivesRequestAndSnapshotFrames(int mask)
    {
        using var mock = new MockHubClient();
        var key = new PointerBinding(PointerButton.Forward, false, ButtonAction.Key, 22, Modifiers: (KeyModifiers)mask);
        using var bytes = new MemoryStream();
        await Frames.WriteAsync<HubCommand>(bytes, new Write("mouse", new SetPointerButton(key)));
        Assert.Equal(mask != 0, System.Text.Encoding.UTF8.GetString(bytes.ToArray()).Contains("Modifiers"));
        bytes.Position = 0;
        var command = await Frames.ReadAsync<HubCommand>(bytes);
        var reply = await RoundTrip(await mock.ExecuteAsync(command));
        Assert.True(reply.Success);
        Assert.Contains(key, reply.State.Devices["mouse"].Find<PointerPro>()!.Buttons);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LiveShortcutRequiresMatchingLayerAndModifierReadback(bool wrongLayer)
    {
        using var mock = new MockHubClient();
        var device = (await mock.PullAsync()).Devices["mouse"];
        var target = new PointerBinding(PointerButton.Forward, false, ButtonAction.Key, 22,
            Modifiers: KeyModifiers.LeftCtrl | KeyModifiers.RightShift);
        int writes = 0;
        var binding = new LivePeripheral("mouse", device.VendorKey, _ => device, patch =>
        {
            Assert.Equal(target, Assert.IsType<SetPointerButton>(patch).Value);
            writes++;
            return Outcome.Applied;
        }, () => { }, () => { });
        using var rig = new LiveControlRig(bindings: [binding]);
        var actual = target;
        rig.Readbacks["mouse"] = (before, _) =>
        {
            var pro = before.Find<PointerPro>()!;
            var changed = pro with { Buttons = pro.Buttons.RemoveAll(b => b.Button == actual.Button).Add(actual) };
            return before with { Capabilities = before.Capabilities.SetItem(pro.Id, new(changed, Access.ReadWrite)) };
        };
        await rig.Pull();
        Assert.Equal(Outcome.Invalid, (await rig.Put("mouse", new SetPointerButton(target with { Action = ButtonAction.Disabled }))).Outcome);
        Assert.Equal(Outcome.Locked, (await rig.Put("mouse", new SetPointerButton(target with { Button = PointerButton.Left }))).Outcome);
        Assert.Equal(0, writes);
        var command = await RoundTrip<HubCommand>(new Write("mouse", new SetPointerButton(target)));
        Assert.Equal(Outcome.Applied, (await rig.Send(command)).Outcome);
        actual = wrongLayer ? target with { Shift = true } :
            target with { Modifiers = KeyModifiers.LeftCtrl | KeyModifiers.LeftShift };
        var reply = await rig.Send(command);
        Assert.Equal(Outcome.ReadbackMismatch, reply.Outcome);
        Assert.Contains(actual, reply.State.Devices["mouse"].Find<PointerPro>()!.Buttons);
        Assert.Equal(2, writes);
    }

    [Fact]
    public async Task ProfessionalCommandsRoundTripAndApplyToCatalog()
    {
        using var mock = new MockHubClient();
        var state = await RoundTrip(await mock.PullAsync());
        var key = state.Devices["he"].Find<KeyboardMatrix>()!.Keys.First(k => k.FnAssignable);
        var profile = state.Devices["audio"].Find<GameAudio>()!.Presets[1];
        Assert.Equal(16, state.Devices["mouse"].Find<PointerPro>()!.Buttons.Length);
        Assert.Equal(5, state.Devices["mouse"].Find<Dpi>()!.Stages.Length);
        Assert.True(state.Devices["monitor"].Find<DisplayDdc>()!.Items.Count >= 28);
        Assert.Equal(2, state.Devices["lx800"].Find<HidSummary>()!.Collections.Length);
        Write[] writes =
        [
            new("he", new RefreshKeyboardMatrix()),
            new("he", new SetKeyActuation(key.KeyId, 1.2m, true)),
            new("he", new SetKeyRapidTrigger(key.KeyId, true, false, true, .3m, .4m, true)),
            new("he", new SetKeyBinding(key.KeyId, true, key.KeyId, true)),
            new("he", new SetKeyboardEffect(KeyboardEffect.Rainbow, 62, Confirmed: true)),
            new("he", new SetTouchBar(1, Confirmed: true)),
            new("he", new SetSideLever(2, Confirmed: true)),
            new("mouse", new RefreshPointerPro()),
            new("mouse", new SetDpiAxes(4, 400, 800)),
            new("mouse", new SelectDpiStage(4)),
            new("mouse", new SetPointerRotation(new(true, -44))),
            new("mouse", new SetPointerTracking(new(true, true, 3, 26, 25))),
            new("mouse", new SetPointerSensitivity(new(true, SensitivityStyle.Custom, [])
                { Nodes = [new(0,1), new(50,1.5), new(100,2)] })),
            new("mouse", new SetPointerButton(new(PointerButton.Back, true, ButtonAction.Key, 4))),
            new("mouse", new SetSmartPolling(new(true, 1000, 8000))),
            new("headset", new SetAmbientSound(20, true)),
            new("monitor", new SetDisplayPicturePreset(PicturePreset.Srgb)),
            new("monitor", new SetDisplayTuning(DisplayTuning.Sharpness, 70)),
            new("audio", new SetInzoneMicrophone("mic", 70, true)),
            new("audio", new SetEqProfile(profile)),
            new("audio", new SaveInzoneGameRule(new("sample", PicturePreset.Game, AncMode.Ambient, 30, profile))),
            new("audio", new ExportEqProfile()),
            new("ulanzi", new SetDeckBinding(new(2, DeckOperation.SwitchScene, "fps"))),
            new("tv", new ControlScreen(ScreenAction.Volume, 35)),
            new("tv", new ControlScreen(ScreenAction.SwitchInput, Text: "HDMI_2"))
        ];
        foreach (var write in writes)
        {
            var command = Assert.IsType<Write>(await RoundTrip<HubCommand>(write));
            Assert.Equal(write.Change.GetType(), command.Change.GetType());
            var reply = await mock.ExecuteAsync(command);
            Assert.True(reply.Success, command.ToString());
            state = reply.State;
        }
        var json = state.Devices["audio"].Find<GameAudio>()!.ExportJson!;
        Assert.True((await mock.ExecuteAsync(await RoundTrip<HubCommand>(new Write("audio", new ImportEqProfile(json))))).Success);
        Assert.Equal(800, state.Devices["mouse"].Find<Dpi>()!.Y(4));
        Assert.Equal(2, state.Devices["tv"].Find<DisplayNetworkControl>()!.Input);
        Assert.Equal(70, state.Devices["monitor"].Find<DisplayDdc>()!.Items[0x8C].Value);
        Assert.Equal(Outcome.Invalid, (await mock.ExecuteAsync(new Write("monitor",
            new SetDisplayTuning(DisplayTuning.Sharpness, 71)))).Outcome);
    }

    [Fact]
    public async Task SizeHasIndependentConfirmationAndNoRawWrite()
    {
        var clock = new FakeTimeProvider();
        using var mock = new MockHubClient(clock);
        var preview = new Write("monitor", new SetDisplaySizeMode(true));
        Assert.Equal(Outcome.Locked, (await mock.ExecuteAsync(new Write("monitor", new SetVcp(0xff, 1)))).Outcome);
        Assert.Equal("monitor", (await mock.ExecuteAsync(preview)).State.SizePreviewDevice);
        clock.Advance(TimeSpan.FromSeconds(15));
        Assert.Equal(0, (await mock.PullAsync()).Devices["monitor"].Find<DisplayDdc>()!.Items[0xff].Value);
        Assert.True((await mock.ExecuteAsync(preview)).Success);
        Assert.True((await mock.ExecuteAsync(await RoundTrip<HubCommand>(new RevertDisplaySizeMode()))).Success);
        Assert.True((await mock.ExecuteAsync(preview)).Success);
        Assert.True((await mock.ExecuteAsync(await RoundTrip<HubCommand>(new ConfirmDisplaySizeMode()))).Success);
        clock.Advance(TimeSpan.FromSeconds(20));
        Assert.Equal(1, (await mock.PullAsync()).Devices["monitor"].Find<DisplayDdc>()!.Items[0xff].Value);
    }

    [Fact]
    public async Task DaemonOnlyAcceptsBoundedThermalProgramsAndSessionZeroMemory()
    {
        using var daemon = new TelemetryHub(new LiveReadOnlyHubClient());
        var memory = new MemoryRequest(MemoryAction.Breathing, 0x123456, 4, 3);
        var command = await RoundTrip<HubCommand>(memory);
        Assert.Equal(memory, command);
        Assert.Equal(Outcome.Locked, (await daemon.ExecuteAsync(command)).Outcome);
        var setting = new FollowTemperature(1, "CPU Tctl", true)
            { Points = [new(30,40), new(50,65), new(75,100)], Timing = new(200,1000,2,4) };
        var request = new ThermalRequest(Guid.NewGuid(), new("board", setting));
        var decoded = Assert.IsType<ThermalRequest>(await RoundTrip<HubCommand>(request));
        Assert.True(ThermalRouter.Valid(decoded.Operation!));
        Assert.False(ThermalRouter.Valid(new("board", setting with { Timing = new(2001) })));
        Assert.False(ThermalRouter.Valid(new("board", setting with { PumpConfirmed = false })));
        Assert.False(ThermalRouter.Valid(new("board", setting with { Points = [new(30,39), new(50,65), new(75,100)] })));
        var clock = new FakeTimeProvider();
        var response = new FanResponse(setting.Nodes, setting.Timing);
        Assert.Equal(40u, response.Evaluate(30, clock));
        Assert.Equal(40u, response.Evaluate(50, clock));
        clock.Advance(TimeSpan.FromMilliseconds(200));
        Assert.Equal(65u, response.Evaluate(50, clock));
        Assert.Equal(100u, response.Evaluate(75, clock));
        daemon.Agent.Record(new(SessionEventKind.Foreground, 5, FullScreenKind.Borderless) { Game = true });
        Assert.True((await daemon.PullAsync()).Live!.FullscreenGame);
        daemon.Agent.Record(new(SessionEventKind.Locked));
        Assert.Null((await daemon.PullAsync()).Live!.FullscreenGame);
    }

    [Fact]
    public async Task HostRouteRechecksAfterMismatchAndHonorsRelease()
    {
        var ambient = new AmbientSound(12, false);
        bool mismatch = true;
        var binding = new LivePeripheral("headset", "audio", _ => HardwareReads.Device("headset", "audio",
            DeviceCategory.Audio, "", "", new Slot(ambient, Access.ReadWrite)), patch =>
        {
            var edit = Assert.IsType<SetAmbientSound>(patch);
            if (mismatch) return Outcome.ReadbackMismatch;
            ambient = new(edit.Level, edit.VoiceFocus);
            return Outcome.Applied;
        }, () => { }, () => { });
        using var rig = new LiveControlRig(bindings: [binding]);
        using var hub = new UnifiedLiveHubClient(rig.Client, false);
        var write = new Write("headset", new SetAmbientSound(15, true));
        var failed = await hub.ExecuteAsync(write);
        Assert.Equal(Outcome.ReadbackMismatch, failed.Outcome);
        Assert.Contains("12", failed.Message);
        Assert.Equal(Outcome.Locked, (await hub.ExecuteAsync(write)).Outcome);
        mismatch = false;
        Assert.True((await hub.ExecuteAsync(new RetryRead("headset", CapabilityId.AmbientSound))).Success);
        Assert.True((await hub.ExecuteAsync(write)).Success);
        Assert.Equal(15, ambient.Level);
        Assert.True((await hub.ExecuteAsync(new SetReleased("headset", true))).Success);
        Assert.Equal(Outcome.Locked, (await hub.ExecuteAsync(write)).Outcome);
    }

    private sealed class Desktop : IDesktopSession
    {
        public string Process = "desktop";
        public string? ForegroundProcess() => Process;
        public string? ForegroundScene() => null;
        public ImmutableArray<GameRule> ReadRules() => [];
        public string? Error => null;
        public Outcome Edit(EditGameRule edit) => Outcome.Invalid;
        public ImmutableArray<Conflict> Conflicts() => [];
    }

    [Fact]
    public async Task GameTransitionsRestoreOnlyValuesStillOwned()
    {
        using var mock = new MockHubClient();
        var game = (await mock.PullAsync()).Devices["audio"].Find<GameAudio>()! with
            { Rules = [new("arena", PicturePreset.Game, null, null, null)] };
        int preset = 0;
        DisplayDdc Read() => new(ImmutableDictionary<byte, Vcp>.Empty.Add(0xE0,
            new Vcp(0xE0, "预设", preset, new(0,11,1), Access.ReadWrite, Options: [0,1,3,8,10,11])));
        using var rig = new LiveControlRig(configure: c => c with
        {
            ReadGameAudio = () => game,
            ReadDdc = _ => Read(),
            ApplyVcp = (_, patch) =>
            {
                Assert.Equal(0xE0, patch.Code);
                preset = patch.Value;
                return (Outcome.Applied, Read());
            }
        });
        var desktop = new Desktop();
        using var client = new UnifiedLiveHubClient(rig.Client, false, desktop: desktop);
        await client.PullAsync();
        foreach (int external in new[] { 3, 8 })
        {
            desktop.Process = "arena";
            await client.PullAsync();
            Assert.Equal(3, preset);
            preset = external;
            desktop.Process = "desktop";
            await client.PullAsync();
            Assert.Equal(external == 3 ? 0 : external, preset);
        }
    }

    [Fact]
    public void DefaultWindowsPolicyBlocksMonitorEvenWithExplicitVolumeConfirmation()
    {
        using var rig = new LiveControlRig();
        var audio = new UniHub.Adapter.WindowsAudio.Driver(rig, new UniHub.Adapter.WindowsAudio.PolicyConfigGate());
        Assert.Equal(Outcome.Locked, audio.ApplySession(new("speaker", 30, MakeDefault: true, ConfirmLoud: true)));
        Assert.Empty(rig.Calls);
    }

    [Fact]
    public async Task BothPipesCarryForegroundStateAndRefusePrivilegedWritesOutsideSessionZero()
    {
        using var daemon = new TelemetryHub(new LiveReadOnlyHubClient());
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = timeout.Token;
        string ui = $"UniHub.Tests.UI.{Guid.NewGuid()}", agent = $"UniHub.Tests.Agent.{Guid.NewGuid()}";
        using var server = new NamedPipeHubServer(daemon, identity, process.SessionId,
            Environment.ProcessPath!, Environment.ProcessPath!, (report, _) =>
            {
                daemon.Agent.Record(report);
                return ValueTask.FromResult(new AgentResponse());
            }, ui, agent);
        var running = server.RunAsync(token);
        try
        {
            var session = new NamedPipeAgentClient(agent, false);
            var client = new NamedPipeHubClient(ui, false);
            await session.ReportAsync(new(SessionEventKind.Foreground, 123, FullScreenKind.Exclusive) { Game = true }, token);
            Assert.True((await client.PullAsync(token)).Live!.FullscreenGame);
            await session.ReportAsync(new(SessionEventKind.Foreground, 123, FullScreenKind.None) { Game = true }, token);
            Assert.False((await client.PullAsync(token)).Live!.FullscreenGame);
            var rejected = await client.ExecuteAsync(new MemoryRequest(MemoryAction.ColorCycle, Speed: 4, Dimm: 3), token);
            Assert.Equal(Outcome.Locked, rejected.Outcome);
            var invalid = new FollowTemperature(1, "System", true)
                { Points = [new(30,39), new(50,60), new(80,100)], Timing = new(200,1000,2,3) };
            var thermal = new ThermalRequest(Guid.NewGuid(), new("board", invalid));
            Assert.Equal(Outcome.Invalid, (await client.ExecuteAsync(thermal, token)).Outcome);
            Assert.Equal(Outcome.Locked, (await client.ExecuteAsync(new Write("he", new RefreshKeyboardMatrix()), token)).Outcome);
        }
        finally
        {
            server.Revoke();
            await running.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }
}
