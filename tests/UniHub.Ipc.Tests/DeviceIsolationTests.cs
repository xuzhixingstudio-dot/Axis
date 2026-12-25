using System.Collections.Immutable;
using UniHub.Core.Firmware;
using UniHub.Daemon;
using UniHub.Host;
using UniHub.Shared;
using UniHub.Transport;
using Gpu = UniHub.Adapter.NvidiaGpu;
using Pointer = UniHub.Adapter.PointerHid;
using Edit = UniHub.Adapter.MagneticKeyboard.FalchionEdit;

namespace UniHub.Ipc.Tests;

public sealed class DeviceIsolationTests
{
    private const string Monitor = "display/oled";

    [Fact]
    public async Task StalledDdcDoesNotOwnTheAudioOrConfirmationLane()
    {
        var ddc = new BlockedProbe();
        bool slow = false;
        using var rig = new LiveControlRig(configure: c => c with
        {
            ReadDdc = id =>
            {
                if (slow) ddc.Block();
                return c.ReadDdc(id);
            }
        });
        using var hub = new UnifiedLiveHubClient(rig.Client, false);
        Assert.True((await hub.ExecuteAsync(new Write("display", new SetHdr("oled", true)))).Success);
        slow = true;
        var poll = hub.PullAsync().AsTask();
        try
        {
            await ddc.Entered.WaitAsync(TimeSpan.FromSeconds(5));
            var write = await hub.ExecuteAsync(new Write("audio", new PatchEndpoint("speaker", 41)))
                .AsTask().WaitAsync(TimeSpan.FromSeconds(1));
            Assert.True(write.Success);
            var confirm = await hub.ExecuteAsync(new ResolveDisplay(true)).AsTask().WaitAsync(TimeSpan.FromSeconds(1));
            Assert.True(confirm.Success);
            Assert.Null(confirm.State.DisplayConfirmationDeadline);
            // The poll has its own inventory and device budgets. It must publish
            // the missing lane without waiting for the native read to return.
            Assert.Contains("ddc", (await poll.WaitAsync(TimeSpan.FromSeconds(5))).Live!.Unavailable);
            Assert.True(ddc.IsBlocked);
        }
        finally { ddc.Release(); }
        var state = await hub.PullAsync();
        Assert.Equal(41, state.Devices["audio"].Find<AudioRouting>()!.Endpoints["speaker"].Volume);
        Assert.True(rig.Current.Screens["oled"].Hdr);
    }

    private static Device Mouse(int hz) => HardwareReads.Device("pointer", "razer", DeviceCategory.Pointer,
        "receiver", "pointer", new Slot(new PollingRate(hz, [500, 1000], "test"), Access.ReadWrite));

    [Fact]
    public async Task SameDeviceSerializesThroughVerifiedReadbackAndDoesNotReprobe()
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int reads = 0, writes = 0, rate = 1000;
        var binding = new LivePeripheral("pointer", "razer", _ => { reads++; return Mouse(rate); },
            change => { writes++; rate = ((SetPollingRate)change).Hz; return Outcome.Applied; }, () => { }, () => { });
        using var rig = new LiveControlRig(bindings: [binding]);
        rig.Readbacks["pointer"] = (_, _) =>
        {
            if (writes == 1) { entered.TrySetResult(); release.Wait(TimeSpan.FromSeconds(5)); }
            return Mouse(rate);
        };
        using var hub = new UnifiedLiveHubClient(rig.Client, false);
        await hub.PullAsync();
        var first = hub.ExecuteAsync(new Write("pointer", new SetPollingRate(500))).AsTask();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var second = hub.ExecuteAsync(new Write("pointer", new SetPollingRate(1000))).AsTask();
        try
        {
            var audio = await hub.ExecuteAsync(new Write("audio", new PatchEndpoint("speaker", 37)))
                .AsTask().WaitAsync(TimeSpan.FromSeconds(1));
            Assert.True(audio.Success);
            Assert.Equal(1, writes);
        }
        finally { release.Set(); }
        Assert.True((await first).Success);
        var final = await second;
        Assert.Equal(1000, final.State.Devices["pointer"].Find<PollingRate>()!.Hz);
        Assert.Equal(37, final.State.Devices["audio"].Find<AudioRouting>()!.Endpoints["speaker"].Volume);
        Assert.Equal(1, reads);
    }

    [Fact]
    public async Task TimeoutIsBoundedAndDoesNotQueueDuplicateNativeReads()
    {
        int stalled = 0, fast = 0;
        using var release = new ManualResetEventSlim();
        var client = new LiveReadOnlyHubClient(new("slow", () =>
        {
            Interlocked.Increment(ref stalled);
            release.Wait(TimeSpan.FromSeconds(5));
            return [];
        }), new("fast", () => { Interlocked.Increment(ref fast); return []; }));
        try
        {
            Assert.Contains("slow", (await client.PullAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2))).Live!.Unavailable);
            await client.PullAsync();
            Assert.Equal(1, stalled);
            Assert.Equal(2, fast);
        }
        finally { release.Set(); }
    }

    [Fact]
    public async Task PreflightAndSleepDoNotCreateMismatchLocks()
    {
        int attempt = 0, reads = 0;
        bool failAudio = false;
        var binding = new LivePeripheral("pointer", "razer", _ => { reads++; return Mouse(1000); },
            _ => ++attempt switch { 1 => Outcome.Disconnected, 2 => Outcome.Locked, 3 => throw new IOException(), _ => Outcome.Applied },
            () => { }, () => { });
        using var rig = new LiveControlRig(bindings: [binding], configure: c => c with
            { ReadAudio = () => failAudio ? throw new IOException() : c.ReadAudio() });
        await rig.Pull();
        foreach (var outcome in new[] { Outcome.Disconnected, Outcome.Locked, Outcome.Disconnected })
        {
            var reply = await rig.Put("pointer", new SetPollingRate(1000));
            Assert.Equal(outcome, reply.Outcome);
            Assert.Equal(Health.Healthy, reply.State.Devices["pointer"].Capabilities[CapabilityId.PollingRate].Health);
        }
        Assert.Equal(1, reads);
        Assert.True((await rig.Put("pointer", new SetPollingRate(1000))).Success);
        failAudio = true;
        Assert.Equal(Outcome.Disconnected, (await rig.Put("audio", new PatchEndpoint("speaker", 30))).Outcome);
        failAudio = false;
        Assert.True((await rig.Put("audio", new PatchEndpoint("speaker", 30))).Success);
    }

    [Fact]
    public async Task EndpointMismatchLeavesOtherEndpointAvailable()
    {
        var endpoints = new[] { new Endpoint("a", "a", 33, false), new Endpoint("b", "b", 12, false) }
            .ToImmutableDictionary(p => p.Id);
        using var rig = new LiveControlRig(configure: c => c with
        {
            ReadAudio = () => new(endpoints, "a", false),
            ApplyAudio = p =>
            {
                if (p.EndpointId == "b") endpoints = endpoints.SetItem("b", endpoints["b"] with { Volume = p.Volume!.Value });
                return Outcome.Applied;
            }
        });
        await rig.Pull();
        Assert.Equal(Outcome.ReadbackMismatch, (await rig.Put("audio", new PatchEndpoint("a", 45))).Outcome);
        Assert.Equal(Outcome.Locked, (await rig.Put("audio", new PatchEndpoint("a", 42))).Outcome);
        var other = await rig.Put("audio", new PatchEndpoint("b", 55));
        Assert.True(other.Success);
        Assert.True(other.State.Devices["audio"].Find<AudioRouting>()!.Endpoints["a"].ReadbackFailed);
        Assert.True((await rig.Send(new RetryRead("audio", CapabilityId.AudioRouting))).Success);
    }

    [Theory]
    [InlineData("MT 48")]
    [InlineData("Genelec 9320")]
    public async Task ProtectedOutputRejectsDefaultEvenAfterLoudConfirmation(string label)
    {
        int calls = 0;
        var port = new Adapter.WindowsAudio.AudioPort("protected", label, Adapter.WindowsAudio.Flow.Playback,
            40, false, false, false, false);
        using var rig = new LiveControlRig(configure: c => c with
        {
            ReadAudio = () => HardwareReads.ProtectOutputs(Adapter.WindowsAudio.Codec.Routing([port], true)),
            ApplyAudio = _ => { calls++; return Outcome.Applied; }
        });
        await rig.Pull();
        var change = await rig.Put("audio", new PatchEndpoint("protected", 20, MakeDefault: true, ConfirmLoud: true));
        Assert.Equal(Outcome.Locked, change.Outcome);
        Assert.Contains("默认输出保护", change.Message);
        var loud = await rig.Put("audio", new PatchEndpoint("protected", 81));
        Assert.Equal(Outcome.ConfirmationRequired, loud.Outcome);
        Assert.Contains("80%", loud.Message);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task PartialSceneExitRetriesOnlyOutstandingItems()
    {
        bool claimed = false;
        int restores = 0;
        var light = new LivePeripheral("he", "vendor", _ => HardwareReads.Device("he", "vendor", DeviceCategory.Keyboard,
            "", "", new Slot(new Lighting("LampArray", "", false, claimed), Access.ReadWrite)), patch =>
        {
            if (patch is ReleaseLighting) restores++;
            claimed = patch is LightsOff;
            return Outcome.Applied;
        }, () => { }, () => { });
        using var rig = new LiveControlRig(bindings: [light]);
        using var hub = new UnifiedLiveHubClient(rig.Client, false);
        Assert.True((await hub.ExecuteAsync(new ApplyScene("night"))).Success);
        await hub.ExecuteAsync(new SetMaintenance(true, "sony"));
        var partial = await hub.ExecuteAsync(new RevertScene());
        Assert.Equal(Outcome.Partial, partial.Outcome);
        Assert.Equal("night", partial.State.ActiveScene);
        Assert.Equal(Monitor, Assert.Single(partial.Skipped).DeviceId);
        await hub.ExecuteAsync(new SetMaintenance(false, "sony"));
        var retry = await hub.ExecuteAsync(new RevertScene());
        Assert.True(retry.Success);
        Assert.Null(retry.State.ActiveScene);
        Assert.Equal(50, rig.Values[16]);
        Assert.Equal(1, restores);
    }

    [Fact]
    public void TuningAndPresetInvalidateOnlyMatchingVcp()
    {
        Write Code(byte code) => new(Monitor, new SetVcp(code, 1));
        var saturation = new Write(Monitor, new SetDisplayTuning(DisplayTuning.Saturation, 20));
        Assert.False(UnifiedLiveHubClient.Overlaps(saturation, Code(16)));
        Assert.True(UnifiedLiveHubClient.Overlaps(saturation, Code(0x8a)));
        Assert.True(UnifiedLiveHubClient.Overlaps(Code(0xe0), new(Monitor, new SetDisplayPicturePreset(PicturePreset.Game))));
    }

    [Fact]
    public async Task RgbResetRetryWithoutCodeVerifiesFailedFieldsWithoutWriting()
    {
        using var rig = new LiveControlRig { VcpOffset = -1 };
        foreach (byte code in new byte[] { 22, 24, 26 }) rig.Values[code] = 70;
        await rig.Pull();
        var mismatch = await rig.Put(Monitor, new RestoreRgbGains());
        Assert.Equal(Outcome.ReadbackMismatch, mismatch.Outcome);
        var items = mismatch.State.Devices[Monitor].Find<DisplayDdc>()!.Items;
        Assert.Equal(Health.Degraded, items[22].Health);
        Assert.Equal(Access.ReadWrite, items[24].Access);
        Assert.Equal(Access.ReadWrite, items[26].Access);
        rig.VcpOffset = 0;
        Assert.True((await rig.Send(new RetryRead(Monitor, CapabilityId.DisplayDdc))).Success);
        Assert.Single(rig.Calls);
        Assert.True((await rig.Put(Monitor, new RestoreRgbGains())).Success);
    }

    private sealed class BrokenPreview : ISizePreview
    {
        public DateTimeOffset? Deadline => null;
        public Exception? RollbackError => null;
        public void PreviewCentered(bool enabled) => throw new IOException();
        public bool Confirm() => false;
        public void Rollback() { }
        public void Dispose() { }
    }

    [Fact]
    public async Task SizeRetryNeedsTwoMatchingReadsAndNeverSendsAnotherSet()
    {
        int reads = 0, writes = 0;
        bool unstable = false;
        using var rig = new LiveControlRig(configure: c => c with
        {
            ReadDdc = id =>
            {
                var ddc = c.ReadDdc(id);
                int value = ++reads % 2;
                return ddc with { SupportsSizePreview = true, Items = ddc.Items.SetItem(0xff,
                    new(0xff, "size", unstable ? value : 0, new(0, 1, 1), Access.Read)) };
            },
            SizePreview = _ => { writes++; return new BrokenPreview(); }
        });
        await rig.Pull();
        Assert.Equal(Outcome.ReadbackMismatch, (await rig.Put(Monitor, new SetDisplaySizeMode(true))).Outcome);
        unstable = true;
        Assert.Equal(Outcome.Locked, (await rig.Send(new RetryRead(Monitor, CapabilityId.DisplayDdc))).Outcome);
        unstable = false;
        var retry = await rig.Send(new RetryRead(Monitor, CapabilityId.DisplayDdc));
        Assert.True(retry.Success);
        Assert.True(retry.State.Devices[Monitor].Find<DisplayDdc>()!.SupportsSizePreview);
        Assert.Equal(1, writes);
    }

    [Theory]
    [InlineData("SDM27Q102*30", "Sony INZONE M10S II", "inzone-display-m10s2")]
    [InlineData("SDM27Q10S", "Sony INZONE M10S OLED", "inzone-display-m10s")]
    public async Task CorrectModelAndCatalogEntry(string model, string name, string channel)
    {
        using var rig = new LiveControlRig { Model = model };
        using var hub = new UnifiedLiveHubClient(rig.Client, false);
        var state = await hub.PullAsync();
        var card = state.Devices[Monitor];
        Assert.Equal(model, card.RawModel);
        Assert.Equal(name, card.Model);
        Assert.Equal(name, state.Devices["display"].Find<DisplayTopology>()!.Outputs.Single(s => s.Id == "oled").Model);
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "UniHub.sln"))) root = root.Parent;
        Assert.Equal(channel, FirmwareCatalog.Load(root!.FullName).Match(card)?.Id);
    }

    [Fact]
    public async Task MonitorRefreshUsesRequestedGroupAndRetainsOnlyCurrentMenuPermissions()
    {
        List<DisplayGroup?> groups = [];
        var labels = ImmutableDictionary<byte, ImmutableDictionary<int, string>>.Empty
            .Add(0x14, ImmutableDictionary<int, string>.Empty.Add(11, "Custom"));
        using var rig = new LiveControlRig(configure: c => c with
        {
            RefreshDdc = (id, group) =>
            {
                groups.Add(group);
                var data = c.ReadDdc(id);
                return data with { Choices = labels, SupportsSizePreview = true,
                    Items = data.Items.SetItem(0xff, new(0xff, "mode", 0, new(0, 1, 1), Access.Read)) };
            },
            ApplyVcp = (id, patch) =>
            {
                var (result, data) = c.ApplyVcp(id, patch);
                return (result, data with { SupportsSizePreview = false,
                    Items = data.Items.SetItem(0xff, new(0xff, "mode", 0, new(0, 1, 1), Access.Read)) });
            }
        });
        using var hub = new UnifiedLiveHubClient(rig.Client, false);
        await hub.PullAsync();
        Assert.Empty(groups);
        var tab = await hub.ExecuteAsync(new Write(Monitor, new RefreshDisplayDdc(DisplayGroup.Color)));
        Assert.True(tab.Success);
        Assert.Equal("Custom", tab.State.Devices[Monitor].Find<DisplayDdc>()!.Choices[0x14][11]);
        var full = await hub.ExecuteAsync(new Write(Monitor, new RefreshDisplayDdc()));
        Assert.True(full.State.Devices[Monitor].Find<DisplayDdc>()!.SupportsSizePreview);
        Assert.Empty(rig.Calls);
        var write = await hub.ExecuteAsync(new Write(Monitor, new SetVcp(16, 65)));
        Assert.True(write.Success);
        var actual = write.State.Devices[Monitor].Find<DisplayDdc>()!;
        Assert.False(actual.SupportsSizePreview);
        Assert.False(actual.Choices.ContainsKey(0x14));
        await hub.ExecuteAsync(new SetReleased(Monitor, true));
        Assert.Equal(Outcome.Locked, (await hub.ExecuteAsync(new Write(Monitor, new RefreshDisplayDdc()))).Outcome);
        Assert.Equal<DisplayGroup?>([DisplayGroup.Color, null], groups);
    }

    [Fact]
    public void FirmwareWithInactiveRadioDistinguishesSleepFromMissingReceiver()
    {
        var receiver = new Pointer.ReceiverStatus(new Version(1, 4, 1, 0), null, false, null, null);
        Assert.True(PeripheralReads.ReceiverSleeping(receiver, false));
        Assert.True(PeripheralReads.ReceiverSleeping(receiver with { Firmware = null }, false));
        Assert.False(PeripheralReads.ReceiverSleeping(null, false));
        Assert.False(PeripheralReads.ReceiverSleeping(receiver with { Connected = true }, true));
    }

    [Fact]
    public void MultiStageDpiPreservesSplitAxesAndActiveIndex()
    {
        var prior = new Pointer.DpiTable(0, [new(400, 500), new(800, 800)]);
        var value = PeripheralReads.DpiTable(new([400, 1000, 1600], 2), prior);
        Assert.NotNull(value);
        var decoded = Pointer.Codec.DecodeDpi(Pointer.Codec.EncodeDpi(value));
        Assert.Equal(2, decoded.ActiveIndex);
        Assert.Equal<Pointer.DpiStage>([new Pointer.DpiStage(400, 500), new(1000, 1000), new(1600, 1600)], decoded.Stages);
        Assert.Null(PeripheralReads.DpiTable(new([400, 800], 2), prior));
    }

    [Fact]
    public void ZoneBlackoutIsBoardOnlyAndSdkOnlyAdvertisesStatic()
    {
        using var sdk = new Adapter.OpenRgbBridge.MsiLighting { UseSdkBoard = true };
        using var native = new Adapter.OpenRgbBridge.MsiLighting();
        Assert.Equal<LightEffect>([LightEffect.Static], sdk.SupportedEffects());
        Assert.Equal(3, native.SupportedEffects().Count);
        Assert.Equal(Outcome.Invalid, sdk.BlackoutZone("JARGB1"));
        var board = BoardLighting.Create();
        try
        {
            Assert.Equal(Outcome.Invalid, board.Apply(new LightsOff("")));
            Assert.Equal(Outcome.Invalid, board.Apply(new LightsOff("JARGB1")));
        }
        finally { board.Dispose(); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RamAndBoardFailuresAreIsolated(bool memory)
    {
        var light = new Lighting("HID", "", false, false)
            { EffectsWritable = true, Memory = new(4, true, false, "", null) };
        var board = new LivePeripheral("board", "msi", _ => HardwareReads.Device("board", "msi", DeviceCategory.System,
            "", "", new Slot(light, Access.ReadWrite)), patch =>
                patch is SetMemoryLight == memory ? Outcome.ReadbackMismatch : Outcome.Applied, () => { }, () => { });
        using var rig = new LiveControlRig(bindings: [board]);
        await rig.Pull();
        Patch ram = new SetMemoryLight(MemoryAction.Off), zone = new LightsOff("JARGB1");
        Assert.Equal(Outcome.ReadbackMismatch, (await rig.Put("board", memory ? ram : zone)).Outcome);
        Assert.True((await rig.Put("board", memory ? zone : ram)).Success);
        Assert.Equal(Outcome.Locked, (await rig.Put("board", memory ? ram : zone)).Outcome);
    }

    [Fact]
    public void VerifiedFanCountAndZeroRpmAreDistinctFromRequestedDuty()
    {
        var slot = HardwareReads.GraphicsSlot(new("RTX 5090 D", "fixture", FanPercent: 38, FanRpm: 0, Fan2: 0,
            Fan3: 0, MinMilliwatts: 400000, MaxMilliwatts: 600000, Policy1: Gpu.FanPolicy.Automatic) { FanCount = 3 });
        var device = HardwareReads.Device("gpu", "nvidia", DeviceCategory.Gpu, "", "", slot);
        using var router = new ThermalRouter();
        var projected = router.Describe(new(ImmutableDictionary<string, Device>.Empty.Add("gpu", device),
            [], [], null, null, false, false, [])).Devices["gpu"];
        var curve = projected.Find<FanCurve>()!;
        Assert.Equal(3, curve.Channels.Length);
        Assert.Equal(0, curve.Channels[0].Rpm);
        Assert.Null(curve.Channels[0].TargetPercent);
        Assert.False(curve.Channels[0].FollowsTemperature);
        Assert.Contains("零转速", curve.Channels[0].Motion);
        Assert.DoesNotContain(projected.Find<Telemetry>()!.Metrics, m => m.Key == "fanPercent");
    }

    [Fact]
    public void MatrixOnlyExposesDeviceLightingGlobalZonesAndSpeedTapOff()
    {
        Assert.Equal(new Edit.Zones(null, .1m, .2m), PeripheralReads.Translate(new SetGlobalDeadzone(.1m, .2m, true), null));
        Assert.Equal(new Edit.DeviceDynamicLighting(true), PeripheralReads.Translate(new DeviceDynamicLighting(true, true), null));
        Assert.IsType<Edit.DisableSpeedTap>(PeripheralReads.Translate(new DisableSpeedTap(true), null));
        Assert.Null(PeripheralReads.Translate(new SetGlobalDeadzone(.6m, 0, true), null));
        Assert.True(HardwareReads.ValidGameChat(40));
        Assert.False(HardwareReads.ValidGameChat(45));
    }
}
