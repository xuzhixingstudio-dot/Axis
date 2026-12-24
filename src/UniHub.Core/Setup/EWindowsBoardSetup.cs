using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using UniHub.Shared;
using static UniHub.Shared.BoardSetupPhase;
using static UniHub.Shared.DaemonServiceState;

namespace UniHub.Core.Setup;

internal sealed class WindowsBoardSetup(Func<CancellationToken, ValueTask<HubSnapshot>> pull) : IBoardSetupPlatform
{
    private volatile DaemonServiceState service;
    private volatile bool portable = true;
    public DaemonServiceState ServiceState => service;
    public bool IsPortable => portable;

    private static bool Installed()
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess) return false;
        try { ProtectedDeployment.Validate("UniHub.Host.exe"); return true; }
        catch (Exception) { return false; }
    }

    internal async Task<BoardObservation> ObserveAsync(BoardBenefitReport report, bool settling, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows()) return new(Unknown);
        service = Query("UniHubDaemon");
        portable = !Installed();
        var started = Stopwatch.StartNew();
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var driver = Query("PawnIO");
            if (driver == DaemonServiceState.Running && !ProtectedDeployment.DriverVersionAllowed(installing: false))
                return new(Unknown);
            var observation = new BoardObservation(driver);
            if (service == DaemonServiceState.Running && driver == DaemonServiceState.Running)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(3));
                try
                {
                    var snapshot = await pull(timeout.Token);
                    observation = new(driver, true, HasReadings(snapshot, report, TimeProvider.System.GetTimestamp()));
                }
                catch (Exception) when (!token.IsCancellationRequested) { /* no verified reply */ }
            }
            if (!settling || observation.Readings || started.Elapsed >= TimeSpan.FromSeconds(8) ||
                driver == DaemonServiceState.Running && service is Stopped or NotInstalled) return observation;
            await Task.Delay(400, token);
            service = Query("UniHubDaemon");
        }
    }

    internal static bool HasReadings(HubSnapshot snapshot, BoardBenefitReport report, long now)
    {
        if (snapshot.Live?.StaleSince != null ||
            snapshot.Devices.GetValueOrDefault("board") is not { Connected: true, Handle: HandleState.Acquired } board ||
            board.Find<Telemetry>() is not { Samples: > 0 } sample || sample.Samples > now ||
            TimeProvider.System.GetElapsedTime(sample.Samples, now) >= TimeSpan.FromSeconds(3)) return false;
        return sample.Metrics.Any(metric => metric.Key != "board.chip" &&
            (report.Cpu != BoardBenefit.None && report.CpuReadings.Contains(metric.Key) ||
             report.Board != BoardBenefit.None && report.BoardReadings.Contains(metric.Key)));
    }

    public async Task<BoardSetupPhase> InstallAsync(FirmwareDownloadResult verified, CancellationToken token)
    {
        if (portable || !OperatingSystem.IsWindows() || !ProtectedDeployment.DriverVersionAllowed(installing: true))
            return Untrusted;
        var bytes = SetupDownload.ReadVerified(verified);
        if (bytes == null) return Untrusted;
        return await Elevate(bytes, token);
    }

    public Task<BoardSetupPhase> EnableServiceAsync(CancellationToken token)
    {
        if (portable) return Task.FromResult(Untrusted);
        service = Query("UniHubDaemon");
        return service switch
        {
            DaemonServiceState.Running => Task.FromResult(Starting),
            NotInstalled or Stopped => Elevate(null, token),
            _ => Task.FromResult(Failed)
        };
    }

    private static async Task<BoardSetupPhase> Elevate(byte[]? bytes, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows() || !Installed()) return Untrusted;
        var id = Guid.NewGuid().ToString("N");
        using var pipe = bytes == null ? null : new NamedPipeServerStream(ProtectedDeployment.Channel + id,
            PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var root = ProtectedDeployment.Root;
        var command = new ProcessStartInfo(Path.Combine(root, ProtectedDeployment.Helper))
        {
            WorkingDirectory = root, UseShellExecute = true, Verb = "runas",
            Arguments = bytes == null ? "service" : "driver " + id
        };
        token.ThrowIfCancellationRequested();
        try
        {
            using var process = Process.Start(command);
            if (process == null) return Failed;
            // Once approved, wait for the helper's cleanup even if the desk closes.
            var finished = process.WaitForExitAsync();
            if (pipe != null)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
                try
                {
                    var connected = pipe.WaitForConnectionAsync(timeout.Token);
                    if (await Task.WhenAny(finished, connected) == connected)
                    {
                        await connected;
                        if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out int client) || client != process.Id)
                            throw new InvalidDataException("Wrong setup helper");
                        await pipe.WriteAsync(bytes!, timeout.Token);
                    }
                }
                finally
                {
                    pipe.Close();
                    await finished;
                }
            }
            await finished;
            return process.ExitCode switch { 0 => Starting, 2 => Untrusted, 3010 or 1641 => RestartRequired, 1223 => Cancelled, _ => Failed };
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) { return Cancelled; }
    }

    private static DaemonServiceState Query(string name)
    {
        if (!OperatingSystem.IsWindows()) return Unknown;
        var scm = OpenSCManager(null, null, 1); // SC_MANAGER_CONNECT
        if (scm == 0) return Unknown;
        try
        {
            var handle = OpenService(scm, name, 4); // SERVICE_QUERY_STATUS
            if (handle == 0) return Marshal.GetLastWin32Error() == 1060 ? NotInstalled : Unknown;
            try
            {
                if (!QueryServiceStatus(handle, out var status)) return Unknown;
                return status.State switch { 4 => DaemonServiceState.Running, 1 => Stopped, _ => Unknown };
            }
            finally { CloseServiceHandle(handle); }
        }
        finally { CloseServiceHandle(scm); }
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out int processId);

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus { public int Type, State, Controls, ExitCode, ServiceExitCode, Checkpoint, WaitHint; }
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint OpenSCManager(string? server, string? database, int access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint OpenService(nint manager, string service, int access);
    [DllImport("advapi32.dll")] private static extern bool QueryServiceStatus(nint service, out ServiceStatus status);
    [DllImport("advapi32.dll")] private static extern bool CloseServiceHandle(nint handle);
}
