using UniHub.Shared;

namespace UniHub.Ipc;

public static class PipeNames
{
    public const string UI = "UniHub.UI.v1";
    public const string Agent = "UniHub.Agent.v1";
}

public enum SessionEventKind { Foreground, Locked, SwitchedAway, Ready, Poll }
public enum FullScreenKind { None, Borderless, Exclusive }
public sealed record SessionReport(SessionEventKind Kind, uint ProcessId = 0, FullScreenKind FullScreen = default)
{
    public bool Game { get; init; }
}
public sealed record AgentResponse(string? ManualActionId = null);

internal enum PipeRole { UI, Agent }
internal sealed record Welcome(PipeRole Role, Guid Token);
internal sealed record UiRequest(Guid Token, HubCommand? Command);
internal sealed record AgentRequest(Guid Token, SessionReport Report);
