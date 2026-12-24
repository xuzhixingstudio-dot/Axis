using UniHub.Ipc;

namespace UniHub.Daemon;

internal sealed class AgentStatus
{
    private readonly Lock gate = new();
    private SessionReport? latest;
    private long last;
    private bool revoked;
    private bool wasLocked;

    internal void Reset()
    {
        lock (gate)
        {
            latest = null;
            revoked = false;
        }
    }

    internal void Record(SessionReport report)
    {
        lock (gate)
        {
            if (revoked) return;
            if (report.Kind != SessionEventKind.Poll) latest = report;
            last = Environment.TickCount64;
            revoked = report.Kind is SessionEventKind.Locked or SessionEventKind.SwitchedAway;
            wasLocked = report.Kind == SessionEventKind.Locked;
        }
    }

    internal bool? FullscreenGame
    {
        get
        {
            lock (gate)
            {
                if (revoked || Environment.TickCount64 - last > 10000 || latest?.Kind != SessionEventKind.Foreground)
                    return null;
                return latest.Game && latest.FullScreen is FullScreenKind.Borderless or FullScreenKind.Exclusive;
            }
        }
    }

    internal string Describe()
    {
        lock (gate)
        {
            var status = latest switch
            {
                null => wasLocked ? "曾锁屏 · 等待重新上报" : "等待上报",
                { Kind: SessionEventKind.Locked } => "已锁屏 · 管道已吊销",
                { Kind: SessionEventKind.SwitchedAway } => "已切换会话",
                _ when Environment.TickCount64 - last > 10000 => "心跳超时",
                { Kind: SessionEventKind.Foreground } f => (f.Game ? "前台游戏" : "普通前台") +
                    " · " + (f.FullScreen switch { FullScreenKind.Borderless => "无边框全屏",
                        FullScreenKind.Exclusive => "独占全屏", _ => "非全屏" }),
                _ => "已解锁 · 在线"
            };
            return "SessionAgent  /  " + status;
        }
    }
}
