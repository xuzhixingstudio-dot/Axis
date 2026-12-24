using System.Net.Sockets;
using UniHub.Shared;

namespace UniHub.Adapter.OpenRgbBridge;

// Exactly one writer per controller. Use SDK board control only outside the native path.
public sealed class MsiLighting : IDisposable
{
    private readonly MsiMysticLight761Driver board;
    private readonly Func<CancellationToken, ValueTask<Stream>> connect;
    private readonly Lock gate = new();
    private LightingSession? memory, sdkBoard;
    public static bool NativeBoard => MsiFeature.SupportsNativeBoard();
    public bool UseSdkBoard { get; init; }
    public Func<MemoryRequest, CancellationToken, ValueTask<Reply>>? NativeMemory { get; init; }
    private MemoryLights? native;
    public MemoryLights? Memory => native ?? (memory == null ? null : new(memory.Targets.Count,
        memory.Access == Access.ReadWrite, memory.CanRestore, "SDK", null, memory.Notice,
        memory.Health == Health.Degraded, SupportsEffects: false));
    private CancellationTokenSource? pending;
    private bool paused, maintenance, disposed;

    public MsiLighting() : this(new(), Probe.ConnectAsync) { }
    internal MsiLighting(MsiMysticLight761Driver board, Func<CancellationToken, ValueTask<Stream>> connect)
    {
        this.board = board;
        this.connect = connect;
    }

    public IReadOnlyList<MsiLight> Zones => board.Current;
    public IReadOnlyList<Target> Dimms => memory?.Targets ?? [];
    public bool CanRestore => sdkBoard?.CanRestore == true || board.CanRestore || Memory?.CanRestore == true;
    public Access BoardAccess => UseSdkBoard ? sdkBoard?.Access ?? Access.Read : board.Access;
    public Access MemoryAccess => Memory?.Writable == true ? Access.ReadWrite : Access.Read;
    public string? BoardNotice => UseSdkBoard ? sdkBoard?.Notice ?? sdkBoard?.Targets.FirstOrDefault()?.Name : board.Notice;
    public string? MemoryNotice => native != null ? native.Notice : memory == null
        ? "未发现内存灯控 · 请在 OpenRGB 启动本机 SDK 服务器 (127.0.0.1:6742)"
        : memory.Notice;
    public bool CanTakeOverBoard => board.CanTakeOver;

    public bool TakeOverBoard(bool userConfirmed)
    {
        lock (gate)
            return !disposed && !paused && !maintenance && pending == null && board.TakeOver(userConfirmed);
    }
    public Health BoardHealth => sdkBoard?.Health ?? board.Health;
    public Health MemoryHealth => Memory?.Degraded == true ? Health.Degraded : Health.Healthy;

    public async Task<bool> PullAsync(CancellationToken token = default, bool discoverMemory = true)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (paused || maintenance || pending != null) return false;
            token.ThrowIfCancellationRequested();
            pending = timeout;
        }
        try
        {
            bool found = !UseSdkBoard && board.Pull();
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            if (UseSdkBoard && discoverMemory)
            {
                if (sdkBoard != null) found = await sdkBoard.PullAsync(timeout.Token);
                else
                {
                    var session = await LightingSession.FindBoardAsync(connect, timeout.Token);
                    lock (gate)
                    {
                        timeout.Token.ThrowIfCancellationRequested();
                        sdkBoard = session;
                        found = session != null;
                    }
                }
            }
            if (UseSdkBoard && !discoverMemory)
            {
                sdkBoard?.Release();
                sdkBoard = null;
                memory?.Release();
                memory = null;
                return false;
            }
            if (NativeMemory != null && !UseSdkBoard)
            {
                // Never keep an online snapshot after a pipe timeout.
                native = null;
                var reply = await NativeMemory(new(MemoryAction.Read), timeout.Token).ConfigureAwait(false);
                lock (gate)
                {
                    timeout.Token.ThrowIfCancellationRequested();
                    native = reply.Memory;
                    if (native != null && (native.Count > 0 || native.Degraded || !discoverMemory))
                    {
                        memory?.Release();
                        memory = null;
                        return found || native.Count > 0;
                    }
                }
            }
            native = null;
            LightingSession? active;
            lock (gate) active = memory;
            if (active != null) return await active.PullAsync(timeout.Token) || found;
            if (!discoverMemory) return found;
            try
            {
                var session = await LightingSession.DiscoverAsync(connect, true, timeout.Token);
                lock (gate)
                {
                    timeout.Token.ThrowIfCancellationRequested();
                    memory = session;
                    return session != null || found;
                }
            }
            catch (Exception e) when (e is SocketException or IOException or InvalidDataException) { return found; }
        }
        catch (Exception e) when (!token.IsCancellationRequested &&
            e is SocketException or IOException or InvalidDataException or OperationCanceledException)
        {
            if (UseSdkBoard) { sdkBoard?.Release(); sdkBoard = null; }
            memory?.Release();
            memory = null;
            return board.Current.Count > 0;
        }
        finally { lock (gate) pending = null; }
    }

    public Outcome SetMemory(MemoryRequest request)
    {
        lock (gate)
        {
            if (disposed || paused || maintenance || pending != null) return Outcome.Locked;
            if (memory is { Access: Access.ReadWrite } sdk)
            {
                if (request.Dimm != null || request.Speed != null || request.Color > 0xffffff) return Outcome.Invalid;
                var operation = request.Action switch
                {
                    MemoryAction.Static => sdk.SetColorAsync(request.Color),
                    MemoryAction.Off when request.Color == 0 => sdk.BlackoutAsync(),
                    MemoryAction.Restore when request.Color == 0 => sdk.RestoreAsync(),
                    _ => null
                };
                if (operation == null) return Outcome.Invalid;
                return operation.GetAwaiter().GetResult() ? Outcome.Applied :
                    sdk.Health == Health.Degraded ? Outcome.ReadbackMismatch : Outcome.Locked;
            }
            if (UseSdkBoard || NativeMemory == null || request.Action != MemoryAction.Retry && native?.Writable != true)
                return Outcome.Locked;
            return SendMemory(request, default).GetAwaiter().GetResult();
        }
    }

    private async Task<Outcome> SendMemory(MemoryRequest request, CancellationToken token)
    {
        var result = await NativeMemory!(request, token).ConfigureAwait(false);
        native = result.Memory;
        return result.Outcome == Outcome.Disconnected ? Outcome.ReadbackMismatch : result.Outcome;
    }

    public IReadOnlyList<LightEffect> SupportedEffects() => UseSdkBoard
        ? [LightEffect.Static] : [LightEffect.Static, LightEffect.Breathing, LightEffect.Rainbow];

    public Outcome BlackoutZone(string zoneName) => string.IsNullOrWhiteSpace(zoneName)
        ? Outcome.Invalid : SetEffect(LightEffect.Static, 0, zoneName);

    public Outcome SetEffect(LightEffect effect, uint rgb, string? zoneName = null)
    {
        lock (gate)
        {
            if (disposed || paused || maintenance || pending != null) return Outcome.Locked;
            if (UseSdkBoard)
            {
                if (zoneName != null || effect != LightEffect.Static || rgb > 0xffffff) return Outcome.Invalid;
                if (sdkBoard == null) return Outcome.Locked;
                return sdkBoard.SetColorAsync(rgb).GetAwaiter().GetResult() ? Outcome.Applied :
                    sdkBoard.Health == Health.Degraded ? Outcome.ReadbackMismatch : Outcome.Locked;
            }
            var zone = board.Current.FirstOrDefault(z => z.Zone != MsiZone.SelectAll && z.Zone.ToString() == zoneName)?.Zone;
            if (zoneName != null && zone == null) return Outcome.Invalid;
            return effect switch
            {
                LightEffect.Static => board.SetColor(rgb, zone),
                LightEffect.Breathing => board.SetMode(MsiMode.Breathing, rgb, zone),
                LightEffect.Rainbow => board.SetMode(MsiMode.Rainbow, 0, zone),
                _ => Outcome.Invalid
            };
        }
    }

    public Task<Outcome> SetColorAsync(uint rgb, CancellationToken token = default) =>
        ApplyAsync(rgb, token);
    public Task<Outcome> BlackoutAsync(CancellationToken token = default) => ApplyAsync(0, token);
    public Task<Outcome> RestoreAsync(CancellationToken token = default) => ApplyAsync(null, token);

    private async Task<Outcome> ApplyAsync(uint? rgb, CancellationToken token)
    {
        if (rgb > 0xffffff) return Outcome.Invalid;
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(token);
        LightingSession? ram;
        bool useBoard, useNative;
        bool missingMemory;
        lock (gate)
        {
            if (disposed || paused || maintenance || pending != null) return Outcome.Locked;
            token.ThrowIfCancellationRequested();
            ram = memory;
            useNative = native?.Writable == true && (rgb.HasValue || native.CanRestore);
            missingMemory = Memory != null && MemoryAccess != Access.ReadWrite;
            useBoard = rgb == null ? (UseSdkBoard ? sdkBoard?.CanRestore == true : board.CanRestore) : BoardAccess == Access.ReadWrite;
            if (ram?.Access != Access.ReadWrite || (rgb == null && !ram.CanRestore)) ram = null;
            if (!useBoard && !useNative && ram == null) return Outcome.Locked;
            pending = cancel;
        }
        try
        {
            if (useBoard)
            {
                Outcome result;
                if (UseSdkBoard)
                {
                    var session = sdkBoard!;
                    bool applied = rgb.HasValue ? await session.SetColorAsync(rgb.Value, cancel.Token)
                        : await session.RestoreAsync(cancel.Token);
                    result = applied ? Outcome.Applied : session.Health == Health.Degraded ? Outcome.ReadbackMismatch : Outcome.Locked;
                }
                else result = rgb.HasValue ? board.SetColor(rgb.Value) : board.Restore();
                if (result != Outcome.Applied) return result;
            }
            if (useNative)
            {
                var result = await SendMemory(new(rgb switch { null => MemoryAction.Restore, 0 => MemoryAction.Off,
                    _ => MemoryAction.Static }, rgb ?? 0), cancel.Token).ConfigureAwait(false);
                if (result == Outcome.ReadbackMismatch) return result;
                if (useBoard && result != Outcome.Applied)
                    return Outcome.Partial;
                return result;
            }
            if (ram == null) return missingMemory ? Outcome.Partial : Outcome.Applied;
            bool ok = rgb.HasValue ? await ram.SetColorAsync(rgb.Value, cancel.Token) : await ram.RestoreAsync(cancel.Token);
            if (!ok) return useBoard ? Outcome.Partial : ram.Health == Health.Degraded ? Outcome.ReadbackMismatch : Outcome.Locked;
            return Outcome.Applied;
        }
        catch (OperationCanceledException) { return Outcome.Partial; }
        finally { lock (gate) pending = null; }
    }

    public void Pause() => Release();
    public void Release()
    {
        lock (gate)
        {
            paused = true;
            pending?.Cancel();
            board.Release();
            sdkBoard?.Release();
            sdkBoard = null;
            memory?.Release();
            memory = null;
            native = null;
        }
    }

    public void Resume()
    {
        lock (gate)
        {
            if (maintenance || disposed || pending != null) return;
            board.Resume();
            paused = false;
        }
    }

    public void SetMaintenance(bool value)
    {
        lock (gate)
        {
            maintenance = value;
            if (value) Release();
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            Release();
            board.Dispose();
        }
    }
}
