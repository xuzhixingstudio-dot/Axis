using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.Principal;
using UniHub.Core.Setup;

if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess) return 1;
try
{
    using var user = WindowsIdentity.GetCurrent();
    if (!new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator)) return 1;
    ProtectedDeployment.Validate(ProtectedDeployment.Helper);
    if (args is ["service"]) return RunService();
    if (args is ["driver", var id] && Guid.TryParseExact(id, "N", out var transfer))
        return await InstallDriver(transfer);
    return 1;
}
catch (Exception) { return 1; }

[SupportedOSPlatform("windows")]
static int RunService()
{
    var root = ProtectedDeployment.Root;
    var powershell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
    var command = Command(powershell, root, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp"));
    foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "RemoteSigned",
        "-File", Path.Combine(root, ProtectedDeployment.Script), "-StartAfterInstall" })
        command.ArgumentList.Add(argument);
    command.Environment["PSModulePath"] = Path.Combine(Path.GetDirectoryName(powershell)!, "Modules");
    command.CreateNoWindow = true;
    return Run(command) == 0 ? 0 : 1;
}

[SupportedOSPlatform("windows")]
static async Task<int> InstallDriver(Guid transfer)
{
    var release = SetupRelease.Current;
    if (!release.Approved || !ProtectedDeployment.DriverVersionAllowed(installing: true)) return 2;
    var stage = ProtectedDeployment.CreateStage();
    var path = Path.Combine(stage.FullName, SetupRelease.FileName);
    try
    {
        // No privileged open of a path supplied by the desktop. The local server
        // cannot impersonate the elevated client. Bound both time and byte count.
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
        using (var pipe = new NamedPipeClientStream(".", ProtectedDeployment.Channel + transfer.ToString("N"),
            PipeDirection.In, PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous))
        {
            await pipe.ConnectAsync(timeout.Token);
            var bytes = new byte[release.Size];
            await pipe.ReadExactlyAsync(bytes, timeout.Token);
            if (await pipe.ReadAsync(new byte[1], timeout.Token) != 0) return 2;
            await using var output = ProtectedDeployment.CreateInstaller(path);
            await output.WriteAsync(bytes, timeout.Token);
        }

        ProtectedDeployment.CheckParents(stage);
        var installer = new FileInfo(path);
        ProtectedDeployment.RequirePlain(installer);
        ProtectedDeployment.ValidateAcl(installer, staging: true);
        using var locked = File.OpenRead(path);
        if (release.Verify(locked) == null || !ProtectedDeployment.DriverVersionAllowed(installing: true)) return 2;
        // Interactive official UI only. Keep the verified file locked through launch.
        return ProtectedDeployment.InstallerExitCode(Run(Command(path, stage.FullName, stage.FullName)));
    }
    finally
    {
        ProtectedDeployment.CleanupStage(() =>
        {
            if (!OperatingSystem.IsWindows()) return;
            ProtectedDeployment.CheckParents(stage);
            ProtectedDeployment.ValidateAcl(stage, staging: true);
            File.Delete(path);
            // The wizard may also leave temporary files in its private TEMP.
            stage.Delete(recursive: true);
        });
    }
}

static int Run(ProcessStartInfo command)
{
    using var child = Process.Start(command) ?? throw new IOException();
    child.WaitForExit();
    return child.ExitCode;
}

[SupportedOSPlatform("windows")]
static ProcessStartInfo Command(string exe, string directory, string temp)
{
    var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    var info = new ProcessStartInfo(exe) { WorkingDirectory = directory, UseShellExecute = false };
    info.Environment.Clear();
    info.Environment["SystemRoot"] = info.Environment["WINDIR"] = windows;
    info.Environment["SystemDrive"] = Path.GetPathRoot(windows)!.TrimEnd('\\');
    info.Environment["ProgramFiles"] = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    info.Environment["ProgramData"] = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
    info.Environment["ComSpec"] = Path.Combine(Environment.SystemDirectory, "cmd.exe");
    info.Environment["PATH"] = Environment.SystemDirectory + ";" + windows;
    info.Environment["TEMP"] = info.Environment["TMP"] = temp;
    return info;
}
