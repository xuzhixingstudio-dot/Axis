using System.Diagnostics;
using System.Text.Json;
using UniHub.Adapter.OpenRgbBridge;
using UniHub.Adapter.WebOsTv;

namespace UniHub.Adapter.Peripherals.Tests;

// Offline replay only. No HID handles, real process termination or local user settings.
public sealed class Msi761LiveTests
{
    private static JsonElement Capture() => JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(
        Path.Combine(AppContext.BaseDirectory, "UniHub.Adapter.OpenRgbBridge", "fixtures", "msi-761-live-write.json")));

    private sealed class Feature : IMsiFeature
    {
        public byte[] Data = Convert.FromHexString(Capture().GetProperty("baselineHex").GetString()!);
        public bool SharingViolation { get; set; }
        public bool Denied, Ignore;
        public int Writes;
        public bool AcquireWriter() => !SharingViolation && !Denied;
        public byte[] Read() => [.. Data];
        public void Send(byte[] snapshot)
        {
            Assert.True(AcquireWriter());
            Assert.True(snapshot.AsSpan(289).IndexOfAnyExcept((byte)0) < 0);
            Writes++;
            if (!Ignore) Data = [.. snapshot];
        }
        public void Dispose() { }
    }

    [Fact]
    public void IndependentLiveReportsMatchPatchAndBaselineByteForByte()
    {
        var feature = new Feature();
        var original = feature.Read();
        using var driver = new MsiMysticLight761Driver(() => feature);
        Assert.True(driver.Pull());
        var steps = Capture().GetProperty("steps");
        Assert.Equal(4, steps.GetArrayLength());
        foreach (var step in steps.EnumerateArray())
        {
            var action = step.GetProperty("action").GetString();
            var outcome = action switch
            {
                "static" => driver.SetColor(0x10B981),
                "breathing" => driver.SetMode(MsiMode.Breathing, 0x10B981),
                "blackout" => driver.Blackout(),
                "restore" => driver.Restore(),
                _ => throw new InvalidDataException()
            };
            Assert.Equal(Outcome.Applied, outcome);
            var report = Convert.FromHexString(step.GetProperty("reportHex").GetString()!);
            Assert.Equal(report, feature.Data);
            Assert.Equal(761, report.Length);
            Assert.Equal(9, driver.Current.Count);
            Assert.All(driver.Current, row =>
            {
                Assert.Equal(action == "breathing" ? MsiMode.Breathing : MsiMode.Static, row.Mode);
                Assert.Equal(action is "static" or "breathing" ? 0x10B981u : 0u, row.Rgb);
            });
        }
        Assert.Equal(3, feature.Writes);
        Assert.Equal(original, feature.Data);
    }

    [Fact]
    public void TakeoverRequiresConfirmationAndRebaselinesWithoutWriting()
    {
        var first = new Feature { SharingViolation = true };
        var next = new Feature();
        next.Data[2] = 19;
        int stops = 0;
        using var driver = new MsiMysticLight761Driver(() => stops == 0 ? first : next, () => ++stops == 1);
        Assert.False(driver.TakeOver(true));
        Assert.True(driver.Pull());
        Assert.True(driver.CanTakeOver);
        Assert.False(driver.TakeOver(false));
        Assert.Equal(0, stops);
        Assert.True(driver.TakeOver(true));
        Assert.False(driver.CanTakeOver);
        Assert.Equal(Access.ReadWrite, driver.Access);
        Assert.Equal(1, stops);
        Assert.Equal(0, first.Writes + next.Writes);
        Assert.Equal(Outcome.Applied, driver.Blackout());
        Assert.Equal(Outcome.Applied, driver.Restore());
        Assert.Equal(19, next.Data[2]);
    }

    [Fact]
    public void OtherWritersDoNotEnableLedKeeperTakeover()
    {
        var device = new Feature { SharingViolation = true };
        using var driver = new MsiMysticLight761Driver(() => device,
            () => throw new Xunit.Sdk.XunitException("Unexpected stop"), () => false);
        Assert.True(driver.Pull());
        Assert.False(driver.CanTakeOver);
        Assert.False(driver.TakeOver(true));
        Assert.DoesNotContain("LEDKeeper2", driver.Notice);
        Assert.Equal(Access.Read, driver.Access);
    }

    [Theory]
    [InlineData("cleared")]
    [InlineData("denied")]
    [InlineData("maintenance")]
    [InlineData("released")]
    public void NoTerminationForStaleOrNonSharingConflict(string state)
    {
        var device = new Feature { SharingViolation = true };
        using var driver = new MsiMysticLight761Driver(() => device, () => throw new Xunit.Sdk.XunitException("Unexpected stop"));
        Assert.True(driver.Pull());
        if (state == "released") driver.Release();
        if (state == "maintenance") driver.SetMaintenance(true);
        device.SharingViolation = false;
        device.Denied = state == "denied";
        Assert.Equal(state == "cleared", driver.TakeOver(true));
        Assert.Equal(0, device.Writes);
    }

    [Fact]
    public async Task FailedTakeoverStaysReadOnlyAndDoesNotHideSdkInstructions()
    {
        var device = new Feature { SharingViolation = true };
        using var lights = new MsiLighting(new(() => device, () => throw new UnauthorizedAccessException()),
            _ => throw new IOException());
        Assert.True(await lights.PullAsync());
        Assert.True(lights.CanTakeOverBoard);
        Assert.False(lights.TakeOverBoard(true));
        Assert.Contains("LEDKeeper2", lights.BoardNotice);
        Assert.Contains("127.0.0.1:6742", lights.MemoryNotice);
        Assert.Equal(Access.Read, lights.BoardAccess);
        Assert.Equal(0, device.Writes);
    }

    [Fact]
    public void StaleResponseStopsAfterOneSendAndReportsBothValues()
    {
        var device = new Feature { Ignore = true };
        using var driver = new MsiMysticLight761Driver(() => device);
        Assert.True(driver.Pull());
        Assert.Equal(Outcome.ReadbackMismatch, driver.SetMode(MsiMode.Breathing, 0x10B981));
        Assert.Contains("目标 0x04，实际 0x02", driver.Notice);
        Assert.False(driver.TakeOver(true));
        Assert.Equal(Outcome.Locked, driver.Restore());
        Assert.Equal(1, device.Writes);
    }
}

public sealed class WebOsConfigStoreTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("unihub-tv-");
    public void Dispose() => root.Delete(recursive: true);

    [Fact]
    public void PrivateEndpointKeyAndPinRoundTripAndReplacementIsAtomic()
    {
        var store = new WebOsConfigStore(root.FullName);
        var path = Path.Combine(root.FullName, "tv.json");
        Assert.Null(store.Read());
        store.Save(new Settings("172.31.0.4", 3443, "test-key", new string('A', 64)));
        var loaded = store.Read()!;
        Assert.Equal("wss://172.31.0.4:3443/", loaded.Endpoint.AbsoluteUri);
        Assert.Equal("test-key", loaded.Key);
        Assert.Equal(new string('A', 64), Convert.ToHexString(loaded.Pin!));
        using var old = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        store.Save(new Settings("10.0.0.3"));
        using var previous = JsonDocument.Parse(old);
        Assert.Equal("test-key", previous.RootElement.GetProperty("clientKey").GetString());
        Assert.Equal("wss://10.0.0.3:3001/", store.Read()!.Endpoint.AbsoluteUri);
        Assert.Null(store.Read()!.Key);
        Assert.Single(root.GetFiles());
    }

    [Theory]
    [InlineData("8.8.8.8", 3001)]
    [InlineData("127.0.0.1", 3001)]
    [InlineData("10.1", 3001)]
    [InlineData("172.32.0.1", 3001)]
    [InlineData("10.0.0.1", 65536)]
    [InlineData("10.0.0.1", 0)]
    public void InvalidEndpointsRejectedFromDiskAndAtEntry(string ip, int port)
    {
        var store = new WebOsConfigStore(root.FullName);
        File.WriteAllText(Path.Combine(root.FullName, "tv.json"), JsonSerializer.Serialize(new { ip, port }));
        Assert.ThrowsAny<ArgumentException>(() => store.Read());
        Assert.ThrowsAny<ArgumentException>(() => new Settings(ip, port));
    }

    [Fact]
    public void LegacyAndSsapKeysAreSupportedButConflictingKeysAreRejected()
    {
        var path = Path.Combine(root.FullName, "tv.json");
        var store = new WebOsConfigStore(root.FullName);
        File.WriteAllText(path, """{"ip":"192.168.1.9","client-key":"example"}""");
        Assert.Equal("example", store.Read()!.Key);
        File.WriteAllText(path, """{"ip":"192.168.1.9","clientKey":"a","client-key":"b"}""");
        Assert.Throws<InvalidDataException>(() => store.Read());
        File.WriteAllText(path, """{"ip":"192.168.1.9","ip":"10.0.0.2"}""");
        Assert.Throws<JsonException>(() => store.Read());
    }

    [Fact]
    public void RedirectedAncestorIsRejectedOnBothReadAndWrite()
    {
        string link = Path.Combine(root.FullName, "link");
        var store = new WebOsConfigStore(Path.Combine(link, "nested"));
        var destination = root.CreateSubdirectory("actual");
        if (OperatingSystem.IsWindows())
        {
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
            {
                UseShellExecute = false, CreateNoWindow = true,
                ArgumentList = { "-NoProfile", "-NonInteractive", "-Command",
                    "New-Item -ItemType Junction -Path $env:TV_LINK -Target $env:TV_TARGET -ErrorAction Stop | Out-Null" },
                Environment = { ["TV_LINK"] = link, ["TV_TARGET"] = destination.FullName }
            };
            using var process = Process.Start(start)!;
            Assert.True(process.WaitForExit(15000));
            Assert.Equal(0, process.ExitCode);
        }
        else Directory.CreateSymbolicLink(link, destination.FullName);
        try
        {
            Assert.Throws<UnauthorizedAccessException>(() => store.Read());
            Assert.Throws<UnauthorizedAccessException>(() => store.Save(new Settings("10.0.0.1")));
            Assert.Empty(destination.GetFileSystemInfos());
        }
        finally { Directory.Delete(link); }
    }
}
