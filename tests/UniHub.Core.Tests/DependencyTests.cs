using System.Diagnostics;
using System.Security;

namespace UniHub.Core.Tests;

public sealed class DependencyTests
{
    [Theory]
    [InlineData("UniHub.Shared", "UniHub.Core", false)]
    [InlineData("UniHub.Transport", "UniHub.Shared", true)]
    [InlineData("UniHub.Transport", "UniHub.Core", false)]
    [InlineData("adapters/UniHub.Adapter.WebOsTv", "UniHub.Transport", true)]
    [InlineData("adapters/UniHub.Adapter.WebOsTv", "UniHub.Core", false)]
    [InlineData("adapters/Alpha", "UniHub.Transport", true)]
    [InlineData("adapters/Alpha", "adapters/Beta", false)]
    [InlineData("adapters/Alpha", "UniHub.Core", false)]
    [InlineData("UniHub.Core", "UniHub.Shared", true)]
    [InlineData("UniHub.Core", "UniHub.Transport", false)]
    [InlineData("UniHub.Core", "adapters/UniHub.Shared", false)]
    [InlineData("UniHub.Core", "UniHub.UI", false)]
    [InlineData("UniHub.MockSandbox", "UniHub.Core", true)]
    [InlineData("UniHub.MockSandbox", "UniHub.Transport", false)]
    [InlineData("UniHub.Ipc", "UniHub.Transport", true)]
    [InlineData("UniHub.Ipc", "UniHub.Core", false)]
    [InlineData("UniHub.ThermalGuard", "UniHub.Shared", true)]
    [InlineData("UniHub.ThermalGuard", "UniHub.Transport", false)]
    [InlineData("UniHub.UI", "UniHub.Shared", true)]
    [InlineData("UniHub.UI", "UniHub.Ipc", false)]
    [InlineData("UniHub.Daemon", "UniHub.Core", true)]
    [InlineData("UniHub.SessionAgent", "UniHub.Ipc", true)]
    [InlineData("UniHub.Host", "adapters/Alpha", true)]
    [InlineData("UniHub.Host", "UniHub.Daemon", false)]
    [InlineData("adapters/Alpha", "UniHub.Ipc", false)]
    public Task BuildRejectsForbiddenReferenceEvenAlongsideValidOne(string source, string target, bool allowed) =>
        CheckGate(source, target, allowed ? null : "UH001");

    [Fact]
    public Task BuildRejectsUnregisteredSourceEvenWithoutReferences() =>
        CheckGate("UniHub.Unregistered", null, "UH002");

    private static async Task CheckGate(string source, string? target, string? expectedError)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "UniHub.sln"))) root = root.Parent;
        Assert.NotNull(root);
        var temp = Directory.CreateTempSubdirectory("UniHub-gate-");
        try
        {
            File.Copy(Path.Combine(root.FullName, "Directory.Build.targets"), Path.Combine(temp.FullName, "Directory.Build.targets"));
            var dir = Directory.CreateDirectory(Path.Combine(temp.FullName, "src", source));
            string Reference(string name)
            {
                var path = Path.Combine(temp.FullName, "src", name, Path.GetFileName(name) + ".csproj");
                var relative = Path.GetRelativePath(dir.FullName, path).Replace('\\', '/');
                return $"<ProjectReference Include=\"./{SecurityElement.Escape(relative)}\" />";
            }
            var extra = source == "UniHub.Shared" || target is null or "UniHub.Shared" ? "" : Reference("UniHub.Shared");
            var project = Path.Combine(dir.FullName, Path.GetFileName(source) + ".csproj");
            await File.WriteAllTextAsync(project, $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
                  <ItemGroup>{extra}{(target == null ? "" : Reference(target))}</ItemGroup>
                </Project>
                """);
            var start = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = root.FullName,
                ArgumentList = { "msbuild", project, "-nologo", "-t:CheckUniHubDependencies" },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var process = Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            var log = await stdout + await stderr;
            Assert.True((process.ExitCode == 0) == (expectedError == null), log);
            if (expectedError != null) Assert.Contains(expectedError, log);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }
}
