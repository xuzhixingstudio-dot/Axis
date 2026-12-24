using System.Diagnostics;
using UniHub.Core.Firmware;
using UniHub.MockSandbox;

namespace UniHub.Host;

internal static class FirmwareTools
{
    internal static IFirmwareDownloader Create(bool mock) => mock
        ? new SimulatedFirmwareDownloader()
        : new FirmwareDownloader(new WindowsAuthenticodeVerifier(), OpenVerified);

    // Invoked only while Core holds the reverified file open, after an explicit user click.
    private static bool OpenVerified(string path, bool launch)
    {
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads", "UniHub-Firmware");
        if (!Path.IsPathFullyQualified(directory) || Path.GetDirectoryName(Path.GetFullPath(path)) != directory ||
            !File.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) return false;
        ProcessStartInfo start;
        if (!launch)
            start = new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                $"/select,\"{path}\"");
        else if (Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase))
            start = new(path) { UseShellExecute = true };
        else if (Path.GetExtension(path).Equals(".msi", StringComparison.OrdinalIgnoreCase))
            start = new(Path.Combine(Environment.SystemDirectory, "msiexec.exe"))
                { UseShellExecute = true, ArgumentList = { "/i", path } };
        else return false;
        using var process = Process.Start(start);
        return process != null;
    }
}
