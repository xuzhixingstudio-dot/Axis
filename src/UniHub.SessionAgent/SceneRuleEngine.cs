using System.ComponentModel;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Text.Json;
using UniHub.Ipc;

namespace UniHub.SessionAgent;

// This overlay owns only the agent's foreground sampling interval. Never replay a
// stale hardware snapshot or send UI commands when a game loses focus.
internal sealed class SceneRuleEngine
{
    private ImmutableArray<SceneRule> rules;
    private readonly SceneRuleStore? store;
    private readonly Func<uint, string?> processName;
    internal bool Paused { get; private set; } = true;
    internal string? TargetSceneId { get; private set; }
    internal bool Competitive => TargetSceneId == "competitive";
    internal int Interval(int baseline) => Competitive ? Math.Max(2500, baseline) : baseline;

    internal SceneRuleEngine(IEnumerable<string>? competitive = null, Func<uint, string?>? resolve = null,
        SceneRuleStore? store = null)
    {
        // An explicit --competitive list is a session-only override, including an empty list.
        this.store = competitive == null ? store : null;
        rules = competitive == null ? SceneRuleStore.Defaults :
            [.. competitive.Where(name => name.Length != 0).Select(name => new SceneRule(name, "competitive"))];
        processName = resolve ?? Resolve;
    }

    // Called by the existing sampling timer, never inside the foreground event hook.
    internal bool Reload()
    {
        if (store == null) return true;
        try { rules = store.Load(); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            return false; // Keep the last complete snapshot during a failed edit.
        }
    }

    private static string? Resolve(uint pid)
    {
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception
            or NotSupportedException) { return null; }
    }

    internal static SessionEventKind? SessionSwitch(int reason, bool localUnlocked) => reason switch
    {
        7 => SessionEventKind.Locked,
        2 or 3 or 4 or 6 => SessionEventKind.SwitchedAway,
        1 or 5 or 8 => localUnlocked ? SessionEventKind.Ready : SessionEventKind.SwitchedAway,
        _ => null
    };

    internal void ChangeSession(SessionEventKind kind)
    {
        Paused = kind != SessionEventKind.Ready;
        TargetSceneId = null;
    }

    internal SessionReport? Observe(SessionReport foreground)
    {
        if (Paused || foreground.Kind != SessionEventKind.Foreground) return null;
        TargetSceneId = null;
        if (foreground.ProcessId != 0 && processName(foreground.ProcessId) is { } name)
        {
            string key = SceneRuleStore.Normalize(name);
            TargetSceneId = rules.FirstOrDefault(rule => string.Equals(SceneRuleStore.Normalize(rule.ProcessName),
                key, StringComparison.OrdinalIgnoreCase))?.SceneId;
        }
        // v1 has PID and actual fullscreen only. A windowed game must never
        // masquerade as fullscreen, or hide the desktop HUD incorrectly.
        return foreground;
    }
}
