using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.Adapter.QmkVia;

// Supplied by the trusted host, never inferred from a family match or a user pack.
public sealed record BoardDefinition(ushort Vid, ushort Pid, ushort Version, byte Rows, byte Columns,
    LightingKind Lights = LightingKind.None, bool AllowRemap = false, bool AllowLighting = false,
    byte MaxMode = 1, bool AllowMacros = false, MacroDelayEncoding MacroDelay = MacroDelayEncoding.QmkDecimal);

public sealed record Snapshot(ushort Version, byte Layers, byte Rows, byte Columns,
    ImmutableArray<ushort> Keycodes, Lighting? Lights)
{
    internal int Index(Position p) => p.Layer < Layers && p.Row < Rows && p.Column < Columns
        ? (p.Layer * Rows + p.Row) * Columns + p.Column : throw new ArgumentOutOfRangeException(nameof(p));

    public ushort KeyAt(Position p) => Keycodes[Index(p)];
}

public sealed record KeyResult(Outcome Outcome, ushort Target, ushort? Actual);
public sealed record LightingResult(Outcome Outcome, Lighting? Target, Lighting? Actual);

public sealed partial class Driver : IDisposable
{
    private readonly Lock gate = new();
    private readonly Device device;
    private readonly Func<Channel> open;
    private Channel? channel;
    private BoardDefinition? board;
    private ushort version;
    private bool disposed;
    private volatile bool releasing;
    public Snapshot? Current { get; private set; }
    public Access KeysAccess { get; private set; }
    public Access LightsAccess { get; private set; }

    public Driver(Device device) : this(device, device.Open) { }
    internal Driver(Device device, Func<Channel> open) => (this.device, this.open) = (device, open);

    private byte[] Ask(byte[] request)
    {
        if (releasing) throw new OperationCanceledException("正在释放键盘。");
        return channel!.Exchange(request, version, board?.Lights ?? LightingKind.None);
    }

    public Snapshot Pull(BoardDefinition? definition = null)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            Close();
            if (definition is not null && (definition.Vid != device.Vid || definition.Pid != device.Pid ||
                definition.Rows == 0 || definition.Columns == 0 || !Enum.IsDefined(definition.Lights)))
                throw new ArgumentException("键盘定义或矩阵不匹配。", nameof(definition));

            try
            {
                channel = open();
                version = Codec.Protocol(Ask(Codec.Version()));
                if (definition is not null && definition.Version != version)
                    throw new InvalidDataException("固件 VIA 版本与键盘定义不符。");
                byte layers = Ask(Codec.Layers())[0];
                if (layers == 0) throw new InvalidDataException("动态层数为零。");

                // VIA does not report matrix dimensions. Never infer them from zero-filled bytes.
                if (definition is null) return Current = new(version, layers, 0, 0, [], null);
                board = definition;
                int bytes = layers * board.Rows * board.Columns * 2;
                if (bytes > ushort.MaxValue) throw new InvalidDataException("矩阵超出 VIA 地址范围。");
                var keys = ImmutableArray.CreateBuilder<ushort>(bytes / 2);
                for (int offset = 0; offset < bytes; offset += Codec.BlockSize)
                {
                    int count = Math.Min(Codec.BlockSize, bytes - offset);
                    var data = Ask(Codec.Block(offset, count));
                    for (int i = 0; i < count; i += 2) keys.Add(Codec.Word(data.AsSpan(i)));
                }
                var lights = board.Lights == LightingKind.None ? null : ReadLights();
                Current = new(version, layers, board.Rows, board.Columns, keys.MoveToImmutable(), lights);
                if (board.AllowRemap) KeysAccess = Access.ReadWrite;
                if (lights is not null && board.AllowLighting) LightsAccess = Access.ReadWrite;
                return Current;
            }
            catch { Close(); throw; }
        }
    }

    private Lighting ReadLights()
    {
        byte[] Read(Field field) => Ask(Codec.Light(version, board!.Lights, field));
        byte value = Read(Field.Brightness)[0];
        byte mode = Read(Field.Mode)[0];
        byte speed = Read(Field.Speed)[0];
        var color = Read(Field.Color);
        return new(mode, speed, new(color[0], color[1], value));
    }

    private ushort Read(Position p) => Codec.Word(Ask(Codec.Key(p)));

    public ushort ReadKey(Position p)
    {
        lock (gate)
        {
            var state = Current ?? throw new InvalidOperationException("请先读取键盘。");
            int index = state.Index(p);
            try
            {
                ushort actual = Read(p);
                Current = state with { Keycodes = state.Keycodes.SetItem(index, actual) };
                return actual;
            }
            catch { Close(); throw; }
        }
    }

    public KeyResult SetKey(Position p, ushort target, bool confirmed = false)
    {
        lock (gate)
        {
            if (KeysAccess != Access.ReadWrite || Current is not { } state) return new(Outcome.Locked, target, null);
            if (!confirmed) return new(Outcome.ConfirmationRequired, target, null);
            if (!Codec.CanBind(target) || p.Layer >= state.Layers || p.Row >= state.Rows || p.Column >= state.Columns)
                return new(Outcome.Invalid, target, null);
            try
            {
                ushort actual = Read(p);
                bool stale = actual != state.KeyAt(p);
                if (!stale && actual != target)
                {
                    Ask(Codec.Bind(p, target));
                    actual = Read(p);
                }
                Current = state with { Keycodes = state.Keycodes.SetItem(state.Index(p), actual) };
                if (stale || actual != target) KeysAccess = Access.Read;
                return new(stale ? Outcome.Locked : actual == target ? Outcome.Applied : Outcome.ReadbackMismatch,
                    target, actual);
            }
            catch { Close(); throw; }
        }
    }

    // Each field has its own command and independent readback. HSV uses brightness for V.
    public LightingResult SetBrightness(int percent, bool confirmed = false) =>
        percent is < 0 or > 100 ? new(Outcome.Invalid, null, Current?.Lights) :
        Change(Field.Brightness, s => s with { Color = s.Color with { Value = Codec.Brightness(percent) } }, confirmed);
    public LightingResult SetMode(byte mode, bool confirmed = false) =>
        Change(Field.Mode, s => s with { Mode = mode }, confirmed);
    public LightingResult SetSpeed(byte speed, bool confirmed = false) =>
        Change(Field.Speed, s => s with { Speed = speed }, confirmed);
    public LightingResult SetHsv(Hsv color, bool confirmed = false) =>
        Change(Field.Color, s => s with { Color = color }, confirmed);

    private LightingResult Change(Field field, Func<Lighting, Lighting> edit, bool confirmed)
    {
        lock (gate)
        {
            if (LightsAccess != Access.ReadWrite || Current?.Lights is not { } baseline || board is null)
                return new(Outcome.Locked, null, Current?.Lights);
            if (!confirmed) return new(Outcome.ConfirmationRequired, null, baseline);
            var target = edit(baseline);
            if (field == Field.Mode && target.Mode > board.MaxMode) return new(Outcome.Invalid, target, baseline);

            try
            {
                var actual = ReadLights();
                Current = Current with { Lights = actual };
                if (actual != baseline)
                {
                    LightsAccess = Access.Read;
                    return new(Outcome.Locked, target, actual);
                }

                bool Apply(Field part, Lighting next)
                {
                    if (actual == next) return true;
                    Ask(Codec.Light(version, board.Lights, part, next));
                    actual = ReadLights();
                    Current = Current with { Lights = actual };
                    return actual == next;
                }

                bool matched = field == Field.Color
                    ? Apply(Field.Color, target with { Color = target.Color with { Value = baseline.Color.Value } })
                        && Apply(Field.Brightness, target)
                    : Apply(field, target);
                if (!matched) LightsAccess = Access.Read;
                return new(matched ? Outcome.Applied : Outcome.ReadbackMismatch, target, actual);
            }
            catch { Close(); throw; }
        }
    }

    private void Close()
    {
        Current = null;
        Macros = null;
        macroImage = null;
        KeysAccess = LightsAccess = Access.Read;
        board = null;
        version = 0;
        var old = channel;
        channel = null;
        old?.Dispose();
    }

    public void Release()
    {
        releasing = true;
        lock (gate)
        {
            try { Close(); }
            finally { releasing = false; }
        }
    }

    public void Dispose()
    {
        releasing = true;
        lock (gate) { disposed = true; backup = null; Close(); }
    }
}
