using System.Diagnostics;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text.Json;
using UniHub.Ipc;
using UniHub.Shared;
using Board = UniHub.Adapter.PlatformSensors;

namespace UniHub.Daemon;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        using var identity = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        switch (args)
        {
            case [] when identity.IsSystem && process.SessionId == 0:
                ServiceBase.Run(new HubService());
                return 0;
            case ["--probe-sensors"]:
                var sample = Board.Probe.CaptureDaemon();
                var data = (Telemetry)Board.Codec.Decode(sample).Value;
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    sample.Status, sample.Elevated, sample.PawnIoRunning, data.Metrics,
                    MissingChannels = Board.Codec.MissingChannels(sample)
                }, new JsonSerializerOptions { WriteIndented = true }));
                return sample.Elevated && sample.PawnIoRunning == true && sample.Error == null ? 0 : 1;
            case ["--console"]:
                if (process.SessionId <= 0 || identity.IsSystem ||
                    !new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
                {
                    Console.Error.WriteLine("ElevationRequired");
                    return 1;
                }
                try { return await RunConsoleAsync(process.SessionId, identity); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or
                    System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    Console.Error.WriteLine($"Console daemon unavailable ({e.HResult:X8}).");
                    return 1;
                }
            default:
                Console.Error.WriteLine("Use the Windows service, --console or --probe-sensors.");
                return 2;
        }
    }

    private static async Task<int> RunConsoleAsync(int session, WindowsIdentity admin)
    {
        bool Active() => ConsoleSession.ActiveId() == session && ConsoleSession.IsUnlocked(session);
        if (!Active()) throw new UnauthorizedAccessException();
        using var user = ConsoleSession.LinkedUser(admin);
        using var hub = TelemetryHub.Create();
        using var server = NamedPipeHubServer.ForConsole(hub, user, session, Active);
        using var stop = new CancellationTokenSource();
        void Cancel(object? sender, ConsoleCancelEventArgs args) { args.Cancel = true; stop.Cancel(); }
        Console.CancelKeyPress += Cancel;
        try
        {
            var serving = server.RunAsync(stop.Token);
            if (!serving.IsCompleted)
            {
                hub.Start();
                Console.WriteLine("UniHub.UI.v1 · TELEMETRY + GUARDED THERMAL · Ctrl+C to exit");
                while (!serving.IsCompleted && !stop.IsCancellationRequested && Active())
                    await Task.WhenAny(serving, Task.Delay(250));
                server.Revoke();
            }
            await serving;
            return 0;
        }
        finally { Console.CancelKeyPress -= Cancel; }
    }
}
