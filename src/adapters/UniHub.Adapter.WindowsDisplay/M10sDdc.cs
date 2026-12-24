using System.Collections.Immutable;
using System.Runtime.Versioning;
using UniHub.Shared;

namespace UniHub.Adapter.WindowsDisplay;

public sealed class M10sDdc
{
    // DC option names are MCCS terms, not a mapping to Sony OSD profiles.
    // Reference returned 01 even though the capabilities list only declares 00/02/03/05.
    public static ImmutableDictionary<byte, ImmutableSortedDictionary<int, string>> Presets { get; } =
        new Dictionary<byte, ImmutableSortedDictionary<int, string>>
        {
            [0x14] = new Dictionary<int, string>
                { [5] = "6500 K", [8] = "9300 K", [11] = "自定义", [12] = "标准" }.ToImmutableSortedDictionary(),
            [0x60] = M10sMenu.Inputs,
            [0xDC] = new Dictionary<int, string>
                { [0] = "标准", [1] = "办公", [2] = "混合", [3] = "电影", [5] = "游戏" }.ToImmutableSortedDictionary()
        }.ToImmutableDictionary();

    private static readonly Dictionary<byte, ImmutableArray<int>> Standard = new()
    {
        [0x10] = [], [0x12] = []
    };

    private static readonly byte[] Gains = [0x16, 0x18, 0x1A];
    private static readonly Dictionary<byte, ImmutableArray<int>> Allowed = new()
    {
        [0x10] = [], [0x12] = [], [0x14] = [.. Presets[0x14].Keys],
        [0x16] = [], [0x18] = [], [0x1A] = [], [0x60] = [.. Presets[0x60].Keys],
        [0x62] = [], [0xDC] = [.. Presets[0xDC].Keys]
    };

    private static readonly IReadOnlyDictionary<byte, ImmutableArray<int>> NativeOptions =
        M10sMenu.Codes.ToDictionary(c => c, c => M10sMenu.Labels(c)?.Keys.ToImmutableArray() ?? []);

    private readonly Func<Output[]> topology;
    private readonly Func<string, Reading[]> read;
    private readonly Func<string, IEnumerable<byte>, Reading[]>? readSelected;
    private readonly Func<string, byte, int, Reading?> write;
    private readonly Dictionary<string, DdcSession> sessions = [];
    // Keep size and resolution together. Interleave the other menu pairs with brightness
    // and contrast so a periodic refresh never monopolizes the monitor for 32 GETs.
    private static readonly byte[][] Maintenance = [
        [0x51, 0xFF],
        .. M10sMenu.Codes.Where(c => c is not (0x51 or 0xFF) && !Standard.ContainsKey(c)).Chunk(2)
    ];
    private sealed class MenuCache(Output output)
    {
        internal Output Output { get; } = output;
        internal Dictionary<byte, Reading> Values { get; } = [];
        internal HashSet<byte> Pending { get; } = [];
        internal long? LastScan;
        internal int Step;

        internal byte[] Poll(TimeProvider clock)
        {
            if (LastScan is long last && clock.GetElapsedTime(last) >= TimeSpan.FromSeconds(30))
            {
                int step = Step++;
                if (Step == Maintenance.Length * 2)
                {
                    Step = 0;
                    LastScan = clock.GetTimestamp();
                }
                if (step % 2 == 0) return Maintenance[step / 2];
            }
            return [.. Standard.Keys];
        }
    }

    private readonly Dictionary<string, MenuCache> menus = [];
    private readonly TimeProvider clock = TimeProvider.System;
    private readonly Lock gate = new();

    [SupportedOSPlatform("windows")]
    public M10sDdc() : this(DisplayConfig.Read, source => PhysicalMonitor.ReadAll(source, true), PhysicalMonitor.WriteAndRead)
    {
        readSelected = PhysicalMonitor.ReadSelected;
    }

    public M10sDdc(Func<Output[]> topology, Func<string, Reading[]> read, Func<string, byte, int, Reading?> write)
    {
        this.topology = topology;
        this.read = read;
        this.write = write;
    }

    internal M10sDdc(Func<Output[]> topology, Func<string, Reading[]> read, Func<string, byte, int, Reading?> write,
        Func<string, IEnumerable<byte>, Reading[]> selected, TimeProvider time) : this(topology, read, write)
    {
        readSelected = selected;
        clock = time;
    }

    private Reading[] ReadMenu(Output target, byte[]? requested, bool full)
    {
        if (readSelected == null) return read(target.Source);
        if (requested is { Length: 0 }) return [];
        if (!menus.TryGetValue(target.Id, out var menu) || menu.Output != target)
            menus[target.Id] = menu = new(target);

        // Explicit edits always pull only their own fields, even before the first poll.
        full |= requested == null && menu.LastScan == null;
        var codes = full ? M10sMenu.Codes.ToArray() : requested ?? menu.Poll(clock).Union(menu.Pending).ToArray();
        var fresh = full ? read(target.Source) : readSelected(target.Source, codes);
        if (full || fresh.Length == 0 || fresh.All(r => DdcBus.IsTransient(r.Error)))
        {
            menu.Values.Clear();
            menu.LastScan = null;
            menu.Step = 0;
        }
        foreach (byte code in codes) menu.Values.Remove(code);
        foreach (var r in fresh)
        {
            menu.Values[r.Code] = r;
            if (r.Error == null) menu.Pending.Remove(r.Code);
        }
        if (full && fresh.Any(r => r.Error == null))
        {
            menu.LastScan = clock.GetTimestamp();
            foreach (var r in fresh.Where(r => DdcBus.IsTransient(r.Error))) menu.Pending.Add(r.Code);
        }
        return [.. menu.Values.Values];
    }

    private DdcSession Open(string id, out DisplaySample? sample, DisplaySample? previous = null,
        byte[]? confirm = null, bool full = false)
    {
        if (!sessions.TryGetValue(id, out var session)) sessions[id] = session = new(id, write);
        var outputs = topology();
        var target = outputs.SingleOrDefault(o => o.Id == id);
        var approved = target != null && Codec.CanProbe(target, outputs) && (previous == null || previous.Output == target);
        DisplaySample? current = null;
        if (approved)
        {
            // Repeat only the requested fields. Never reuse a snapshot after a topology change.
            if (!Codec.IsM10s(target!))
            {
                var values = readSelected == null ? read(target!.Source) : readSelected(target!.Source, Standard.Keys);
                current = new(target!, [.. values.Where(r => Standard.ContainsKey(r.Code))]);
            }
            else current = new(target!, ReadMenu(target!, confirm, full));
        }
        if (!approved || !Codec.IsM10s(target!)) menus.Remove(id);
        session.Refresh(() => current == null ? [] : [current],
            current != null && !Codec.IsM10s(current.Output) ? Standard :
            current?.Ddc.Any(r => r.Parameter.HasValue) == true ? NativeOptions : Allowed);
        // Drop the old per-device fault state only on a real detach, never on a failed GET.
        if (target is null || !target.Active) sessions.Remove(id);
        sample = current;
        return session;
    }

    private byte[]? Target(byte code) => readSelected == null ? null :
        M10sMenu.Codes.Contains(code) ? [code] : [];

    public DisplayDdc ReadFull(string id)
    {
        lock (gate) return Open(id, out _, full: true).Read();
    }

    public DisplayDdc ReadGroup(string id, M10sGroup group)
    {
        lock (gate) return Open(id, out _, confirm: [.. M10sMenu.Group(group)]).Read();
    }

    public DisplayDdc Recheck(string id, byte code)
    {
        lock (gate)
        {
            var initial = Open(id, out var before, confirm: Target(code)).Read();
            if (!initial.Items.TryGetValue(code, out var first)) return initial;
            var session = Open(id, out var sample, before, Target(code));
            if (sample?.Ddc.SingleOrDefault(r => r.Code == code) is { Error: null } reading &&
                (Codec.IsM10s(sample.Output) && reading.Parameter.HasValue ? M10sMenu.Control(reading, code != 0xE0 || sample.Output.HdrEnabled == false)
                    : Codec.Control(reading, Allowed.TryGetValue(code, out var options), options)) is { Access: Access.ReadWrite, Health: Health.Healthy } second &&
                first.Value == second.Value && first.Range == second.Range)
                session.Verified(second);
            return session.Read();
        }
    }

    public DisplayDdc Read(string id)
    {
        lock (gate) return Open(id, out _).Read();
    }

    public DisplayDdc Read(string id, out string[] diagnostics)
    {
        lock (gate)
        {
            var session = Open(id, out var current);
            diagnostics = current == null ? ["未找到独立启用的物理输出。"]
                : current.Ddc.Length == 0 ? ["无法取得唯一的物理显示器句柄。"]
                : current.Ddc.Select(r => r.Explain(current.Output.HdrEnabled)).OfType<string>().ToArray();
            var snapshot = session.Read();
            diagnostics = [.. diagnostics, .. snapshot.Diagnostics];
            return snapshot;
        }
    }

    // Only an explicit caller can retry. Recheck performs two fresh reads without replaying the old patch.
    public (Outcome Result, DisplayDdc Actual) Retry(string id, SetVcp patch)
    {
        lock (gate)
        {
            var snapshot = Recheck(id, patch.Code);
            return snapshot.Items.GetValueOrDefault(patch.Code)?.Access == Access.ReadWrite
                ? Apply(id, patch) : (Outcome.Locked, snapshot);
        }
    }

    public (Outcome Result, DisplayDdc Actual) RestoreRgbDefaults(string id)
    {
        lock (gate)
        {
            var session = Open(id, out var sample, confirm: Gains);
            var before = session.Read();
            foreach (var code in Gains)
            {
                if (!before.Items.TryGetValue(code, out var item)) return (Outcome.NotFound, before);
                if (item.Access != Access.ReadWrite) return (Outcome.Locked, before);
            }
            session = Open(id, out _, sample, Gains);
            var confirmed = session.Read();
            if (Gains.Any(code => !Stable(before.Items[code], confirmed)))
                return Unstable(confirmed, "RGB");
            foreach (var code in Gains)
            {
                if (before.Items[code].Value == 100) continue;
                var result = Submit(id, session, new(code, 100));
                if (result != Outcome.Applied) return (result, session.Read());
            }
            return (Outcome.Applied, session.Read());
        }
    }

    private static bool Stable(Vcp first, DisplayDdc fresh) =>
        fresh.Items.TryGetValue(first.Code, out var second) && second.Access == Access.ReadWrite &&
        first.Value == second.Value && first.Range == second.Range && first.Options.SequenceEqual(second.Options);

    private static (Outcome, DisplayDdc) Unstable(DisplayDdc fresh, string name) =>
        (Outcome.Locked, fresh with { Diagnostics = fresh.Diagnostics.Add($"{name} 两次读数不一致，未写入。请重新读取。") });

    private Outcome Submit(string id, DdcSession session, SetVcp patch)
    {
        Outcome result;
        try { result = session.Apply(patch); }
        catch (IOException) { result = Outcome.ReadbackMismatch; }
        if (menus.TryGetValue(id, out var menu))
        {
            if (result == Outcome.Applied)
                menu.Values[patch.Code] = menu.Values[patch.Code] with { Value = patch.Value };
            else if (result == Outcome.ReadbackMismatch)
            {
                menu.Values.Remove(patch.Code);
                menu.Pending.Add(patch.Code);
            }
        }
        return result;
    }

    public (Outcome Result, DisplayDdc Actual) Apply(string id, SetVcp patch)
    {
        lock (gate)
        {
            var session = Open(id, out var sample, confirm: Target(patch.Code));
            if (session.Read().Items.GetValueOrDefault(patch.Code) is { Access: Access.ReadWrite } first)
            {
                session = Open(id, out _, sample, Target(patch.Code));
                var fresh = session.Read();
                if (!Stable(first, fresh)) return Unstable(fresh, $"VCP 0x{patch.Code:X2}");
            }
            var result = Submit(id, session, patch);
            if (result == Outcome.Applied && patch.Code is 0xE0 or 0x14 &&
                sample?.Ddc.Any(r => r.Parameter.HasValue) == true)
            {
                if (menus.TryGetValue(id, out var menu))
                {
                    menu.Pending.UnionWith(M10sMenu.Group(M10sGroup.Color));
                    if (patch.Code == 0xE0) menu.Pending.UnionWith(M10sMenu.Group(M10sGroup.Picture));
                }
                // Keep the independent preset check. Related fields refresh on the next poll.
                session = Open(id, out _, sample, Target(patch.Code));
                if (session.Read().Items.GetValueOrDefault(patch.Code) is not { Access: Access.ReadWrite } verified ||
                    verified.Value != patch.Value)
                {
                    session.Mismatch(patch);
                    result = Outcome.ReadbackMismatch;
                }
            }
            return (result, session.Read());
        }
    }
}
