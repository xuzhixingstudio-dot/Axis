using UniHub.Shared;

namespace UniHub.Host;

internal enum LaunchMode { Control, ReadOnly, Mock, Daemon, DaemonDev }

internal static class LaunchOptions
{
    internal static LaunchMode ParseMode(string? mode) => mode switch
    {
        null or "live-control" => LaunchMode.Control,
        "mock" => LaunchMode.Mock,
        "daemon" => LaunchMode.Daemon,
        "daemon-dev" => LaunchMode.DaemonDev,
        "live-readonly" or "live" => LaunchMode.ReadOnly,
        _ => LaunchMode.ReadOnly
    };

    internal static AppRunMode? Desk(this LaunchMode mode) => mode switch
    {
        LaunchMode.Control => AppRunMode.LiveControl,
        LaunchMode.ReadOnly => AppRunMode.LiveReadOnly,
        LaunchMode.Mock => AppRunMode.Mock,
        _ => null
    };

    internal static LaunchMode FromDesk(AppRunMode mode) => mode switch
    {
        AppRunMode.LiveControl => LaunchMode.Control,
        AppRunMode.Mock => LaunchMode.Mock,
        _ => LaunchMode.ReadOnly
    };

    internal static bool Minimized(string[] args) => args.Contains("--minimized", StringComparer.OrdinalIgnoreCase);
}
