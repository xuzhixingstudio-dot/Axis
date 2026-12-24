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

    internal static bool Minimized(string[] args) => args.Contains("--minimized", StringComparer.OrdinalIgnoreCase);
}
