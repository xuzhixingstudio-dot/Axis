using System.Collections.Immutable;
using System.ComponentModel;
using System.Text.Json;
using UniHub.Shared;

namespace UniHub.Ipc;

// Retain the last verified inventory briefly, with every write path disabled.
public sealed class DaemonViewClient : IHubIpcClient
{
    private readonly IHubIpcClient pipe;
    private bool liveControl;
    private volatile HubSnapshot? latest;

    internal static HubSnapshot Expired(HubSnapshot? prior, string reason)
    {
        var now = DateTimeOffset.UtcNow;
        var since = prior?.Live?.StaleSince ?? now;
        if (prior == null || now - since > TimeSpan.FromSeconds(15)) prior = Offline;
        return prior with
        {
            Devices = prior.Devices.ToImmutableDictionary(p => p.Key, p => p.Value with
            {
                Capabilities = p.Value.Capabilities.ToImmutableDictionary(c => c.Key,
                    c => c.Value with { Access = Access.Read, Health = Health.Degraded })
            }),
            Live = new([reason]) { StaleSince = since, ReadOnly = true,
                Diagnostics = [$"上次设备状态已过期 · {since.ToLocalTime():HH:mm:ss}"] }
        };
    }

    private static string Failure(Exception e) => e switch
    {
        FileNotFoundException or Win32Exception { NativeErrorCode: 2 or 1060 or 1062 } => "未检测到执一后台服务",
        UnauthorizedAccessException or System.Security.SecurityException or Win32Exception { NativeErrorCode: 5 } =>
            "Daemon 拒绝访问，请检查会话和程序权限",
        InvalidDataException or JsonException => "Daemon 协议或版本不匹配",
        OperationCanceledException or TimeoutException => "Daemon 连接超时",
        _ => "Daemon 连接中断"
    };
    public static DaemonViewClient ForLiveControl() => new(NamedPipeHubClient.ForTelemetry()) { liveControl = true };
    public DaemonViewClient(NamedPipeHubClient pipe) : this((IHubIpcClient)pipe) { }
    internal DaemonViewClient(IHubIpcClient pipe) => this.pipe = pipe;

    private static readonly HubSnapshot Offline = new(ImmutableDictionary<string, Device>.Empty,
        [], [], null, null, false, false, []) { Live = new(["未检测到执一后台服务"]) };

    public async ValueTask<HubSnapshot> PullAsync(CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(800));
        try
        {
            var snapshot = await pipe.PullAsync(timeout.Token).ConfigureAwait(false);
            return latest = snapshot.Live == null ? Expired(latest, "Daemon 协议或版本不匹配") : snapshot;
        }
        catch (OperationCanceledException e) when (!cancellationToken.IsCancellationRequested) { return latest = Expired(latest, Failure(e)); }
        // A peer can reject our image between Connect and GetAccessControl. Windows reports
        // this disconnect as InvalidOperationException. Never trust an unverified peer.
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or TimeoutException or InvalidOperationException or
            Win32Exception or InvalidDataException or JsonException or System.Security.SecurityException)
        {
            return latest = Expired(latest, Failure(e));
        }
    }

    public async ValueTask<Reply> ExecuteAsync(HubCommand command, CancellationToken cancellationToken = default)
    {
        if (command is ThermalRequest { Operation.Change: not RestoreAuto } && latest?.Live?.StaleSince != null)
            return new(Outcome.Locked, latest, []) { Message = "热控读数已过期，请重新连接" };
        if (!liveControl || command is not (ThermalRequest or MemoryRequest or TakeOverLighting { Confirmed: true }))
            return new(Outcome.Locked, await PullAsync(cancellationToken).ConfigureAwait(false), command is Write w ? [w] : []);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(command is TakeOverLighting ? 5000 : 2500);
        try { return await pipe.ExecuteAsync(command, timeout.Token).ConfigureAwait(false); }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or TimeoutException or InvalidOperationException or
            OperationCanceledException or Win32Exception or InvalidDataException or JsonException or System.Security.SecurityException)
        {
            return new(Outcome.Disconnected, Offline, []) { Message = command switch
            {
                MemoryRequest => "内存灯控回执未确认，请重新读取",
                TakeOverLighting => "接管回执未确认，请重新读取",
                _ => "热控回执未确认，请检查同版本提权 Daemon 并恢复自动"
            } };
        }
    }
}
