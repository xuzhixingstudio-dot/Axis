using System.Collections.Immutable;
using System.Diagnostics;
using System.Security.Principal;
using UniHub.Daemon;
using UniHub.Ipc;
using UniHub.Shared;

namespace UniHub.Ipc.Tests;

public class DaemonTests
{
    [Fact]
    public async Task RealLocalPipePublishesFreshSamplesAndLocksEveryCommand()
    {
        using var identity = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var token = deadline.Token;
        var name = $"UniHub.Tests.Daemon.{Guid.NewGuid()}";
        long counter = 0;
        Device[] Sample()
        {
            var data = new Telemetry("fixture", [new("tctl", "CPU", 64, "°C", 1)], Interlocked.Increment(ref counter));
            return [new("board", "fixture", DeviceCategory.System, "CPU", "board",
                ImmutableDictionary<CapabilityId, Slot>.Empty.Add(data.Id, new(data, Access.Read)))];
        }
        using var hub = new TelemetryHub(new LiveReadOnlyHubClient(new LiveSource("fixture", Sample)));
        using var server = new NamedPipeHubServer(hub, identity, process.SessionId, Environment.ProcessPath!,
            Environment.ProcessPath!, (_, _) => throw new InvalidOperationException(), name, name + ".agent");
        var serving = server.RunAsync(token);
        try
        {
            hub.Start();
            var client = new NamedPipeHubClient(name, false);
            async Task<Telemetry> NewerThan(long previous)
            {
                while (true)
                {
                    var snapshot = await client.PullAsync(token);
                    Assert.NotNull(snapshot.Live);
                    if (snapshot.Devices.GetValueOrDefault("board")?.Find<Telemetry>() is { } t && t.Samples > previous)
                        return t;
                    await Task.Delay(50, token);
                }
            }
            var first = await NewerThan(0);
            Assert.Equal(64, Assert.Single(first.Metrics).Value);
            await NewerThan(first.Samples);
            HubCommand[] commands = [new Write("board", new SetDpi([800], 0)), new SetCompetitive(true),
                new RestoreBaseline(), new ApplyScene("test"), new SetPolicyConfig(true), new SetMaintenance(true),
                new SetReleased("board", true), new MemoryRequest(MemoryAction.Off), new RevertScene(), new ResolveDisplay(true)];
            foreach (var command in commands)
            {
                var reply = await client.ExecuteAsync(command, token);
                Assert.Equal(Outcome.Locked, reply.Outcome);
                Assert.False(reply.State.Competitive);
                Assert.False(reply.State.GlobalMaintenance);
                Assert.Equal(Access.Read, reply.State.Devices["board"].Capabilities[CapabilityId.Telemetry].Access);
            }

            using var connection = LocalPipe.Client(name);
            await connection.ConnectAsync(token);
            Assert.False(LocalPipe.IsConsole(connection));
            await Frames.ReadAsync<Welcome>(connection, token);
            var view = new DaemonViewClient(new NamedPipeHubClient(name, true));
            var unavailable = await view.PullAsync(token);
            Assert.Empty(unavailable.Devices);
            Assert.Contains("拒绝访问", Assert.Single(unavailable.Live!.Unavailable));
            server.Revoke();
            await serving.WaitAsync(token);
            try { Assert.Equal(0, await connection.ReadAsync(new byte[1], token)); }
            catch (IOException) { }
        }
        finally
        {
            server.Revoke();
            await serving.WaitAsync(token);
        }
    }

    [Fact]
    public void OutputsContainNoLegacyDriver()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "UniHub.sln"))) root = root.Parent;
        Assert.NotNull(root);
        foreach (var project in new[] { "UniHub.Daemon", "UniHub.Host" })
        {
            var folder = Path.Combine(root.FullName, "src", project, "bin");
            if (!Directory.Exists(folder) && project == "UniHub.Host") continue; // standalone IPC tests
            Assert.Empty(Directory.EnumerateFiles(folder, "WinRing0*", SearchOption.AllDirectories));
            Assert.Empty(Directory.EnumerateFiles(folder, "RAMSPDToolkit*", SearchOption.AllDirectories));
        }
    }
}
