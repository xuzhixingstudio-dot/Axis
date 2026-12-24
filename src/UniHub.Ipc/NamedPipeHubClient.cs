using UniHub.Shared;

namespace UniHub.Ipc;

public sealed class NamedPipeHubClient : IHubIpcClient
{
    private readonly PipeExchange exchange;
    public NamedPipeHubClient() : this(PipeNames.UI, true) { }
    public static NamedPipeHubClient ForConsole() => new(new PipeExchange(PipeNames.UI, PipeRole.UI, verifyService: true, console: true));
    public static NamedPipeHubClient ForTelemetry() => new(new PipeExchange(PipeNames.UI, PipeRole.UI, verifyService: true, auto: true));
    private NamedPipeHubClient(PipeExchange pipe) => exchange = pipe;
    internal NamedPipeHubClient(string name, bool verifyService) => exchange = new(name, PipeRole.UI, verifyService);

    public ValueTask<HubSnapshot> PullAsync(CancellationToken cancellationToken = default) =>
        exchange.CallAsync<UiRequest, HubSnapshot>(key => new(key, null), cancellationToken);

    public ValueTask<Reply> ExecuteAsync(HubCommand command, CancellationToken cancellationToken = default) =>
        Frames.IsLocalOnlyCommand(command.GetType())
            ? ValueTask.FromException<Reply>(new NotSupportedException("Local command only."))
            : exchange.CallAsync<UiRequest, Reply>(key => new(key, command), cancellationToken);
}

public sealed class NamedPipeAgentClient
{
    private readonly PipeExchange exchange;
    public NamedPipeAgentClient() : this(PipeNames.Agent, true) { }
    internal NamedPipeAgentClient(string name, bool verifyService) =>
        exchange = new(name, PipeRole.Agent, verifyService);

    public ValueTask<AgentResponse> ReportAsync(SessionReport report, CancellationToken token = default) =>
        exchange.CallAsync<AgentRequest, AgentResponse>(key => new(key, report), token);
}

internal sealed class PipeExchange(string name, PipeRole role, bool verifyService, bool console = false, bool auto = false)
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode,
        SetLastError = true)]
    private static extern bool WaitNamedPipe(string name, uint milliseconds);

    internal async ValueTask<TResponse> CallAsync<TRequest, TResponse>(
        Func<Guid, TRequest> request, CancellationToken token)
    {
        using var pipe = LocalPipe.Client(name);
        try { await pipe.ConnectAsync(auto ? 500 : 3000, token).ConfigureAwait(false); }
        catch (TimeoutException) when (auto && !WaitNamedPipe(@"\\.\pipe\" + name, 1) &&
            System.Runtime.InteropServices.Marshal.GetLastWin32Error() == 2)
        {
            throw new FileNotFoundException("Daemon pipe unavailable.");
        }
        if (console ? !LocalPipe.IsConsole(pipe) : verifyService && !LocalPipe.IsService(pipe) && !(auto && LocalPipe.IsConsole(pipe)))
            throw new UnauthorizedAccessException();
        var hello = await Frames.ReadAsync<Welcome>(pipe, token).ConfigureAwait(false);
        if (hello.Role != role || hello.Token == Guid.Empty) throw new InvalidDataException("Wrong endpoint.");
        await Frames.WriteAsync(pipe, request(hello.Token), token).ConfigureAwait(false);
        return await Frames.ReadAsync<TResponse>(pipe, token).ConfigureAwait(false);
    }
}
