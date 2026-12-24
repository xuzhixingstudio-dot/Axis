using System.Buffers.Binary;
using System.Net.Sockets;
using UniHub.Shared;

namespace UniHub.Adapter.OpenRgbBridge;

/// <summary>One explicit selection (board and/or up to eight DIMMs). No discovery writes.
/// Each operation owns a short-lived SDK connection. Restore before releasing if desired.</summary>
public sealed class LightingSession
{
    private readonly Func<CancellationToken, ValueTask<Stream>> connect;
    private readonly Lock gate = new();
    private readonly uint[] indices;
    private bool memoryOnly;
    private CancellationTokenSource? pending;
    private ControllerData[]? expected, baseline;
    private bool paused, maintenance;
    public Health Health { get; private set; }
    public Access Access => Health == Health.Healthy && expected != null ? Access.ReadWrite : Access.Read;
    public string? Notice { get; private set; }
    public IReadOnlyList<Target> Targets => expected?.Select(c => c.Target).ToArray() ?? [];

    public LightingSession(params uint[] indices) : this(Probe.ConnectAsync, indices) { }

    internal LightingSession(Func<CancellationToken, ValueTask<Stream>> connect, params uint[] indices)
    {
        if (indices.Length is < 1 or > 9 || indices.Distinct().Count() != indices.Length)
            throw new ArgumentException("Select distinct SDK controllers.");
        this.connect = connect;
        this.indices = [.. indices];
    }

    public bool CanRestore => baseline != null && Access == Access.ReadWrite;

    // Controller indices are assigned by the local SDK server. Never assume index zero is the board.
    public static Task<LightingSession?> FindBoardAsync(CancellationToken token) => FindBoardAsync(Probe.ConnectAsync, token);

    internal static Task<LightingSession?> FindBoardAsync(Func<CancellationToken, ValueTask<Stream>> connect,
        CancellationToken token) => DiscoverAsync(connect, false, token);

    internal static async Task<LightingSession?> DiscoverAsync(Func<CancellationToken, ValueTask<Stream>> connect,
        bool memory, CancellationToken token)
    {
        await using var stream = await connect(token);
        var version = await ExchangeAsync(stream, Codec.Query(0, Codec.Version), 4, token);
        if (BinaryPrimitives.ReadUInt32LittleEndian(version) < Codec.Protocol) return null;
        var count = BinaryPrimitives.ReadUInt32LittleEndian(
            await ExchangeAsync(stream, Codec.Encode(new(0, Codec.ControllerCount, 0)), 4, token));
        if (count > 64) return null;
        List<ControllerData> selected = [];
        for (uint i = 0; i < count; i++)
        {
            var bytes = await ExchangeAsync(stream, Codec.Query(i, Codec.Controller), null, token);
            ControllerData data;
            try { data = new ControllerReader(bytes).Read(i); }
            catch (InvalidDataException) { continue; }
            if (data.Target.IsMemory == memory) selected.Add(data);
        }
        if (memory ? selected.Count is < 1 or > 8 : selected.Count != 1) return null;
        return new LightingSession(connect, [.. selected.Select(c => c.Target.Index)])
            { expected = [.. selected], memoryOnly = memory };
    }

    public Task<bool> PullAsync(CancellationToken token = default) => RunAsync(false, null, token);
    public Task<bool> BlackoutAsync(CancellationToken token = default) => SetColorAsync(0, token);
    public Task<bool> SetColorAsync(uint rgb, CancellationToken token = default) => rgb <= 0xFFFFFF
        ? RunAsync(true, rgb, token) : throw new ArgumentOutOfRangeException(nameof(rgb));
    public Task<bool> RestoreAsync(CancellationToken token = default) => RunAsync(true, null, token);

    private async Task<bool> RunAsync(bool write, uint? rgb, CancellationToken caller)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(caller);
        timeout.CancelAfter(TimeSpan.FromSeconds(6));
        var token = timeout.Token;
        ControllerData[]? last, original;
        lock (gate)
        {
            if (paused || maintenance || pending != null || write && (Access != Access.ReadWrite ||
                rgb == null && baseline == null)) return false;
            pending = timeout;
            last = expected;
            original = baseline;
        }

        try
        {
            await using var stream = await connect(token);
            var version = await ExchangeAsync(stream, Codec.Query(0, Codec.Version), 4, token);
            if (BinaryPrimitives.ReadUInt32LittleEndian(version) < Codec.Protocol) throw new InvalidDataException();
            var count = await ExchangeAsync(stream, Codec.Encode(new(0, Codec.ControllerCount, 0)), 4, token);
            if (indices.Any(i => i >= BinaryPrimitives.ReadUInt32LittleEndian(count))) throw new InvalidDataException();

            var current = new ControllerData[indices.Length];
            for (int i = 0; i < indices.Length; i++)
            {
                current[i] = await ReadAsync(stream, indices[i], token);
                if (last != null && !current[i].SameState(last[i]))
                    throw new InvalidDataException("SDK controller changed.");
            }
            if (memoryOnly && current.Any(c => !c.Target.IsMemory) ||
                current.Count(c => c.Target.IsMemory) > 8 || current.Count(c => !c.Target.IsMemory) > 1)
                throw new InvalidDataException();

            if (write)
            {
                original ??= [.. current];
                for (int i = 0; i < indices.Length; i++)
                {
                    // Recheck each index immediately before mutation, including after other controllers.
                    var before = await ReadAsync(stream, indices[i], token);
                    if (!before.SameState(current[i])) throw new InvalidDataException();
                    current[i] = rgb is uint color
                        ? await ColorAsync(stream, before, color, token)
                        : await RestoreAsync(stream, original[i], token);
                }
            }
            lock (gate)
            {
                token.ThrowIfCancellationRequested();
                expected = current;
                if (write)
                {
                    baseline = rgb == null ? null : original;
                    Health = Health.Healthy;
                }
                Notice = Health == Health.Degraded ? "回读失败，保持只读" : "仅验证 SDK 状态。断开 TCP 不会释放 OpenRGB 自身句柄";
                return true;
            }
        }
        catch (Exception e) when (e is SocketException or IOException or InvalidDataException or
            OperationCanceledException or ObjectDisposedException or ArgumentOutOfRangeException)
        {
            lock (gate)
            {
                expected = baseline = null;
                Notice = Health == Health.Degraded
                    ? "回读未通过，已锁定只读。部分灯光可能已改变，请在 OpenRGB 中确认"
                    : "OpenRGB SDK 离线、设备已变化或模式不支持，请重新读取";
            }
            caller.ThrowIfCancellationRequested();
            return false;
        }
        finally { lock (gate) pending = null; }
    }

    private ValueTask SendAsync(Stream stream, byte[] frame, CancellationToken token)
    {
        lock (gate)
        {
            token.ThrowIfCancellationRequested();
            Health = Health.Degraded;
            return stream.WriteAsync(frame, token);
        }
    }

    private async Task<ControllerData> ColorAsync(Stream stream, ControllerData before, uint rgb, CancellationToken token)
    {
        var id = before.Target.Index;
        await SendAsync(stream, Codec.SetCustomMode(id), token);
        var custom = await ReadAsync(stream, id, token);
        if (custom.Target != before.Target || custom.Identity != before.Identity || !custom.Custom)
            throw new InvalidDataException();
        await SendAsync(stream, Codec.UpdateLeds(id, custom.Target.LedCount, rgb), token);
        var after = await ReadAsync(stream, id, token);
        if (after.Target != before.Target || after.Identity != before.Identity || after.Active != custom.Active ||
            !after.Custom || after.Colors.Any(c => c != rgb)) throw new InvalidDataException();
        return after;
    }

    private async Task<ControllerData> RestoreAsync(Stream stream, ControllerData original, CancellationToken token)
    {
        var id = original.Target.Index;
        await SendAsync(stream, Codec.UpdateLeds(id, original.Colors), token);
        var colors = await ReadAsync(stream, id, token);
        if (colors.Target != original.Target || colors.Identity != original.Identity || !colors.Custom ||
            !colors.Colors.AsSpan().SequenceEqual(original.Colors)) throw new InvalidDataException();
        await SendAsync(stream, Codec.RestoreMode(original), token);
        var after = await ReadAsync(stream, id, token);
        if (!original.SameState(after)) throw new InvalidDataException();
        return after;
    }

    private static async Task<ControllerData> ReadAsync(Stream stream, uint id, CancellationToken token)
    {
        var data = await ExchangeAsync(stream, Codec.Query(id, Codec.Controller), null, token);
        return new ControllerReader(data).Read(id);
    }

    private static async Task<byte[]> ExchangeAsync(Stream stream, byte[] request, int? length, CancellationToken token)
    {
        await stream.WriteAsync(request, token);
        var header = new byte[Codec.HeaderSize];
        await stream.ReadExactlyAsync(header, token);
        var reply = Codec.Decode(header);
        if (!header.AsSpan(0, 12).SequenceEqual(request.AsSpan(0, 12)) ||
            reply.PayloadSize is < 4 or > 1048576 || length.HasValue && reply.PayloadSize != length.Value)
            throw new InvalidDataException();
        var payload = new byte[reply.PayloadSize];
        await stream.ReadExactlyAsync(payload, token);
        return payload;
    }

    public void Pause() => Release();
    public void Release()
    {
        lock (gate)
        {
            paused = true;
            pending?.Cancel();
            expected = baseline = null;
        }
    }

    public void Resume() { lock (gate) if (!maintenance) paused = false; }
    public void SetMaintenance(bool locked)
    {
        lock (gate)
        {
            maintenance = locked;
            if (locked) Release();
        }
    }
}
