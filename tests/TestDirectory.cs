using System.Diagnostics;

namespace UniHub;

internal static class TestDirectory
{
    public static DirectoryInfo CreateRoot(string? prefix = null)
    {
        var temp = Directory.CreateTempSubdirectory(prefix);
        // The macOS default TMPDIR starts with the /var symlink. Only the
        // redirect inserted by the test should trip the ancestor check.
        return OperatingSystem.IsMacOS() && temp.FullName.StartsWith("/var/", StringComparison.Ordinal)
            ? new DirectoryInfo("/private" + temp.FullName) : temp;
    }

    // Callers unlink the redirect non-recursively before deleting their fixture tree.
    public static void CreateLink(string link, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }

        // Junctions work as a standard user. Avoid PowerShell startup and keep
        // arbitrary temp paths quoted even when they contain cmd metacharacters.
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true,
            Arguments = "/d /v:off /c mklink /J \"%TEST_LINK%\" \"%TEST_TARGET%\"",
            Environment = { ["TEST_LINK"] = link, ["TEST_TARGET"] = target }
        })!;
        if (!process.WaitForExit(15000))
        {
            process.Kill();
            process.WaitForExit();
            throw new TimeoutException("mklink /J did not finish within 15 seconds.");
        }
        Assert.Equal(0, process.ExitCode);
        Assert.True(File.GetAttributes(link).HasFlag(FileAttributes.ReparsePoint));
    }
}
