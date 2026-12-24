using System.ComponentModel;
using System.Runtime.InteropServices;
using UniHub.Ipc;

namespace UniHub.SessionAgent;

internal sealed class AgentWindow : NativeWindow, IDisposable
{
    private readonly IForegroundMonitor monitor;
    private readonly SceneRuleEngine scenes;
    private readonly Action<string>? log;
    private readonly NamedPipeAgentClient client = new();
    private readonly MacroDeck deck = new();
    private readonly System.Windows.Forms.Timer timer = new();
    private CancellationTokenSource generation = new();
    private SessionReport? sent;
    private SessionReport? pending;
    private bool busy;
    private bool disposed;
    private bool retryReady;
    private bool invalidRules;

    internal AgentWindow(IForegroundMonitor monitor, SceneRuleEngine scenes, Action<string>? log)
    {
        this.monitor = monitor;
        this.scenes = scenes;
        this.log = log;
        CreateHandle(new CreateParams());
        if (!WTSRegisterSessionNotification(Handle, 0)) throw new Win32Exception();
        timer.Tick += Tick;
        timer.Interval = 1000;
        timer.Start();
        // A local logon/console connect can precede WTSActive. Never sample
        // foreground or execute actions until WTS confirms a local unlock.
        retryReady = true;
        Tick(null, EventArgs.Empty);
    }

    private void Tick(object? sender, EventArgs e)
    {
        if (retryReady && LocalSession.Unlocked()) ChangeSession(SessionEventKind.Ready);
        if (scenes.Paused) return;
        bool loaded = scenes.Reload();
        if (!loaded && !invalidRules) log?.Invoke("Cannot load scene-rules.json. Keeping previous rules.");
        invalidRules = !loaded;
        OnForeground(monitor.Current());
    }

    private void OnForeground(SessionReport foreground)
    {
        bool wasCompetitive = scenes.Competitive;
        if (scenes.Observe(foreground) is not { } report) return;
        report = report with { Game = scenes.Competitive };
        if (wasCompetitive != scenes.Competitive)
        {
            timer.Interval = scenes.Interval(1000);
            log?.Invoke(scenes.Competitive ? "competitive" : "baseline");
        }
        // A disconnected service must not delay local scene transitions.
        if (busy) pending = report;
        else Send(report == sent ? new(SessionEventKind.Poll) : report);
    }

    private void ChangeSession(SessionEventKind kind)
    {
        monitor.Changed -= OnForeground;
        scenes.ChangeSession(kind);
        if (!scenes.Paused) monitor.Changed += OnForeground;
        retryReady = false;
        timer.Interval = 1000;
        generation.Cancel();
        generation.Dispose();
        generation = new();
        pending = sent = null;
        log?.Invoke(kind.ToString());
        Send(new(kind));
    }

    protected override void WndProc(ref Message message)
    {
        const int sessionChanged = 0x02B1, endSession = 0x16, close = 0x10;
        if (message.Msg == close || (message.Msg == endSession && message.WParam != 0))
        {
            Application.ExitThread();
            return;
        }
        if (message.Msg == sessionChanged && !disposed)
        {
            int reason = (int)message.WParam;
            bool resume = reason is 1 or 5 or 8;
            if (SceneRuleEngine.SessionSwitch(reason, resume && LocalSession.Unlocked()) is { } change)
            {
                // A premature unlock must not revoke the newly attached service pipe.
                if (!resume || change == SessionEventKind.Ready || !scenes.Paused)
                    ChangeSession(change);
                retryReady = scenes.Paused && resume;
                if (!scenes.Paused) OnForeground(monitor.Current());
            }
        }
        base.WndProc(ref message);
    }

    private async void Send(SessionReport report)
    {
        var active = generation;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(active.Token);
        deadline.CancelAfter(TimeSpan.FromSeconds(4));
        busy = true;
        try
        {
            var response = await client.ReportAsync(report, deadline.Token);
            if (deadline.IsCancellationRequested || active != generation || disposed) return;
            if (report.Kind == SessionEventKind.Foreground) sent = report;
            if (!scenes.Paused && report.Kind == SessionEventKind.Poll && response.ManualActionId is { } id &&
                LocalSession.Unlocked()) deck.Execute(id, ActionOrigin.ManualButton);
        }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or
            UnauthorizedAccessException or InvalidOperationException or Win32Exception or InvalidDataException or System.Text.Json.JsonException)
        {
            if (active == generation) sent = null;
        }
        finally
        {
            if (active == generation && !disposed)
            {
                busy = false;
                var latest = pending;
                pending = null;
                if (latest != null && latest != sent && !scenes.Paused) Send(latest);
            }
        }
    }

    public void Dispose()
    {
        disposed = true;
        generation.Cancel();
        generation.Dispose();
        timer.Dispose();
        monitor.Changed -= OnForeground;
        WTSUnRegisterSessionNotification(Handle);
        DestroyHandle();
    }

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSRegisterSessionNotification(nint window, int flags);

    [DllImport("wtsapi32.dll")]
    private static extern bool WTSUnRegisterSessionNotification(nint window);
}
