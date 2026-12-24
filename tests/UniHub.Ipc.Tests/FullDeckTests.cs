using System.Collections.Immutable;
using UniHub.Adapter.LiveScreenGuard;
using UniHub.Daemon;
using UniHub.Host;
using UniHub.Shared;
using UniHub.Transport;

namespace UniHub.Ipc.Tests;

public sealed class FullDeckTests
{
    [Theory]
    [InlineData(true, 80)]
    [InlineData(false, 100)]
    [InlineData(false, 25)]
    public async Task BothRolesRequireMonitorConfirmationThenReadBack(bool communications, int volume)
    {
        var port = new Endpoint("out", "monitor", volume, false, 80);
        var routing = new AudioRouting(ImmutableDictionary<string, Endpoint>.Empty.Add(port.Id, port), "", false);
        int calls = 0;
        using var rig = new LiveControlRig(configure: c => c with
        {
            ReadAudio = () => routing,
            SetAudioPolicy = enabled => routing = routing with { PolicyConfigEnabled = enabled },
            ApplyAudio = p =>
            {
                calls++;
                routing = p.Communications ? routing with { CommunicationsEndpoint = p.EndpointId } :
                    routing with { DefaultEndpoint = p.EndpointId };
                return Outcome.Applied;
            }
        });
        using var hub = new UnifiedLiveHubClient(rig.Client, false);
        Assert.True((await hub.ExecuteAsync(new SetPolicyConfig(true))).Success);
        var select = new PatchEndpoint(port.Id, MakeDefault: true) { Communications = communications };
        Assert.Equal(Outcome.ConfirmationRequired, (await hub.ExecuteAsync(new Write("audio", select))).Outcome);
        Assert.Equal(0, calls);
        var result = await hub.ExecuteAsync(new Write("audio", select with { ConfirmLoud = true }));
        Assert.True(result.Success);
        Assert.Equal(1, calls);
        var actual = result.State.Devices["audio"].Find<AudioRouting>()!;
        Assert.Equal(communications ? "" : port.Id, actual.DefaultEndpoint);
        Assert.Equal(communications ? port.Id : null, actual.CommunicationsEndpoint);
    }

    [Fact]
    public async Task OnboardWritesAndReceiverUseIndependentSlotsAndReadback()
    {
        var led = new StaticBrightness(100) { Color = 0xFFFFFF };
        var magnetic = new MagneticControls(140, 20, true, true);
        var lamps = new ReceiverIndicators(IndicatorMode.Off, IndicatorMode.Off, IndicatorMode.Off);
        int calls = 0;
        var keyboard = new LivePeripheral("he", "keys", _ => HardwareReads.Device("he", "keys", DeviceCategory.Keyboard,
            "", "", new Slot(led, Access.ReadWrite), new Slot(magnetic, Access.ReadWrite)), patch =>
        {
            calls++;
            switch (patch)
            {
                case SetStaticBrightness b: led = led with { Percent = b.Percent }; break;
                case SetOnboard { Field: OnboardField.Color } c: led = led with { Color = (uint)c.Value }; break;
                case SetOnboard { Field: OnboardField.Actuation } a: magnetic = magnetic with { Actuation = a.Value }; break;
                case SetOnboard { Field: OnboardField.Sensitivity } r: magnetic = magnetic with { Sensitivity = r.Value }; break;
                case SetOnboard { Field: OnboardField.Fn } f: magnetic = magnetic with { Fn = f.Value == 1 }; break;
                default: return Outcome.Invalid;
            }
            return Outcome.Applied;
        }, () => { }, () => { });
        var omni = new LivePeripheral("omni", "keys", _ => HardwareReads.Device("omni", "keys", DeviceCategory.Deck,
            "", "", new Slot(new Lighting("LampArray", "", false, false), Access.ReadWrite)),
            _ => Outcome.Applied, () => { }, () => { });
        var receiver = new LivePeripheral("receiver", "mouse", _ => HardwareReads.Device("receiver", "mouse", DeviceCategory.Pointer,
            "", "", new Slot(lamps, Access.ReadWrite)), _ => Outcome.Applied, () => { }, () => { });
        using var rig = new LiveControlRig(bindings: [keyboard, omni, receiver]);
        using var hub = new UnifiedLiveHubClient(rig.Client, false);
        var start = await hub.PullAsync();
        Assert.Null(start.Devices["he"].Find<Lighting>());
        Assert.NotNull(start.Devices["omni"].Find<Lighting>());
        foreach (var (field, value) in new[] { (OnboardField.Color, 0x10B981), (OnboardField.Actuation, 160),
            (OnboardField.Sensitivity, 15), (OnboardField.Fn, 0) })
        {
            Assert.Equal(Outcome.ConfirmationRequired, (await hub.ExecuteAsync(new Write("he", new SetOnboard(field, value)))).Outcome);
            Assert.True((await hub.ExecuteAsync(new Write("he", new SetOnboard(field, value, true)))).Success);
        }
        Assert.True((await hub.ExecuteAsync(new Write("he", new SetStaticBrightness(0, true)))).Success);
        Assert.Equal(5, calls);
        var modes = new SetIndicators(IndicatorMode.Connection, IndicatorMode.Battery, IndicatorMode.Polling);
        Assert.Equal(Outcome.ConfirmationRequired, (await hub.ExecuteAsync(new Write("receiver", modes))).Outcome);
        Assert.Equal(Outcome.ReadbackMismatch, (await hub.ExecuteAsync(new Write("receiver", modes with { Confirmed = true }))).Outcome);
    }

    [Fact]
    public void DeskInventoryAndProcessRadarFilterUnrelatedInputs()
    {
        var cards = DeskCards.Screens(DeskProbe.Snapshot([new(0x18d1, 0xd002, 0, 1, 6, 9, 2, 0)]));
        Assert.Empty(cards);
        Assert.Empty(DeskCards.Controller([]));
        foreach (var bytes in new[] { 64, 78 })
            Assert.Equal("edge", Assert.Single(DeskCards.Controller([new(0x054c, 0x0df2, -1, 1, 5, bytes, 0, 0)])).Id);
        var found = DesktopSession.Identify(["LEDKeeper2", "INZONEHub", "MSI_Central_Service", "RazerApp", "explorer", "inzonehub"]);
        Assert.Equal(4, found.Length);
        Assert.All(found, c => Assert.NotEmpty(c.Warning));
    }

    [Fact]
    public void CanvasClampsPumpAndPreservesMonotonicOrder()
    {
        FanPoint[] nodes = [new(35, 40), new(65, 65), new(85, 100)];
        Assert.Equal(new(30, 40), CurveDraft.Move(nodes, 0, 10, 0, 40));
        Assert.Equal(new(84, 40), CurveDraft.Move(nodes, 1, 100, 0, 40));
        var curve = new FollowTemperature(1, "CPU Tctl", true) { Points = [.. nodes] };
        Assert.True(ThermalRouter.Valid(new("board", curve)));
        Assert.False(ThermalRouter.Valid(new("board", curve with { PumpConfirmed = false })));
        Assert.False(ThermalRouter.Valid(new("board", curve with { Points = [new(35, 39), nodes[1], nodes[2]] })));
    }

    [Fact]
    public async Task OfflineConfigurationAndRulesPersistWithoutPairingOrHardwareAccess()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var tv = Television.Create(null, Path.Combine(dir.FullName, "tv.json"));
            var session = new DesktopSession(true, dir.FullName);
            using var rig = new LiveControlRig(bindings: [tv]);
            using var hub = new UnifiedLiveHubClient(rig.Client, false, desktop: session);
            Assert.Equal(Outcome.Invalid, (await hub.ExecuteAsync(new ConfigureScreen("8.8.8.8", 3001, null))).Outcome);
            var reply = await hub.ExecuteAsync(new ConfigureScreen("192.168.1.12", 3001, "02:00:00:00:00:42"));
            Assert.True(reply.Success);
            Assert.True(reply.State.Devices["tv"].Find<DisplayNetworkControl>()!.NeedsPairing);
            Assert.True((await hub.ExecuteAsync(new EditGameRule("example.exe", "day"))).Success);
            Assert.Contains(new GameRule("example.exe", "day"), new DesktopSession(false, dir.FullName).ReadRules());
            Assert.True((await hub.ExecuteAsync(new EditGameRule("EXAMPLE", null))).Success);
            Assert.DoesNotContain(session.ReadRules(), r => r.ProcessName == "example.exe");
            Assert.Equal(Outcome.Invalid, (await hub.ExecuteAsync(new EditGameRule("user.exe", "cinema"))).Outcome);
            Assert.Equal(Outcome.ConfirmationRequired, (await hub.ExecuteAsync(new TakeOverLighting())).Outcome);
            Assert.Empty(rig.Calls);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task ReadOnlyAndUnconfirmedTakeoverCannotReachService()
    {
        var light = new Lighting("HID", "busy", false, false) { CanTakeOver = true };
        var board = new LivePeripheral("board", "msi", _ => HardwareReads.Device("board", "msi",
            DeviceCategory.System, "", "", new Slot(light, Access.Read)), _ => throw new InvalidOperationException(), () => { }, () => { });
        using var rig = new LiveControlRig(bindings: [board]);
        var service = new ServiceStub(() => light = light with { CanTakeOver = false, EffectsWritable = true });
        using var hub = new UnifiedLiveHubClient(rig.Client, false, service);
        await hub.PullAsync();
        Assert.Equal(Outcome.ConfirmationRequired, (await hub.ExecuteAsync(new TakeOverLighting())).Outcome);
        Assert.Equal(0, service.Calls);
        Assert.True((await hub.ExecuteAsync(new TakeOverLighting(true))).Success);
        Assert.Equal(1, service.Calls);
        Assert.Equal(Outcome.Locked, (await hub.ExecuteAsync(new TakeOverLighting(true))).Outcome);
        Assert.Equal(1, service.Calls);
        using var readOnly = new UnifiedLiveHubClient(rig.Client, true, service);
        Assert.Equal(Outcome.Locked, (await readOnly.ExecuteAsync(new TakeOverLighting(true))).Outcome);
        Assert.Equal(1, service.Calls);
    }

    private sealed class ServiceStub(Action release) : IHubIpcClient
    {
        public int Calls;
        private readonly HubSnapshot state = new(ImmutableDictionary<string, Device>.Empty, [], [], null, null, false, false, []);
        public ValueTask<HubSnapshot> PullAsync(CancellationToken cancellationToken = default) => new(state);
        public ValueTask<Reply> ExecuteAsync(HubCommand command, CancellationToken cancellationToken = default)
        {
            Assert.Equal(new TakeOverLighting(true), command);
            Calls++;
            release();
            return new(new Reply(Outcome.Applied, state, []));
        }
    }

    private sealed class Rules : IDesktopSession
    {
        public string? Target = "day";
        public ImmutableArray<GameRule> ReadRules() => [];
        public string? Error => null;
        public Outcome Edit(EditGameRule edit) => Outcome.Invalid;
        public string? ForegroundScene() => Target;
        public ImmutableArray<Conflict> Conflicts() => [];
    }

    [Fact]
    public async Task FirstSampleIsPassiveThenForegroundTransitionsApplyAndRestore()
    {
        using var rig = new LiveControlRig();
        var rules = new Rules();
        using var hub = new UnifiedLiveHubClient(rig.Client, false, desktop: rules);
        Assert.Null((await hub.PullAsync()).ActiveScene);
        Assert.Empty(rig.Calls);
        rules.Target = null;
        await hub.PullAsync();
        rules.Target = "day";
        Assert.Equal("day", (await hub.PullAsync()).ActiveScene);
        Assert.Equal(70, rig.Values[16]);
        rules.Target = null;
        Assert.Null((await hub.PullAsync()).ActiveScene);
        Assert.Equal(50, rig.Values[16]);
    }
}
