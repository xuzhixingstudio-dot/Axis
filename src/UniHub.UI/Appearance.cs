using System.Collections.Immutable;
using System.Text.RegularExpressions;
using UniHub.Shared;

namespace UniHub.UI;

/// <summary>One lighting zone as reported by the bridge.</summary>
internal readonly record struct LightZone(string Zone, uint Rgb, bool Lit, string Mode);

/// <summary>
/// Everyday looks: brightness, color and light effects. They apply at once and can be taken back. Anything that affects
/// cooling, sound level, input or the picture is deliberately not listed here and keeps its confirmation.
/// </summary>
internal static class Appearance
{
    // Fixed-palette devices reject unlisted colors. Never silently substitute a nearby swatch.
    public static SetRgb? SolidColor(Rgb rgb, uint color) => !rgb.Palette.IsDefaultOrEmpty && rgb.Palette.Contains(color)
        ? new SetRgb(rgb.Colors.ToImmutableDictionary(p => p.Key, _ => color), Math.Max(1, rgb.Brightness)) : null;

    // Count what was read back, not what the device advertises or the last command requested.
    public static (string Board, string Memory, string Peripherals) DesktopStatus(IEnumerable<Device> devices)
    {
        var all = devices.ToArray();
        var lights = all.Where(d => d.Connected && d.Handle == HandleState.Acquired &&
                d.Capabilities.GetValueOrDefault(CapabilityId.Rgb) is { Health: Health.Healthy })
            .Select(d => d.Find<Lighting>()).OfType<Lighting>().ToArray();
        var zones = lights.Where(l => l.SupportsEffects).SelectMany(l => Zones(l.Status)).ToArray();
        var ram = lights.Select(l => l.Memory).FirstOrDefault(m => m is { Count: > 0, Degraded: false });
        var peripherals = all.Where(d => d.Category is DeviceCategory.Pointer or DeviceCategory.Keyboard or DeviceCategory.Audio
            or DeviceCategory.Controller or DeviceCategory.Deck).ToArray();
        var waiting = peripherals.Count(d => UiPolicy.SleepingPointer(d) ||
            d is { Connected: true, Category: DeviceCategory.Audio, HeadsetConnected: false });
        var online = peripherals.Count(d => d.Connected) - waiting;
        return (zones.Length == 0 ? Loc.Pending.Text : Loc.Lit.Format(zones.Count(z => z.Lit), zones.Length),
            ram == null ? Loc.Pending.Text : Loc.Modules.Format(ram.Count, Loc.Reported(ram.Mode)),
            peripherals.Length == 0 ? Loc.NoneFound.Text : waiting == 0 ? Loc.Online.Format(online, peripherals.Length)
                : Loc.OnlineAndWaiting.Format(online, peripherals.Length, waiting));
    }

    public static bool Direct(Patch change) => change is SetStaticBrightness or SetOnboard { Field: OnboardField.Color }
        or SetKeyboardEffect { AnalogLight: null } or SetLightEffect or SetMemoryLight or StaticColor or LightsOff or SetRgb
        or RestoreLighting or ReleaseLighting;

    /// <summary>The protocol still asks for an explicit approval. Choosing a look in the interface is that approval.</summary>
    public static Patch Approve(Patch change) => change switch
    {
        SetStaticBrightness b => b with { Confirmed = true },
        SetOnboard { Field: OnboardField.Color } c => c with { Confirmed = true },
        SetKeyboardEffect { AnalogLight: null } e => e with { Confirmed = true },
        _ => change
    };

    /// <summary>Commands that bring back what <paramref name="before"/> showed. Empty when the earlier look cannot be named exactly.</summary>
    public static ImmutableArray<Patch> Undo(Device before, Patch change)
    {
        var body = before.Find<StaticBrightness>();
        var light = before.Find<Lighting>();
        return change switch
        {
            SetStaticBrightness when body != null => [new SetStaticBrightness(body.Percent, true)],
            SetOnboard { Field: OnboardField.Color } when body?.Color is uint c => [new SetOnboard(OnboardField.Color, (int)c, true)],
            SetKeyboardEffect { AnalogLight: null } e when before.Find<KeyboardMatrix>() is { } matrix => Effect(matrix, e),
            SetRgb or LightsOff { Zone: null } when before.Find<Rgb>() is { } rgb => [new SetRgb(rgb.Colors, rgb.Brightness)],
            SetMemoryLight m when light?.Memory is { } ram => Memory(ram, m.Dimm),
            SetLightEffect e when light != null => Board(light, e.Zone),
            LightsOff { Zone: { } zone } => light == null ? [] : Board(light, zone),
            StaticColor or LightsOff when light != null => Everything(light),
            _ => []
        };
    }

    static ImmutableArray<Patch> Effect(KeyboardMatrix matrix, SetKeyboardEffect e)
    {
        if (matrix.Effects.FirstOrDefault(b => b.Effect == e.Effect) is not { } bank || e.Color != null && bank.Color == null) return [];
        var steps = ImmutableArray.CreateBuilder<Patch>();
        if (e.Speed != null || e.Direction != null || e.Color != null || e.Brightness != null)
            steps.Add(new SetKeyboardEffect(e.Effect, e.Speed == null ? null : bank.Speed, e.Direction == null ? null : bank.Direction,
                e.Color == null ? null : bank.Color, e.Brightness == null ? null : bank.Brightness, Confirmed: true));
        if (matrix.CurrentEffect != e.Effect) steps.Add(new SetKeyboardEffect(matrix.CurrentEffect, Confirmed: true));
        return steps.ToImmutable();
    }

    static ImmutableArray<Patch> Memory(MemoryLights ram, int? dimm)
    {
        var sticks = ram.Modules.IsDefault ? [] : ram.Modules.Where(m => dimm == null || m.Dimm == dimm).ToArray();
        var steps = sticks.Select(m => (Action: Action(m.Mode), Stick: m)).ToArray();
        if (steps.Length == 0 || steps.Any(s => s.Action == null || s.Action is MemoryAction.Static or MemoryAction.Breathing && s.Stick.Color == null))
            return ram.CanRestore ? [] : [new SetMemoryLight(MemoryAction.Restore)];
        SetMemoryLight Command((MemoryAction? Action, DimmLight Stick) s, int? target) => new(s.Action!.Value,
            s.Action is MemoryAction.Static or MemoryAction.Breathing ? s.Stick.Color!.Value : 0,
            s.Action is MemoryAction.Breathing or MemoryAction.Rainbow or MemoryAction.ColorCycle ? s.Stick.Speed : null, target);
        // One command when every stick showed the same thing, otherwise one per stick.
        var all = steps.Select(s => Command(s, null)).Distinct().ToArray();
        return dimm == null && all.Length == 1 ? [all[0]] : [.. steps.Select(s => Command(s, s.Stick.Dimm))];
    }
    internal static MemoryAction? Action(string mode) => mode.ToLowerInvariant() switch
    {
        "静态" or "static" => MemoryAction.Static, "呼吸" or "breathing" => MemoryAction.Breathing, "彩虹" or "rainbow" => MemoryAction.Rainbow, "色彩循环" or "colorcycle" or "color cycle" => MemoryAction.ColorCycle,
        "熄灯" or "off" => MemoryAction.Off, _ => null
    };

    // A bridge-wide restore can also touch RAM. Only a bridge-wide edit may use that fallback.
    static ImmutableArray<Patch> Board(Lighting light, string? zone, bool entireBridge = false)
    {
        if (!light.CanRestore && entireBridge) return [new RestoreLighting()];
        var names = light.Zones.Split('|', StringSplitOptions.RemoveEmptyEntries).Where(n => zone == null || n == zone).ToArray();
        var shown = Zones(light.Status);
        var steps = names.Select(n => shown.Where(z => z.Zone.Equals(n, StringComparison.OrdinalIgnoreCase)).Select(z => (Name: n, Light: (LightZone?)z)).FirstOrDefault()).ToArray();
        if (steps.Length == 0 || steps.Any(s => s.Light is not { } z || Mode(z) == null)) return [];
        SetLightEffect Command(LightZone z, string? target) => new(Mode(z)!.Value, z.Lit && Kind(z.Mode) != LightKind.Rainbow ? z.Rgb : 0, target);
        var all = steps.Select(s => Command(s.Light!.Value, null)).Distinct().ToArray();
        return zone == null && all.Length == 1 ? [all[0]] : [.. steps.Select(s => Command(s.Light!.Value, s.Name))];
    }

    // These commands reach the board and the memory together, so both have to be put back.
    static ImmutableArray<Patch> Everything(Lighting light)
    {
        if (!light.SupportsEffects && light.Memory == null) return light.CanRelease ? [] : [new ReleaseLighting()];
        var board = light.SupportsEffects && light.EffectsWritable ? Board(light, null, entireBridge: true) : [];
        var ram = light.Memory is { Writable: true } m ? Memory(m, null) : [];
        if (light.SupportsEffects && light.EffectsWritable && board.IsEmpty || light.Memory is { Writable: true } && ram.IsEmpty) return [];
        return board is [RestoreLighting] && light.Memory?.CanRestore != true ? board : [.. board, .. ram];
    }

    static LightEffect? Mode(LightZone z) => Kind(z.Mode) switch
    {
        LightKind.Static or LightKind.Off => LightEffect.Static, LightKind.Breathing => LightEffect.Breathing, LightKind.Rainbow => LightEffect.Rainbow, _ => null
    };

    public enum LightKind { Static, Breathing, Rainbow, Off, Other }
    /// <summary>The bridge reports mode names in Chinese, older builds in English.</summary>
    public static LightKind Kind(string mode) => mode.ToLowerInvariant() switch
    {
        "静态" or "static" => LightKind.Static, "呼吸" or "breathing" => LightKind.Breathing, "彩虹" or "rainbow" => LightKind.Rainbow,
        "关闭" or "熄灯" or "off" or "disabled" => LightKind.Off, _ => LightKind.Other
    };

    /// <summary>Zone lines read "NAME · NAME / mode #RRGGBB". A mode name may contain a space.</summary>
    public static LightZone[] Zones(string status) => [.. status.Split('\n')
        .Select(line => Regex.Match(line, @"^(?<z>.+?)\s+/\s+(?<m>\S.*?)\s+#(?<c>[0-9A-Fa-f]{6})"))
        .Where(m => m.Success)
        .SelectMany(m =>
        {
            uint rgb = Convert.ToUInt32(m.Groups["c"].Value, 16);
            var mode = m.Groups["m"].Value;
            bool lit = rgb != 0 && Kind(mode) != LightKind.Off || Kind(mode) is LightKind.Rainbow or LightKind.Other;
            return m.Groups["z"].Value.Split('·', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(z => new LightZone(z.ToUpperInvariant(), rgb, lit, mode));
        })];
}

/// <summary>
/// The one step that can be taken back. A burst on the same setting, such as dragging a brightness slider several times,
/// keeps the value from before the burst.
/// </summary>
internal sealed class UndoLedger
{
    public sealed record Entry(string DeviceId, string Slot, ImmutableArray<Write> Steps, DateTimeOffset At, int Irreversible = 0, bool Retry = false);
    public static readonly TimeSpan Burst = TimeSpan.FromSeconds(3);
    public Entry? Current { get; private set; }

    public Entry? Record(Device before, Patch change, DateTimeOffset now)
    {
        var slot = WriteQueue.SlotOf(change);
        if (Current is { Retry: false } last && last.DeviceId == before.Id && last.Slot == slot && now - last.At <= Burst)
            return Current = last with { At = now };
        var steps = Appearance.Undo(before, change);
        return Current = steps.IsEmpty ? null : new(before.Id, slot, [.. steps.Select(p => new Write(before.Id, p))], now);
    }

    public void RecordBatch(ImmutableArray<Write> steps, int irreversible) =>
        Current = steps.IsEmpty ? null : new("", "", steps, DateTimeOffset.MinValue, irreversible);

    public readonly record struct Result(int Restored, int Pending, int Irreversible)
    {
        public bool Complete => Pending + Irreversible == 0;
        public string Message => Complete ? Loc.Undone.Text : Loc.PartialUndo.Format(Restored, Pending + Irreversible);
    }

    // Steps for a single device can depend on each other (e.g. restore a bank before switching effects).
    // Leave that device's remaining steps in order on failure, but continue restoring other devices.
    public async Task<Result> Restore(Entry entry, Func<Write, Task<Reply>> execute)
    {
        var pending = new List<Write>();
        var blocked = new HashSet<string>();
        foreach (var step in entry.Steps)
        {
            if (!blocked.Contains(step.DeviceId) && await execute(step) is { Success: true }) continue;
            blocked.Add(step.DeviceId);
            pending.Add(step);
        }
        if (ReferenceEquals(Current, entry))
            Current = pending.Count == 0 ? null : entry with { Steps = [.. pending], Retry = true };
        return new(entry.Steps.Length - pending.Count, pending.Count, entry.Irreversible);
    }
}
