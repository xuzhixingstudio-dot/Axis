using System.ComponentModel;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using UniHub.Shared;

namespace UniHub.Ipc;

// One instance lives for exactly one unlocked logon. Never reactivate a revoked instance.
public sealed class NamedPipeHubServer : IDisposable
{
    private readonly CancellationTokenSource revoked = new();
    private readonly IHubIpcClient hub;
    private readonly Func<SessionReport, CancellationToken, ValueTask<AgentResponse>> report;
    private readonly SecurityIdentifier logon;
    private readonly int session;
    private readonly string uiImage, agentImage, uiName, agentName;

    public NamedPipeHubServer(IHubIpcClient hub, WindowsIdentity user, int sessionId,
        string uiImage, string agentImage, Func<SessionReport, CancellationToken, ValueTask<AgentResponse>> report)
        : this(hub, user, sessionId, uiImage, agentImage, report, PipeNames.UI, PipeNames.Agent) { }

    internal NamedPipeHubServer(IHubIpcClient hub, WindowsIdentity user, int sessionId,
        string uiImage, string agentImage, Func<SessionReport, CancellationToken, ValueTask<AgentResponse>> report,
        string uiName, string agentName)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sessionId);
        logon = LocalPipe.LogonSid(user);
        session = sessionId;
        this.hub = hub;
        this.report = report;
        this.uiImage = Path.GetFullPath(uiImage);
        this.agentImage = Path.GetFullPath(agentImage);
        this.uiName = uiName;
        this.agentName = agentName;
    }

    private Func<bool>? consoleActive;

    public static NamedPipeHubServer ForConsole(IHubIpcClient hub, WindowsIdentity user, int session, Func<bool> active)
    {
        string image = LocalPipe.ConsolePeer(true);
        return new(hub, user, session, image, image, (_, _) => throw new InvalidOperationException())
        {
            consoleActive = active
        };
    }

    public event Action<SessionEventKind>? SessionRevoked;

    public void Revoke() => revoked.Cancel();

    public async Task RunAsync(CancellationToken token = default)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, revoked.Token);
        List<Task> workers = [];
        try
        {
            foreach (var role in consoleActive == null ? new[] { PipeRole.UI, PipeRole.Agent } : [PipeRole.UI])
                for (int i = 0; i < 4; ++i)
                {
                    var pipe = LocalPipe.Listen(role == PipeRole.UI ? uiName : agentName, logon, i == 0, consoleActive != null);
                    workers.Add(ServeAsync(pipe, role, lifetime));
                }
        }
        catch
        {
            lifetime.Cancel();
            await Task.WhenAll(workers).ConfigureAwait(false);
            throw;
        }
        await Task.WhenAll(workers).ConfigureAwait(false);
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, PipeRole role, CancellationTokenSource lifetime)
    {
        var token = lifetime.Token;
        try
        {
            while (true)
            {
                using (pipe)
                using (token.Register(pipe.Dispose))
                    await ServeConnectionsAsync(pipe, role, token).ConfigureAwait(false);
                if (token.IsCancellationRequested) return;
                // Disconnect failed. A broken instance cannot safely accept another client.
                pipe = LocalPipe.Listen(role == PipeRole.UI ? uiName : agentName, logon, false, consoleActive != null);
            }
        }
        catch (Exception e) when (token.IsCancellationRequested &&
            e is IOException or OperationCanceledException or ObjectDisposedException) { }
        finally { lifetime.Cancel(); }
    }

    private async Task ServeConnectionsAsync(NamedPipeServerStream pipe, PipeRole role, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
            try
            {
                if (LocalPipe.Matches(pipe, session, role == PipeRole.UI ? uiImage : agentImage))
                    await ExchangeAsync(pipe, role, token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or JsonException or
                OperationCanceledException or ArgumentException or Win32Exception or InvalidOperationException
                or NotSupportedException or OverflowException)
            {
                // Malformed frames, vanished clients and timeouts affect only this connection.
            }
            if (token.IsCancellationRequested) return;
            try { pipe.Disconnect(); }
            catch (IOException) { return; }
            catch (ObjectDisposedException) { return; }
        }
    }

    internal static bool Accepts(UiRequest request, Guid token) =>
        request.Token == token && (request.Command == null || !Frames.IsLocalOnlyCommand(request.Command.GetType()));

    private async Task ExchangeAsync(NamedPipeServerStream pipe, PipeRole role, CancellationToken token)
    {
        var welcome = new Welcome(role, Guid.NewGuid());
        await Frames.WriteAsync(pipe, welcome, token).ConfigureAwait(false);
        while (!token.IsCancellationRequested)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            if (role == PipeRole.UI)
            {
                var request = await Frames.ReadAsync<UiRequest>(pipe, timeout.Token).ConfigureAwait(false);
                if (!Accepts(request, welcome.Token)) return;
                if (consoleActive?.Invoke() == false) { Revoke(); return; }
                token.ThrowIfCancellationRequested();
                if (request.Command is null)
                    await Frames.WriteAsync(pipe, await hub.PullAsync(token), timeout.Token).ConfigureAwait(false);
                else
                    await Frames.WriteAsync(pipe, await hub.ExecuteAsync(request.Command, token), timeout.Token)
                        .ConfigureAwait(false);
            }
            else
            {
                var request = await Frames.ReadAsync<AgentRequest>(pipe, timeout.Token).ConfigureAwait(false);
                if (request.Token != welcome.Token || !Enum.IsDefined(request.Report.Kind) ||
                    !Enum.IsDefined(request.Report.FullScreen)) return;
                token.ThrowIfCancellationRequested();
                if (request.Report.Kind is SessionEventKind.Locked or SessionEventKind.SwitchedAway)
                {
                    Revoke();
                    SessionRevoked?.Invoke(request.Report.Kind);
                    return;
                }
                await Frames.WriteAsync(pipe, await report(request.Report, token), timeout.Token).ConfigureAwait(false);
            }
        }
    }

    public void Dispose()
    {
        Revoke();
        revoked.Dispose();
    }
}
