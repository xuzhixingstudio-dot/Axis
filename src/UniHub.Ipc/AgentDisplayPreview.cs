using System.Diagnostics;
using UniHub.Shared;
using UniHub.Transport;

namespace UniHub.Ipc;

internal enum PreviewAction { Begin, Confirm, Restore, Status }
internal sealed record PreviewRequest(Guid Owner, PreviewAction Action, Layout? Layout = null)
{
    internal static string PipeName
    {
        get
        {
            using var process = Process.GetCurrentProcess();
            return $"UniHub.Display.v1.{process.SessionId}";
        }
    }
}
internal sealed record PreviewReply(bool Accepted, DateTimeOffset? Deadline, bool Failed);

// Each exchange owns only its pipe. A lost reply may mean the agent has already applied
// the layout. Never start another transaction locally after sending a remote command.
public sealed class AgentDisplayPreview(IDisplayPreview local) : IDisplayPreview
{
    private readonly Guid owner = Guid.NewGuid();
    private bool remote, failed;
    private DateTimeOffset? deadline;
    internal Func<PreviewRequest, PreviewReply?> Exchange { get; init; } = Send;
    public string? Warning { get; private set; }

    private static PreviewReply? Send(PreviewRequest request)
    {
        using var pipe = LocalPipe.Client(PreviewRequest.PipeName);
        try { pipe.Connect(350); }
        catch (TimeoutException)
        {
            // A busy agent may already own another preview. Never race it with a local SET.
            if (!Mutex.TryOpenExisting(@"Local\UniHub.SessionAgent.v1", out var instance)) return null;
            instance.Dispose();
            throw new IOException("SessionAgent 暂时无响应，未切换显示配置");
        }
        if (!LocalPipe.IsDisplayAgent(pipe)) throw new IOException("SessionAgent 身份校验失败");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        Frames.WriteAsync(pipe, request, timeout.Token).AsTask().GetAwaiter().GetResult();
        return Frames.ReadAsync<PreviewReply>(pipe, timeout.Token).AsTask().GetAwaiter().GetResult();
    }

    public DisplayTopology Read() => local.Read();
    public bool RollbackFailed => failed || local.RollbackFailed;
    public DateTimeOffset? Deadline
    {
        get
        {
            if (remote && deadline <= DateTimeOffset.UtcNow)
            {
                try { Request(PreviewAction.Status); }
                catch (Exception) { failed = true; deadline = null; }
            }
            return remote ? deadline : local.Deadline;
        }
    }

    private bool Request(PreviewAction action, Layout? layout = null)
    {
        var response = Exchange(new(owner, action, layout)) ?? throw new IOException("SessionAgent 失联");
        // A refusal is not evidence that an earlier transaction has ended. Keep
        // routing retries to the original agent, including after a lost Begin reply.
        if (!response.Accepted && action != PreviewAction.Begin)
        {
            failed = true;
            deadline = response.Deadline;
            remote = true;
            return false;
        }
        failed = response.Failed || action == PreviewAction.Begin && response.Accepted && response.Deadline == null;
        deadline = response.Deadline;
        remote = deadline.HasValue || failed;
        return response.Accepted;
    }

    public void Preview(Layout layout)
    {
        if (!remote && (local.Deadline != null || Exchange(new(owner, PreviewAction.Status)) == null))
        {
            Warning = "SessionAgent 未在线，已降级为 Host 内 15 秒回滚。强制结束 Host 将无法自动恢复。";
            local.Preview(layout);
            return;
        }
        Warning = null;
        remote = true;
        try
        {
            if (!Request(PreviewAction.Begin, layout) || failed || deadline == null) throw new IOException("SessionAgent 拒绝显示预览");
        }
        catch
        {
            if (remote) failed = true;
            throw;
        }
    }

    public bool Confirm() => remote ? Request(PreviewAction.Confirm) && !remote : local.Confirm();
    public void Rollback()
    {
        if (!remote) local.Rollback();
        else if (!Request(PreviewAction.Restore) || remote) throw new IOException("SessionAgent 回滚未确认");
    }

    public void Dispose()
    {
        try { if (remote) Rollback(); }
        finally { local.Dispose(); }
    }
}
