using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.Ipc;

public interface IDesktopSession
{
    ImmutableArray<GameRule> ReadRules();
    string? Error { get; }
    DaemonServiceState ServiceState => DaemonServiceState.Unknown;
    Outcome Edit(EditGameRule edit);
    string? ForegroundScene();
    string? ForegroundProcess() => null;
    void UpdateGameStatus(bool? fullscreen) { }
    ImmutableArray<Conflict> Conflicts();
}

public sealed partial class UnifiedLiveHubClient
{
    private ImmutableArray<GameRule> rules = [];
    private ImmutableArray<Conflict> conflicts = [];
    private bool sampled;
    private string? previousTarget, automatic;

    // Display changes always need an interactive confirmation and rollback timer.
    static bool Automatic(Scene scene) => scene.Changes.All(w => w.Change is SetVcp { Code: 16 }
        or SetPowerPlan or SetPowerLimit or FollowTemperature { PumpConfirmed: false }
        or RestoreAuto or LightsOff or SetLightEffect);

    private async Task<HubSnapshot> FollowForeground(string? target)
    {
        if (local.Frozen) return current!;
        var previous = previousTarget;
        previousTarget = target;
        // Initial sampling is observation only. A manual override lasts until the next transition.
        if (!sampled || previous == target) { sampled = true; return current!; }
        if (automatic != null && active == automatic)
        {
            var restored = await RestoreScene().ConfigureAwait(false);
            if (!restored.Success) { previousTarget = previous; return current!; }
        }
        if (local.Frozen || target == null || active != null || current!.GlobalMaintenance || current.DisplayConfirmationDeadline != null ||
            current.Scenes.FirstOrDefault(s => s.Id == target && Automatic(s)) is not { } scene) return current!;
        var result = await StartScene(scene).ConfigureAwait(false);
        if (result.Success) automatic = scene.Id;
        return current!;
    }
}
