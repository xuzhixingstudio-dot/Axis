using UniHub.Shared;

namespace UniHub.UI;

/// <summary>
/// Ordered hardware writes. Devices run side by side, one device runs one write at a time, and a newer value for the same
/// setting replaces the one still waiting. Nothing a user clicks is dropped silently. Used from the UI thread only.
/// </summary>
internal sealed class WriteQueue
{
    /// <summary>Scenes, maintenance and batches across devices. Runs alone, in the order it was requested.</summary>
    public const string Everything = "*";

    public static string SlotOf(RestoreIgnoredDevices restore) =>
        "restore:" + string.Join(",", restore.DeviceIds.Order(StringComparer.Ordinal));
    public static string SlotOf(IgnoreUnmatchedDevices ignore) =>
        "ignore:" + string.Join(",", ignore.Keys.Order(StringComparer.Ordinal));

    sealed record Job(long Order, string Slot, Func<Task> Run);
    sealed class Lane { public readonly List<Job> Waiting = []; public string? Running; public bool Idle => Running == null && Waiting.Count == 0; }

    readonly Dictionary<string, Lane> lanes = [];
    long order;
    bool closed;

    public event Action<string>? Drained;
    public event Action<Exception>? Failed;

    public bool Running(string slot) => lanes.Values.Any(l => l.Running == slot);
    public bool Busy => lanes.Values.Any(l => !l.Idle);
    public bool Pending(string lane) => Occupied(Everything) || (lane == Everything ? Busy : Occupied(lane));
    bool Occupied(string lane) => lanes.TryGetValue(lane, out var l) && !l.Idle;

    public void Post(string lane, string slot, Func<Task> run)
    {
        if (closed) return;
        if (!lanes.TryGetValue(lane, out var l)) lanes[lane] = l = new();
        l.Waiting.RemoveAll(j => Replaces(slot, j.Slot));
        l.Waiting.Add(new(order++, slot, run));
        Pump();
    }

    public void Close()
    {
        closed = true;
        foreach (var l in lanes.Values) l.Waiting.Clear();
    }

    /// <summary>"fan" replaces "fan:1", so handing cooling back never waits behind a stale speed.</summary>
    internal static bool Replaces(string next, string waiting) => waiting == next || waiting.StartsWith(next + ":", StringComparison.Ordinal);

    void Pump()
    {
        // Snapshot: a job may finish synchronously and post again.
        foreach (var (name, lane) in lanes.ToArray())
        {
            if (lane.Running != null || lane.Waiting.Count == 0) continue;
            var job = lane.Waiting[0];
            var others = lanes.Where(p => p.Key != name);
            bool blocked = name == Everything
                ? others.Any(p => p.Value.Running != null || p.Value.Waiting.Any(j => j.Order < job.Order))
                : lanes.TryGetValue(Everything, out var all) && (all.Running != null || all.Waiting.Any(j => j.Order < job.Order));
            if (blocked) continue;
            lane.Waiting.RemoveAt(0);
            lane.Running = job.Slot;
            Run(name, lane, job);
        }
    }

    async void Run(string name, Lane lane, Job job)
    {
        try { await job.Run(); }
        catch (Exception e) { if (!closed) Failed?.Invoke(e); }
        lane.Running = null;
        if (closed) return;
        if (lane.Idle) Drained?.Invoke(name);
        Pump();
    }

    /// <summary>Which setting a command changes. Only commands with the same slot replace each other.</summary>
    public static string SlotOf(Patch change) => change switch
    {
        SetVcp v => $"vcp:{v.Code}",
        SetDisplayTuning t => $"vcp:{(byte)t.Field}",
        SetDisplayPicturePreset => "vcp:224",
        SetDpi d => $"dpi:{d.ActiveIndex}",
        SetDpiAxes d => $"dpi:{d.Index}",
        SelectDpiStage or SelectStage => "dpi-stage",
        PatchEndpoint { MakeDefault: true } p => p.Communications ? "route:call" : "route:play",
        PatchEndpoint p => $"port:{p.EndpointId}:{(p.Volume != null ? "level" : "")}{(p.Muted != null ? "mute" : "")}",
        SetMicrophone m => $"mic:{(m.Gain != null ? "gain" : "")}{(m.Muted != null ? "mute" : "")}",
        SaveGameProfile r => $"rule:{r.Rule.ProcessName}",
        SetOnboard s => $"onboard:{s.Field}",
        SetKeyActuation k => $"key-point:{k.KeyId}",
        SetKeyDeadzone k => $"key-zone:{k.KeyId}",
        SetKeyRapidTrigger k => $"key-rapid:{k.KeyId}",
        SetKeyBinding k => $"key-map:{k.KeyId}:{k.Fn}",
        SetKeyboardEffect e => $"effect:{e.Effect}:{(e.Speed != null ? "s" : "")}{(e.Direction != null ? "d" : "")}{(e.Color != null ? "c" : "")}{(e.Brightness != null ? "b" : "")}{(e.AnalogLight != null ? "a" : "")}",
        SetTouchBar t => $"touch:{(t.Gesture is { } g ? $"swipe-{g}" : t.Enabled != null ? $"mode-{t.Mode}" : "select")}",
        SetSideLever l => $"lever:{(l.Enabled != null ? $"mode-{l.Mode}" : "select")}",
        SetPointerButton b => $"button:{b.Value.Button}:{b.Value.Shift}",
        SetDuty f => $"fan:{f.Index}",
        FollowTemperature f => $"fan:{f.Index}",
        RestoreAuto r => r.Index is int i ? $"fan:{i}" : "fan",
        SetTemperatureTarget => "fan-target",
        LightsOff { Zone: { } zone } => $"light:board:{zone}",
        SetLightEffect l => l.Zone == null ? "light:board" : $"light:board:{l.Zone}",
        SetMemoryLight m => m.Dimm == null ? "light:memory" : $"light:memory:{m.Dimm}",
        StaticColor or LightsOff or RestoreLighting or ReleaseLighting or SetRgb => "light",
        SetControl c => $"control:{c.OperationId}",
        SetHdr h => $"hdr:{h.Output}",
        SetDeckBinding b => $"deck:{b.Binding.Index}",
        ControlScreen s => s.Action switch
        {
            ScreenAction.On or ScreenAction.Off or ScreenAction.Standby => "tv:power",
            ScreenAction.Hdmi or ScreenAction.SwitchInput => "tv:input",
            ScreenAction.Launch or ScreenAction.Toast => $"tv:{s.Action}:{s.Text}",
            _ => $"tv:{s.Action}"
        },
        _ => change.GetType().Name
    };
}
