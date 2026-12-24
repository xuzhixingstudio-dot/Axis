using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.Ipc;

public sealed partial class UnifiedLiveHubClient
{
    private static ImmutableArray<Scene> Scenes(IEnumerable<Device> devices)
    {
        var scenes = ImmutableArray.CreateBuilder<Scene>();
        var primary = devices.FirstOrDefault(d => d.Id == "display")?.Find<DisplayTopology>()?.Layout.Primary;
        var monitor = devices.Where(d => d.Find<DisplayDdc>()?.Items.ContainsKey(16) == true)
            .OrderByDescending(d => d.Id == "display/" + primary).ThenBy(d => d.Id, StringComparer.Ordinal).FirstOrDefault();
        var board = devices.FirstOrDefault(d => d.Id == "board");
        var gpu = devices.FirstOrDefault(d => d.Id == "gpu");
        if (board?.Find<PowerPlan>() is { } plan && gpu?.Find<GpuPowerLimit>() is { } limit &&
            gpu.Find<FanCurve>() is { Channels.Length: > 0 } graphics)
        {
            var balanced = new Write(board.Id, new SetPowerPlan(Plan.Balanced, plan.UsbSelectiveSuspend));
            Write Cooling(string device, int index, string source) => new(device,
                new FollowTemperature(index, source) { Points = [new(30, 40), new(55, 70), new(75, 100)] });
            var cooling = Enumerable.Range(0, graphics.Channels.Length).Select(i => Cooling("gpu", i, "GPU")).ToList();
            var auto = Enumerable.Range(0, graphics.Channels.Length).Select(i => new Write("gpu", new RestoreAuto(i))).ToList();
            if (board.Find<FanCurve>() is { } fans)
            {
                for (int i = 0; i < fans.Channels.Length; i++)
                {
                    if (fans.Channels[i].ZeroForbidden) continue; // Pump always needs separate consent.
                    var key = i == 0 ? "fan.1" : $"fan.{i}";
                    if (board.Find<Telemetry>()?.Metrics.Any(m => m.Key == key && m.Value > 0) != true) continue;
                    cooling.Add(Cooling("board", i, "CPU Tctl"));
                    auto.Add(new("board", new RestoreAuto(i)));
                }
            }
            scenes.Add(new("performance", "极致性能", [balanced, .. cooling, new("gpu", new SetPowerLimit((int)limit.Range.Max))]));
            if (limit.DefaultWatts is int normal && limit.Range.Contains(normal))
                scenes.Add(new("balanced", string.IsNullOrEmpty(plan.Guidance) ? "日常平衡" : "日常平衡 · 双 CCD 推荐",
                    [balanced, .. auto, new("gpu", new SetPowerLimit(limit.DefaultWatts.Value))]));
            Write? dim = board.Find<Lighting>() is { EffectsWritable: true, CanRestore: false }
                ? new(board.Id, new SetLightEffect(LightEffect.Static, 0))
                : monitor?.Find<DisplayDdc>()?.Items.GetValueOrDefault((byte)16) is { Access: Access.ReadWrite } brightness
                    ? new(monitor.Id, new SetVcp(16, Math.Min(25, brightness.Value))) : null;
            if (dim != null)
                scenes.Add(new("quiet", "静音暗室", [balanced, new("gpu", new SetPowerLimit((int)Math.Clamp(limit.Range.Max * 0.75m, limit.Range.Min, limit.Range.Max))), dim]));
        }
        if (monitor != null)
        {
            var brightnessRange = monitor.Find<DisplayDdc>()!.Items[16].Range;
            SetVcp Brightness(int percent) => new(16, (int)Math.Round(brightnessRange.Max * percent / 100));
            scenes.Add(new("day", "日常桌面", [new(monitor.Id, Brightness(70))]));
            var lights = devices.Where(d => d.Find<Lighting>() is { CanRestore: false, CanRelease: false } &&
                d.Capabilities[CapabilityId.Rgb].Access == Access.ReadWrite);
            scenes.Add(new("night", "暗室护眼", [new(monitor.Id, Brightness(25)),
                .. lights.Select(d => new Write(d.Id, new LightsOff()))]));
        }
        if (devices.FirstOrDefault(d => d.Id == "display")?.Find<DisplayTopology>() is { } top &&
            top.Outputs.FirstOrDefault(s => s.Model.Contains("TV", StringComparison.OrdinalIgnoreCase)) is { } tv)
        {
            var layout = new Layout(tv.Id, top.Outputs.ToImmutableDictionary(s => s.Id,
                s => new ScreenState(s == tv, s == tv && top.Layout.Screens[s.Id].Hdr)));
            scenes.Add(new("cinema", "影院客厅", [new("display", new SetLayout(layout))]));
        }
        scenes.Add(new("competitive", "竞技零干扰", [], true));
        return scenes.ToImmutable();
    }

    private void ClearScene()
    {
        automatic = null;
        if (active == "competitive") competitive = priorCompetitive;
        active = null;
        preview = false;
        lock (history) undo.Clear();
    }

    private Write? Value(Write write)
    {
        var d = current!.Devices.GetValueOrDefault(write.DeviceId);
        int? index = FanIndex(write.Change);
        if (index is int i && d?.Find<FanCurve>()?.Channels.ElementAtOrDefault(i) is { } channel)
            return new(d.Id, channel.FollowsTemperature ? new FollowTemperature(i, channel.Source) { Points = channel.Curve, Timing = channel.Timing } :
                channel.TargetPercent is int duty ? new SetDuty(i, duty) : new RestoreAuto(i));
        return write.Change switch
        {
            SetPowerPlan when d?.Find<PowerPlan>() is { } p => new(d.Id, new SetPowerPlan(p.Mode, p.UsbSelectiveSuspend)),
            SetPowerLimit when d?.Find<GpuPowerLimit>() is { } limit => new(d.Id, new SetPowerLimit(limit.Watts)),
            SetVcp v when d?.Find<DisplayDdc>()?.Items.GetValueOrDefault(v.Code) is { } item =>
                new(d.Id, new SetVcp(v.Code, item.Value)),
            SetLayout when d?.Find<DisplayTopology>() is { } top => new(d.Id, new SetLayout(top.Layout)),
            _ => null
        };
    }

    private static int? FanIndex(Patch patch) => patch switch
    {
        SetDuty s => s.Index, FollowTemperature f => f.Index, RestoreAuto r => r.Index, _ => null
    };

    private static byte? DisplayCode(Patch patch) => patch switch
    {
        SetVcp v => v.Code, SetDisplayTuning tuning => (byte)tuning.Field,
        SetDisplayPicturePreset => 0xe0, SetDisplaySizeMode => 0xff, _ => null
    };

    internal static bool Overlaps(Write manual, Write saved)
    {
        if (manual.DeviceId != saved.DeviceId || manual.Change.Id != saved.Change.Id) return false;
        if (manual.Change.Id == CapabilityId.DisplayDdc)
            return manual.Change is RestoreRgbGains ? DisplayCode(saved.Change) is 0x16 or 0x18 or 0x1a :
                DisplayCode(manual.Change) == DisplayCode(saved.Change);
        if (manual.Change.Id == CapabilityId.FanCurve)
            return manual.Change is RestoreAuto { Index: null } ||
                FanIndex(manual.Change) == FanIndex(saved.Change);
        return true;
    }

    private static bool Same(Write? a, Write b) => (a?.Change, b.Change) switch
    {
        (FollowTemperature f, FollowTemperature g) => f.Index == g.Index && f.Source == g.Source && f.Timing == g.Timing && f.Nodes.SequenceEqual(g.Nodes),
        (SetLayout x, SetLayout y) => x.Layout.Primary == y.Layout.Primary &&
            x.Layout.Screens.Count == y.Layout.Screens.Count &&
            x.Layout.Screens.All(p => y.Layout.Screens.GetValueOrDefault(p.Key) == p.Value),
        _ => a == b
    };

    private async Task<Reply> StartScene(Scene scene)
    {
        priorCompetitive = competitive;
        foreach (var write in scene.Changes)
        {
            var operation = Operation(write);
            await operation.WaitAsync().ConfigureAwait(false);
            Reply reply;
            try
            {
                Write? before = write.Change is LightsOff or SetLightEffect ? new(write.DeviceId,
                    current!.Devices[write.DeviceId].Find<Lighting>()?.Bridge == "LampArray"
                        ? new ReleaseLighting() : new RestoreLighting()) : Value(write);
                if (Same(before, write)) continue;
                reply = before == null ? new Reply(Outcome.Locked, current!, [write]) :
                    await Dispatch(write).ConfigureAwait(false);
                if (reply.Success)
                {
                    if (before!.Change is not RestoreLighting || current!.Devices[write.DeviceId].Find<Lighting>()?.CanRestore == true)
                        lock (history) undo.Add((before, write));
                    preview = write.Change is SetLayout;
                }
            }
            finally { operation.Release(); }
            if (!reply.Success)
            {
                var restored = await RestoreScene(compensating: true).ConfigureAwait(false);
                if (!restored.Success)
                {
                    active = scene.Id;
                    Publish();
                }
                return reply with { State = current!, Outcome = restored.Success ? reply.Outcome : Outcome.Partial,
                    Skipped = [.. reply.Skipped, .. restored.Skipped] };
            }
        }
        if (scene.Competitive) competitive = true;
        active = scene.Id;
        lock (publish) current = current! with { ActiveScene = active, Competitive = competitive };
        return new(Outcome.Applied, current, []);
    }

    private async Task<Reply> RestoreScene(bool compensating = false)
    {
        if (preview) return await Dispatch(new ResolveDisplay(false)).ConfigureAwait(false);
        (Write Before, Write Applied)[] restore;
        lock (history) restore = undo.ToArray();
        List<Write> skipped = [];
        foreach (var entry in restore.Reverse())
        {
            var (before, applied) = entry;
            var operation = Operation(applied);
            await operation.WaitAsync().ConfigureAwait(false);
            try
            {
                lock (history) if (!undo.Contains(entry)) continue;
                var device = current!.Devices.GetValueOrDefault(applied.DeviceId);
                var light = device?.Find<Lighting>();
                bool owned = before.Change switch
                {
                    RestoreLighting => light?.CanRestore == true,
                    ReleaseLighting => light?.CanRelease == true,
                    _ when compensating && applied.Change is FollowTemperature or RestoreAuto or SetPowerLimit => true,
                    _ => Same(Value(applied), applied)
                };
                if (!owned)
                {
                    skipped.Add(before);
                    // A verified external edit supersedes our value. Missing/unavailable devices remain pending.
                    if (device is { Connected: true, Handle: HandleState.Acquired } &&
                        device.Capabilities.GetValueOrDefault(applied.Change.Id) is { Health: Health.Healthy, Access: Access.ReadWrite } &&
                        Value(applied) != null) lock (history) undo.Remove(entry);
                    continue;
                }
                if (!(await Dispatch(before).ConfigureAwait(false)).Success) { skipped.Add(before); continue; }
                lock (history) undo.Remove(entry);
            }
            finally { operation.Release(); }
        }
        lock (history) if (undo.Count == 0) ClearScene();
        return new(skipped.Count == 0 ? Outcome.Applied : Outcome.Partial, Publish(), [.. skipped]);
    }
}
