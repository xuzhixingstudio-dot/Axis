using System.ServiceProcess;
using UniHub.Ipc;

namespace UniHub.Daemon;

internal sealed class HubService : ServiceBase
{
    private readonly Lock gate = new();
    private NamedPipeHubServer? server;
    private Task? running;
    private int? session;
    private TelemetryHub? hub;
    internal TrustedPluginRegistry? Registry { get; private set; }

    internal HubService()
    {
        ServiceName = "UniHubDaemon";
        CanHandleSessionChangeEvent = true;
        CanShutdown = true;
    }

    protected override void OnStart(string[] args)
    {
        lock (gate)
        {
            Registry = new InstalledPluginRoot().Discover();
            hub = TelemetryHub.Create();
            if (args is ["--probe-lighting"]) hub.ProbeLighting();
            hub.Start();
            Attach(ConsoleSession.ActiveId());
        }
    }

    protected override void OnSessionChange(SessionChangeDescription change)
    {
        lock (gate)
        {
            if (hub == null) return;
            switch (change.Reason)
            {
                case SessionChangeReason.SessionLock:
                case SessionChangeReason.SessionLogoff:
                case SessionChangeReason.ConsoleDisconnect:
                case SessionChangeReason.RemoteDisconnect:
                    if (change.SessionId == session)
                    {
                        Detach();
                        hub.Agent.Record(new(change.Reason == SessionChangeReason.SessionLock
                            ? SessionEventKind.Locked : SessionEventKind.SwitchedAway));
                    }
                    break;
                case SessionChangeReason.ConsoleConnect:
                case SessionChangeReason.SessionLogon:
                case SessionChangeReason.SessionUnlock:
                    if (change.SessionId != ConsoleSession.ActiveId()) return;
                    Detach();
                    Attach(change.SessionId);
                    break;
            }
        }
    }

    private void Attach(int id)
    {
        using var user = ConsoleSession.OpenUnlocked(id);
        if (user is null) return;
        session = id;
        server = new(hub!, user, id,
            Path.Combine(AppContext.BaseDirectory, "UniHub.Host.exe"),
            Path.Combine(AppContext.BaseDirectory, "UniHub.SessionAgent.exe"), ReportAsync);
        hub!.Agent.Reset();
        server.SessionRevoked += kind => { ReleaseThermal(); hub.Agent.Record(new(kind)); };
        running = server.RunAsync();
        if (running.IsCompleted) running.GetAwaiter().GetResult();
    }

    private ValueTask<AgentResponse> ReportAsync(SessionReport report, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        hub!.Agent.Record(report);
        // No physical macroDeck button source is installed in the stage-0 host.
        return ValueTask.FromResult(new AgentResponse());
    }

    private void ReleaseThermal()
    {
        if (hub?.Thermal.Release() == false)
            System.Diagnostics.Trace.TraceError("会话已吊销，散热自动控制归还未确认，看门狗将继续重试");
    }

    private void Detach()
    {
        server?.Revoke();
        ReleaseThermal();
        running?.GetAwaiter().GetResult();
        hub?.Memory.Reset();
        server?.Dispose();
        server = null;
        running = null;
        session = null;
    }

    protected override void OnShutdown() => OnStop();

    protected override void OnStop()
    {
        lock (gate)
        {
            Detach();
            hub?.Dispose();
            hub = null;
        }
    }
}
