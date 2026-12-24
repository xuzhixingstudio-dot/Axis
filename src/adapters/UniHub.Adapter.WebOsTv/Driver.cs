using System.Net.WebSockets;
using System.Text.Json;
using UniHub.Shared;

namespace UniHub.Adapter.WebOsTv;

public sealed record State(string Power, string? ForegroundApp)
{
    public int? Hdmi => ForegroundApp is "com.webos.app.hdmi1" or "com.webos.app.hdmi2"
        or "com.webos.app.hdmi3" or "com.webos.app.hdmi4" ? ForegroundApp[^1] - '0' : null;
    internal bool Awake => Power is "Active" or "Screen Off";
}

public sealed partial class Driver : IDisposable
{
    private readonly Settings settings;
    private readonly Func<Settings, CancellationToken, Task<WebSocket>> connect;
    private readonly Lock gate = new();
    private WebSocket? socket;
    private CancellationTokenSource? operation;
    private int sequence;
    private string readbackFailure = "写后回读失败，已锁定只读";
    private bool paused, maintenance, disposed;
    public Health Health { get; private set; }
    public State? Current { get; private set; }
    public string? Notice { get; private set; }
    public Access Access => Health == Health.Healthy && Current is { Awake: true } &&
        socket?.State == WebSocketState.Open ? Access.ReadWrite : Access.Read;

    public Driver(Settings settings) : this(settings, Probe.ConnectAsync) { }
    internal Driver(Settings settings, Func<Settings, CancellationToken, Task<WebSocket>> connect)
    {
        this.settings = settings;
        this.connect = connect;
    }

    // Pairing never writes storage or upgrades this session. The host must explicitly
    // save the returned key in local settings and open a new authenticated driver.
    public async Task<string?> PairAsync(CancellationToken token = default)
    {
        if (settings.Key != null) return null;
        string? key = null;
        bool ok = await RunAsync(async ct =>
        {
            key = await RegisterAsync(ct);
            lock (gate) Disconnect();
        }, false, token, 60);
        return ok ? key : null;
    }

    // Explicit pairing action only. Bind the returned key to the exact endpoint and certificate.
    public async Task<Settings?> PairAndSaveAsync(WebOsConfigStore store, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (await PairAsync(token) is not { } key) return null;
        token.ThrowIfCancellationRequested();
        var paired = new Settings(settings.Endpoint.Host, settings.Endpoint.Port, key,
            settings.Pin == null ? null : Convert.ToHexString(settings.Pin), settings.Mac);
        store.Save(paired);
        return paired;
    }

    public Task<bool> PullAsync(CancellationToken token = default) =>
        RunAsync(async ct =>
        {
            if (settings.Key == null) throw new InvalidDataException();
            if (socket?.State != WebSocketState.Open) await RegisterAsync(ct);
            await ReadAsync(ct);
        }, false, token);

    public Task<bool> ApplyAsync(Command command, int? hdmi = null, CancellationToken token = default)
    {
        if (command is not (Command.ScreenOff or Command.ScreenOn or Command.SwitchInput or Command.Standby))
            throw new ArgumentException(nameof(command));
        return RunAsync(async ct =>
        {
            var id = NextId();
            var request = Codec.Request(id, command, hdmi);
            var before = await ReadAsync(ct);
            if (!before.Awake || (command == Command.SwitchInput && before.Power != "Active"))
                throw new InvalidDataException();
            if (Matches(before, command, hdmi)) return;
            string expected = hdmi.HasValue ? $"HDMI {hdmi}" : command.ToString();
            await WriteCheckedAsync(id, request, expected, async () =>
            {
                var state = await ReadAsync(ct);
                if (Matches(state, command, hdmi)) return null;
                return hdmi.HasValue ? $"HDMI {state.Hdmi?.ToString() ?? "未知"}" : state.Power;
            }, ct);
        }, true, token);
    }

    // Verification returns null for a match and the observed value otherwise. Never resend the write.
    private async Task WriteCheckedAsync(string id, byte[] request, string expected,
        Func<Task<string?>> mismatch, CancellationToken ct)
    {
        readbackFailure = $"目标 {expected}，实际值未确认，已锁定只读";
        await SendAsync(request, ct, write: true);
        await ReceiveAsync(id, ct);
        for (int i = 0; i < 4; i++)
        {
            if (i != 0) await Task.Delay(250, ct);
            if (await mismatch() is { } actual)
            {
                readbackFailure = $"目标 {expected}，实际 {actual}，已锁定只读";
                continue;
            }
            lock (gate)
            {
                ct.ThrowIfCancellationRequested();
                Health = Health.Healthy;
            }
            return;
        }
        throw new InvalidDataException();
    }

    private static bool Matches(State s, Command command, int? hdmi) => command switch
    {
        Command.ScreenOff => s.Power == "Screen Off",
        Command.ScreenOn => s.Power == "Active",
        Command.Standby => s.Power is "Power Off" or "Suspend" or "Active Standby",
        Command.SwitchInput => s.Hdmi == hdmi,
        _ => false
    };

    private async Task<bool> RunAsync(Func<CancellationToken, Task> work, bool write, CancellationToken caller,
        int seconds = 8)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(caller);
        timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
        lock (gate)
        {
            if (disposed || paused || maintenance || operation != null || write && Access != Access.ReadWrite)
                return false;
            operation = timeout;
        }
        try
        {
            await work(timeout.Token).ConfigureAwait(false);
            lock (gate)
            {
                timeout.Token.ThrowIfCancellationRequested();
                Notice = Health == Health.Degraded ? readbackFailure : null;
                return true;
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or WebSocketException
            or HttpRequestException or System.Net.Sockets.SocketException or OperationCanceledException or JsonException or ObjectDisposedException
            or InvalidOperationException or ArgumentException)
        {
            lock (gate)
            {
                Disconnect();
                Notice = Health == Health.Degraded ? readbackFailure : "电视离线、未授权或响应无效";
            }
            caller.ThrowIfCancellationRequested();
            return false;
        }
        finally { lock (gate) operation = null; }
    }

    private async Task<string> RegisterAsync(CancellationToken token)
    {
        Task<WebSocket> opening;
        lock (gate)
        {
            token.ThrowIfCancellationRequested();
            Disconnect();
            opening = connect(settings, token);
        }
        var opened = await opening;
        lock (gate)
        {
            if (token.IsCancellationRequested) opened.Dispose();
            token.ThrowIfCancellationRequested();
            socket = opened;
        }
        await SendAsync(Codec.Register(settings.Key), token);
        var response = await ReceiveAsync(Codec.RegistrationId, token);
        if (response.ValueKind == JsonValueKind.Undefined)
        {
            if (settings.Key != null) throw new InvalidDataException();
            response = await ReceiveAsync(Codec.RegistrationId, token);
        }
        var key = Codec.ValidateKey(Codec.Field(response, "client-key"));
        if (settings.Key != null && settings.Key != key) throw new InvalidDataException();
        return key;
    }

    private string NextId() => $"q{++sequence}";

    private async Task<JsonElement> QueryAsync(Command query, CancellationToken token)
    {
        var id = NextId();
        await SendAsync(Codec.Request(id, query), token);
        return await ReceiveAsync(id, token);
    }

    private async Task<State> ReadAsync(CancellationToken token)
    {
        var power = Codec.Field(await QueryAsync(Command.Power, token), "state");
        var app = power == "Active" ? Codec.Field(await QueryAsync(Command.Input, token), "appId") : null;
        lock (gate)
        {
            token.ThrowIfCancellationRequested();
            return Current = new(power, app);
        }
    }

    private Task SendAsync(byte[] bytes, CancellationToken token, bool write = false)
    {
        lock (gate)
        {
            token.ThrowIfCancellationRequested();
            if (socket is not { State: WebSocketState.Open }) throw new IOException();
            if (write)
            {
                if (Access != Access.ReadWrite) throw new InvalidOperationException();
                Health = Health.Degraded; // Stay locked unless independent readback succeeds.
            }
            return socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, token);
        }
    }

    private async Task<JsonElement> ReceiveAsync(string id, CancellationToken token)
    {
        byte[] bytes = new byte[16384];
        int used = 0;
        while (used < bytes.Length)
        {
            WebSocket peer;
            lock (gate) peer = socket ?? throw new IOException();
            var result = await peer.ReceiveAsync(bytes.AsMemory(used), token);
            if (result.MessageType != WebSocketMessageType.Text) throw new IOException();
            used += result.Count;
            if (result.EndOfMessage) return Codec.Response(bytes.AsSpan(0, used), id);
        }
        throw new InvalidDataException();
    }

    private void Disconnect()
    {
        socket?.Dispose();
        socket = null;
        Current = null;
    }

    public void Release() => Pause();
    public void Pause()
    {
        lock (gate)
        {
            paused = true;
            operation?.Cancel();
            Disconnect();
        }
    }

    public void Resume() { lock (gate) if (!maintenance && !disposed) paused = false; }
    public void SetMaintenance(bool locked)
    {
        lock (gate)
        {
            maintenance = locked;
            if (locked) Pause();
        }
    }
    public void Dispose() { lock (gate) { disposed = true; Pause(); } }
}
