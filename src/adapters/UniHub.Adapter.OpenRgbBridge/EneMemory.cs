using System.ComponentModel;
using System.Diagnostics;
using UniHub.Shared;

namespace UniHub.Adapter.OpenRgbBridge;

internal interface IEneBus
{
    bool Matches(int address);
    EneFrame ReadFrame(int address);
    void WriteFrame(int address, EneFrame frame);
}

internal enum EneEffect : byte { Off, Static, Breathing, ColorCycle = 4, Rainbow = 5 }

// Slots follow ascending controller address, not the motherboard's silkscreen.
internal sealed record EneSetting(EneEffect Effect, uint Color = 0, byte? Speed = null, int? Dimm = null)
{
    internal static EneSetting From(MemoryRequest request) => new(request.Action switch
    {
        MemoryAction.Static => EneEffect.Static,
        MemoryAction.Breathing => EneEffect.Breathing,
        MemoryAction.ColorCycle => EneEffect.ColorCycle,
        MemoryAction.Rainbow => EneEffect.Rainbow,
        MemoryAction.Off => EneEffect.Off,
        _ => throw new ArgumentOutOfRangeException(nameof(request))
    }, request.Color, request.Speed, request.Dimm);

    internal bool Valid => Enum.IsDefined(Effect) && Color <= 0xFFFFFF && Speed is null or <= 4 &&
        Dimm is null or (>= 1 and <= 8) && (Color == 0 || Effect is EneEffect.Static or EneEffect.Breathing) &&
        (Speed == null || Effect is EneEffect.Breathing or EneEffect.ColorCycle or EneEffect.Rainbow);
}

// AUDA0-E6K5-0101 v2 stores each LED as red, blue, green. Preserve every LED independently.
internal sealed record EneFrame(byte Direct, byte Mode, byte Speed, byte Direction, string Rbg)
{
    internal const int Leds = 8;
    internal bool Supported => Direct == 0 && Mode <= 14 && Speed <= 4 && Direction <= 1 && Rbg.Length == 6 * Leds;
    internal string Label => Mode switch { 0 => "熄灯", 1 => "静态", 2 => "呼吸", 4 => "色彩循环", 5 => "彩虹", _ => $"模式 {Mode}" };
    internal uint? Color => Mode == 0 ? 0u : Mode is 1 or 2 && Rbg == string.Concat(Enumerable.Repeat(Rbg[..6], Leds))
        ? Convert.ToUInt32(Rbg[..2] + Rbg[4..6] + Rbg[2..4], 16) : null;

    internal EneFrame Target(MemoryRequest request) => Apply(EneSetting.From(request));

    internal EneFrame Apply(EneSetting setting)
    {
        if (!setting.Valid) throw new ArgumentOutOfRangeException(nameof(setting));
        uint rgb = setting.Color;
        var pixel = $"{(byte)(rgb >> 16):X2}{(byte)rgb:X2}{(byte)(rgb >> 8):X2}";
        return this with
        {
            Mode = (byte)setting.Effect, Speed = setting.Speed ?? Speed,
            Rbg = string.Concat(Enumerable.Repeat(pixel, Leds))
        };
    }

    internal IEnumerable<(int Register, byte Value)> Writes(bool changeSpeed = false)
    {
        if (!Supported) throw new InvalidDataException();
        byte[] colors = Convert.FromHexString(Rbg);
        for (int i = 0; i < colors.Length; ++i) yield return (0x8160 + i, colors[i]);
        if (changeSpeed) yield return (0x8022, Speed);
        yield return (0x8021, Mode);
        yield return (0x80A0, 1); // Volatile apply only. Direct and direction are never changed.
    }
}

internal sealed class EneMemory
{
    private readonly Lock gate = new();
    private EneFrame[]? baseline, expected;
    private readonly HashSet<int> modified = [];
    private string? fault;
    private long nextRead;
    private MemoryLights? last;
    private int[]? addresses;

    internal void Reset()
    {
        lock (gate)
        {
            addresses = null;
            baseline = expected = null;
            modified.Clear();
            last = null;
            fault = null;
            nextRead = 0;
        }
    }

    internal (Outcome, MemoryLights?) Execute(MemoryRequest request, CancellationToken token) =>
        ExecuteCore(request, null, token);

    internal (Outcome, MemoryLights?) SetEffect(EneSetting setting, CancellationToken token = default) =>
        setting.Valid ? ExecuteCore(null, setting, token) : (Outcome.Invalid, null);

    internal EneFrame[] Snapshot()
    {
        lock (gate) return expected == null || fault != null ? [] : [.. expected];
    }

    private (Outcome, MemoryLights?) ExecuteCore(MemoryRequest? request, EneSetting? setting, CancellationToken token)
    {
        lock (gate)
        {
            if (request?.Action == MemoryAction.Read && Environment.TickCount64 < nextRead)
                return (Outcome.Applied, last);
            foreach (var name in new[] { "LEDKeeper2", "ENE_DRAM_RGB_AIO", "OpenRGB" })
            {
                var processes = Process.GetProcessesByName(name);
                foreach (var p in processes) p.Dispose();
                if (processes.Length != 0)
                    return (Outcome.Locked, last = new(0, false, false, "", null, "原厂灯控正在运行，请先释放灯控后重试"));
            }
            nextRead = 0;
            var result = Piix.Transaction(bus => RunCore(bus, request, token, setting));
            last = result.Item2;
            nextRead = Environment.TickCount64 + 3000;
            return result;
        }
    }

    internal (Outcome, MemoryLights?) Run(IEneBus bus, MemoryRequest request, CancellationToken token = default) =>
        RunCore(bus, request, token, null);

    private (Outcome, MemoryLights?) RunCore(IEneBus bus, MemoryRequest? request, CancellationToken token, EneSetting? setting)
    {
        bool reading = request?.Action is MemoryAction.Read or MemoryAction.Retry;
        if (request != null && (!Enum.IsDefined(request.Action) || request.Color > 0xFFFFFF ||
            (reading || request.Action == MemoryAction.Restore
                ? request.Speed != null || request.Dimm != null
                : !EneSetting.From(request).Valid) ||
            request.Action is not (MemoryAction.Static or MemoryAction.Breathing) && request.Color != 0))
            return (Outcome.Invalid, null);
        bool writing = false;
        try
        {
            token.ThrowIfCancellationRequested();
            var found = Enumerable.Range(0x70, 8).Where(bus.Matches).ToArray();
            // Slot numbers refer to this exact ordered address set. Never replay a baseline
            // onto replacement DIMMs, even when both the count and the colors are identical.
            if (addresses != null && !addresses.SequenceEqual(found))
            {
                Reset();
                return (Outcome.Locked, new(found.Length, false, false, "", null, "内存灯条地址已变化，请重新读取"));
            }
            if (found.Length == 0) return (Outcome.NotFound, null);
            if ((request?.Dimm ?? setting?.Dimm) > found.Length) return (Outcome.Invalid, null);
            var current = found.Select(bus.ReadFrame).ToArray();
            MemoryLights State() => new(found.Length, fault == null, baseline != null && fault == null,
                current.All(f => f.Mode == current[0].Mode) ? current[0].Label : "混合",
                current.All(f => f.Color == current[0].Color) ? current[0].Color : null, fault, fault != null)
            {
                Modules = [.. current.Select((f, i) => new DimmLight(i + 1, f.Label, f.Color, f.Speed))]
            };
            if (current.Any(f => !f.Supported))
            {
                expected = null;
                return (Outcome.Locked, State() with { Writable = false, CanRestore = false, Notice = "当前灯效仅支持读取" });
            }
            if (reading)
            {
                // A fresh pull can adopt another owner's changes but must never restore over them.
                // A failed write instead retains its baseline across explicit verification.
                if (fault == null && expected != null && baseline != null)
                {
                    modified.RemoveWhere(i => current[i] != expected[i]);
                    if (modified.Count == 0) baseline = null;
                }
                if (request?.Action == MemoryAction.Retry) fault = null;
                addresses = found;
                expected = current;
                return (Outcome.Applied, State());
            }
            bool restoring = request?.Action == MemoryAction.Restore;
            if (fault != null || expected == null || !current.SequenceEqual(expected) ||
                restoring && baseline == null)
                return (Outcome.Locked, State());
            if (!restoring) setting ??= EneSetting.From(request!);
            var target = current.ToArray();
            var slots = Enumerable.Range(0, found.Length).Where(i => restoring ? modified.Contains(i) :
                setting!.Dimm == null || setting.Dimm == i + 1).ToArray();
            foreach (int i in slots)
            {
                target[i] = restoring ? baseline![i] : current[i].Apply(setting!);
                if (current[i].Direction != target[i].Direction)
                    return (Outcome.Locked, State() with { Notice = "方向已被外部修改" });
            }
            baseline ??= [.. current];
            foreach (int i in slots)
            {
                token.ThrowIfCancellationRequested();
                writing = true;
                if (modified.Add(i)) baseline[i] = current[i];
                bus.WriteFrame(found[i], target[i]);
                current[i] = bus.ReadFrame(found[i]);
                if (current[i] != target[i])
                {
                    fault = $"内存 {i + 1} 回读失配 · 目标 {target[i].Label} 速度 {target[i].Speed} {target[i].Rbg} · 实际 {current[i].Label} 速度 {current[i].Speed} {current[i].Rbg} (RBG)";
                    return (Outcome.ReadbackMismatch, State());
                }
            }
            expected = current;
            if (restoring) { baseline = null; modified.Clear(); }
            return (Outcome.Applied, State());
        }
        catch (Exception e) when (e is IOException or Win32Exception or OverflowException or OperationCanceledException)
        {
            if (writing) fault = "内存写入后未能确认回读，请重试";
            return (writing ? Outcome.ReadbackMismatch : Outcome.Locked,
                new(0, false, false, "", null, fault ?? "内存总线暂不可用", fault != null));
        }
    }
}
