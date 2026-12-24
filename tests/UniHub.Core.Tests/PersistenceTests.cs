using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Time.Testing;

namespace UniHub.Core.Tests;

public sealed class PersistenceTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("UniHub-state-");
    private string FilePath => Path.Combine(root.FullName, "state.json");
    private StatePersistence Open() => new(root.FullName);
    public void Dispose() => root.Delete(recursive: true);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool CreateHardLinkW(string link, string existing, nint security);

    [Fact]
    public void AtomicReplacementPreservesFirstBaselineAndOldFile()
    {
        var store = Open();
        var initial = store.Load();
        Assert.Null(initial.Diagnostic);
        Assert.False(initial.State.RequiresVerification);
        const string field = "monitor/displayDdc/0x10";
        store.Save(initial.State with
        {
            FirstBaselineSummary = "首次读取",
            BaselineOverrides = initial.State.BaselineOverrides.Add(field, "65"),
            FloatingHudPosition = new(-145, 300)
        });
        // A second name for the original NTFS file distinguishes replace from in-place writes.
        string original = Path.Combine(root.FullName, "original.json");
        if (OperatingSystem.IsWindows()) Assert.True(CreateHardLinkW(original, FilePath, 0));
        var saved = store.Load().State;
        store.Save(saved with { FirstBaselineSummary = "later", FloatingHudPosition = new(300, 450) });
        if (OperatingSystem.IsWindows()) Assert.Contains("-145", File.ReadAllText(original));
        var (loaded, diagnostic) = Open().Load();
        Assert.Null(diagnostic);
        Assert.Equal("首次读取", loaded.FirstBaselineSummary);
        Assert.Equal("65", loaded.BaselineOverrides[field]);
        Assert.Equal(new FloatingHudPosition(300, 450), loaded.FloatingHudPosition);
        Assert.Empty(root.GetFiles("*.tmp"));
    }

    [Fact]
    public void RestartLocksActualWritesAndOnlyExplicitVerificationClearsOneKey()
    {
        var clock = new FakeTimeProvider();
        using var client = new MockHubClient(clock);
        var sim = client.Simulation;
        var clean = sim.Pull();
        var rate = new Write("mouse", new SetPollingRate(8000));
        var brightness = new Write("monitor", new SetVcp(0x10, 60));
        sim.FailNextReadback("mouse", CapabilityId.PollingRate);
        sim.FailNextReadback("monitor", CapabilityId.DisplayDdc, 0x10);
        Assert.Equal(Outcome.ReadbackMismatch, sim.Execute(rate).Outcome);
        Assert.Equal(Outcome.ReadbackMismatch, sim.Execute(brightness).Outcome);
        var faults = new PersistedState().CaptureLocks(sim.Pull());
        Open().Save(faults.CaptureLocks(clean));
        Open().Save(new() { FloatingHudPosition = new(12, 34) }); // stale UI writer

        var (state, diagnostic) = Open().Load();
        Assert.Null(diagnostic);
        Assert.Equal(new CapabilityLock("mouse", CapabilityId.PollingRate), Assert.Single(state.DegradedCapabilities));
        Assert.Equal(new VcpLock("monitor", 0x10), Assert.Single(state.DegradedVcps));
        var restored = state.ApplyLocks(clean);
        using var restarted = new HubEngine(restored, clean.Devices, clock);
        var slot = restored.Devices["mouse"].Capabilities[CapabilityId.PollingRate];
        Assert.Equal(Health.Degraded, slot.Health);
        Assert.Equal(Access.Read, slot.Access);
        var vcp = restored.Devices["monitor"].Find<DisplayDdc>()!.Items[0x10];
        Assert.Equal(Health.Degraded, vcp.Health);
        Assert.Equal(Access.Read, vcp.Access);
        Assert.Equal(Outcome.Locked, restarted.Execute(rate).Outcome);
        Assert.Equal(Outcome.Locked, restarted.Execute(brightness).Outcome);
        Assert.Equal(Outcome.Applied, restarted.Execute(new Write("monitor", new SetVcp(0x12, 42))).Outcome);

        Open().ResetAfterVerification(new VcpLock("monitor", 0x10));
        var verified = Open().Load().State;
        Assert.Empty(verified.DegradedVcps);
        Assert.Single(verified.DegradedCapabilities);
        Open().ResetAfterVerification(new CapabilityLock("mouse", CapabilityId.PollingRate));
        Assert.Empty(Open().Load().State.DegradedCapabilities);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"Version":1,"DegradedCapabilities":[],"DegradedVcps":null}""")]
    [InlineData("""{"Version":1,"DegradedCapabilities":[],"DegradedVcps":[{"DeviceId":"screen"}]}""")]
    [InlineData("""{"Version":1,"DegradedCapabilities":[],"DegradedVcps":[],"DegradedVcps":[]}""")]
    [InlineData("""{"Version":1,"DegradedCapabilities":[{"DeviceId":"x","Capability":"unknown"}],"DegradedVcps":[]}""")]
    public void CorruptJsonReturnsDiagnosticAndCannotEnableWrites(string json)
    {
        File.WriteAllText(FilePath, json);
        var (state, diagnostic) = Open().Load();
        Assert.NotNull(diagnostic);
        Assert.Empty(state.DegradedCapabilities);
        Assert.Empty(state.DegradedVcps);
        Assert.True(state.RequiresVerification);
        using var client = new MockHubClient(new FakeTimeProvider());
        var snapshot = state.ApplyLocks(client.Simulation.Pull());
        Assert.All(snapshot.Devices.Values.SelectMany(d => d.Capabilities.Values), slot => Assert.Equal(Access.Read, slot.Access));
        Assert.All(snapshot.Devices["monitor"].Find<DisplayDdc>()!.Items.Values, item => Assert.Equal(Access.Read, item.Access));
        Assert.Throws<InvalidDataException>(() => Open().Save(state));
        Assert.Equal(json, File.ReadAllText(FilePath));
    }

    [Fact]
    public void FailedReplacementLeavesOriginalJsonAndNoTemporaryFiles()
    {
        if (!OperatingSystem.IsWindows()) return;
        Open().Save(new() { FloatingHudPosition = new(10, 20) });
        using (File.Open(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var error = Record.Exception(() => Open().Save(new() { FloatingHudPosition = new(99, 99) }));
            Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
        }
        Assert.Equal(new FloatingHudPosition(10, 20), Open().Load().State.FloatingHudPosition);
        Assert.Empty(root.GetFiles("*.tmp"));
    }

    [Fact]
    public void RejectsAmbiguousAndEscapingPaths()
    {
        Assert.Throws<ArgumentException>(() => new StatePersistence("relative"));
        Assert.Throws<ArgumentException>(() => new StatePersistence(Path.Combine(root.FullName, "..", "other")));
        Assert.Throws<ArgumentException>(() => new StatePersistence(Path.Combine(root.FullName, "x:stream")));
        Assert.Throws<ArgumentException>(() => new StatePersistence(@"\\?\C:\state"));
        Assert.Throws<ArgumentException>(() => new StatePersistence(@"\\server\share\state"));
        Assert.Throws<ArgumentException>(() => new StatePersistence(@"/\server\share\state"));
    }

    [Fact]
    public void LinkInsertedAtAncestorAfterConstructionCannotRedirectReadOrWrite()
    {
        var target = root.CreateSubdirectory("actual");
        var link = Path.Combine(root.FullName, "redirect");
        var store = new StatePersistence(Path.Combine(link, "child"));
        if (OperatingSystem.IsWindows())
        {
            // Directory junctions need neither Developer Mode nor elevation.
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
            {
                UseShellExecute = false, CreateNoWindow = true,
                ArgumentList = { "-NoProfile", "-NonInteractive", "-Command",
                    "New-Item -ItemType Junction -Path $env:STATE_LINK -Target $env:STATE_TARGET -ErrorAction Stop | Out-Null" },
                Environment = { ["STATE_LINK"] = link, ["STATE_TARGET"] = target.FullName }
            };
            using var process = Process.Start(start)!;
            Assert.True(process.WaitForExit(15000));
            Assert.Equal(0, process.ExitCode);
        }
        else Directory.CreateSymbolicLink(link, target.FullName);
        try
        {
            Assert.NotNull(store.Load().Diagnostic);
            Assert.Throws<UnauthorizedAccessException>(() => store.Save(new()));
            Assert.Empty(target.GetFileSystemInfos());
        }
        finally { Directory.Delete(link); }
    }

    [Theory]
    [InlineData(-2100, -500, -1920, -100)]
    [InlineData(1500, 1000, -320, 700)]
    [InlineData(-500, 50, -500, 50)]
    public void ClampsToSecondaryWorkArea(int x, int y, int expectedX, int expectedY)
    {
        Assert.Equal(new FloatingHudPosition(expectedX, expectedY),
            FloatingHudPosition.ClampToWorkArea(x, y, 320, 200, new(-1920, -100, 0, 900)));
    }

    [Fact]
    public void DisconnectedMonitorAndOversizeHudRemainReachable()
    {
        Assert.Equal(new FloatingHudPosition(0, 20),
            FloatingHudPosition.ClampToWorkArea(-1500, 600, 800, 700, new(0, 20, 600, 410)));
    }

    [Theory]
    [InlineData(0, 0, 1920, 1080, "Exclusive", false, true)]
    [InlineData(-1, -1, 1921, 1081, "Borderless", false, true)]
    [InlineData(-8, -8, 1928, 1048, "Maximized", false, false)]
    [InlineData(0, 0, 1920, 1080, "Progman", false, false)]
    [InlineData(0, 0, 1920, 1080, "WorkerW", false, false)]
    [InlineData(0, 0, 1920, 1080, "WinUI", true, false)]
    [InlineData(1920, 0, 3840, 1080, "OtherMonitor", false, false)]
    public void FullscreenUsesMonitorBoundsAndExcludesShellAndOwnWindows(
        int l, int t, int r, int b, string name, bool ownWindow, bool expected)
    {
        Assert.Equal(expected, HudGeometry.IsFullscreenCoverage(new(l, t, r, b), new(0, 0, 1920, 1080), name, ownWindow));
    }
}
