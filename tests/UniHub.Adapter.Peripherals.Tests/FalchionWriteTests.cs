using System.Diagnostics;
using System.Text.Json;
using UniHub.Adapter.MagneticKeyboard;
using UniHub.Adapter.PointerHid;
using Driver = UniHub.Adapter.MagneticKeyboard.Driver;
using Q = UniHub.Adapter.MagneticKeyboard.FalchionQuery;

namespace UniHub.Adapter.Peripherals.Tests;

public sealed class FalchionWriteTests
{
    private readonly Dictionary<Q, byte[]> values = [];

    public FalchionWriteTests()
    {
        using var sample = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            "UniHub.Adapter.MagneticKeyboard", "fixtures", "falchion-75he-live.json")));
        foreach (var run in sample.RootElement.GetProperty("runs").EnumerateArray())
        foreach (var row in run.GetProperty("reports").EnumerateArray())
            if (row.GetProperty("response").GetString() is string hex && !row.TryGetProperty("error", out _))
                values.Add(Enum.Parse<Q>(row.GetProperty("query").GetString()!), Convert.FromHexString(hex));
    }

    private static byte[] Frame(string prefix) => Convert.FromHexString(prefix.PadRight(130, '0'));

    [Fact]
    public void OfflineCommandsRequireEchoAndMatchingIndependentRead()
    {
        (FalchionWrite Write, string Set, string Get)[] cases = [
            (FalchionWrite.Actuation(2.79m), "00515000001701", "00250500001701"),
            (FalchionWrite.DeadZone(.13m, .21m), "0051580000150D", "00250A0000150D"),
            (FalchionWrite.RapidTrigger(true), "00515C000001", "002500000001"),
            (FalchionWrite.DisableSpeedTap(), "005157000000", "002501000000"),
            (FalchionWrite.Profile(6), "005100000000", "001200000047000100060006"),
            (FalchionWrite.Profile(2), "005100000002", "001200000047000100060002"),
            (FalchionWrite.Static(new(95, 0xA9C9FF, 30, false)), "00512C00001E5F00FFFFA9C9FF", "00250E00001E5F00FFFFA9C9FF"),
            (FalchionWrite.Static(new(100, 0x112233, 30, false)), "00512C00001E6400FFFF112233", "00250E00001E6400FFFF112233")
        ];
        foreach (var (write, set, get) in cases)
        {
            var ack = Frame(set);
            var reply = Frame(get);
            Assert.Equal(ack, write.Request);
            Assert.True(write.Verified(ack, reply));
            Assert.False(write.Verified(null, reply));
            Assert.False(write.Verified(ack, ack));
            Assert.False(write.Verified(ack, reply[..64]));
            reply[write.Query == Q.Profile ? 11 : 5] ^= 1;
            Assert.False(write.Verified(ack, reply));
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => FalchionWrite.Actuation(1.421m));
        Assert.Throws<ArgumentOutOfRangeException>(() => FalchionWrite.DeadZone(.51m, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => FalchionWrite.Profile(7));
        Assert.Throws<ArgumentOutOfRangeException>(() => FalchionWrite.Static(new(101, 0, 30, false)));
    }

    private byte[] Reply(byte[] request) =>
        values.Single(x => FalchionCodec.Get(x.Key).SequenceEqual(request)).Value.ToArray();

    [Fact]
    public void ReferenceBrightnessMismatchStopsThenExplicitRetryAndRestoration()
    {
        int writes = 0;
        var session = new FalchionSession(request =>
        {
            if (request[1] != 0x51) return Reply(request);
            writes++;
            Assert.Equal(Frame(writes < 3 ? "00512C00001E5F00FFFFA9C9FF" : "00512C00001E6400FFFFA9C9FF"), request);
            if (writes > 1) values[Q.StaticEffect][6] = request[6];
            return request.ToArray();
        });
        var baseline = session.Pull();
        var failed = session.Brightness(baseline, 95, true);
        Assert.Equal(Outcome.ReadbackMismatch, failed.Outcome);
        Assert.Contains("目标 95，实际 100", failed.Warning);
        Assert.Equal(1, writes);
        Assert.Equal(Outcome.Applied, session.Brightness(session.Pull(), 95, true).Outcome);
        Assert.Equal(Outcome.Locked, session.Brightness(baseline, 100, true).Outcome);
        Assert.Equal(Outcome.Applied, session.Brightness(session.Pull(), 100, true).Outcome);
        Assert.Equal(3, writes);
        Assert.Equal(baseline.Static, session.Pull().Static);
    }

    [Theory]
    [InlineData("timeout")]
    [InlineData("echo")]
    [InlineData("color")]
    [InlineData("slot")]
    public void ChangedContextOrBadEchoCannotSucceedEvenWithCorrectBrightness(string problem)
    {
        int writes = 0;
        var session = new FalchionSession(request =>
        {
            if (request[1] != 0x51) return Reply(request);
            writes++;
            values[Q.StaticEffect][6] = request[6];
            if (problem == "timeout") throw new OperationCanceledException();
            if (problem == "slot") values[Q.Profile][11]--;
            if (problem == "color") values[Q.StaticEffect][10]++;
            var ack = request.ToArray();
            if (problem == "echo") ack[6]++;
            return ack;
        });
        var result = session.Brightness(session.Pull(), 95, true);
        Assert.Equal(Outcome.ReadbackMismatch, result.Outcome);
        Assert.Equal(95, result.Actual);
        Assert.Equal(1, writes);
    }

    [Fact]
    public void RefusesStaleOrUnsupportedBaselinesAndReleasesWithoutOpeningHardware()
    {
        var session = new FalchionSession(Reply);
        var baseline = session.Pull();
        Assert.Equal(Outcome.ConfirmationRequired, session.Brightness(baseline, 95, false).Outcome);
        Assert.Equal(Outcome.Invalid, session.Brightness(baseline, -1, true).Outcome);
        Assert.Equal(Outcome.Applied, session.Brightness(baseline, 100, true).Outcome);
        foreach (var (key, offset) in new[] { (Q.Profile, 10), (Q.DynamicLighting, 5), (Q.SoftwareMode, 5),
            (Q.Connection, 5), (Q.StaticAnalog, 5), (Q.StaticEffect, 10), (Q.StaticEffect, 64) })
        {
            values[key][offset] ^= 1;
            Assert.Equal(Outcome.Locked, session.Brightness(baseline, 95, true).Outcome);
            values[key][offset] ^= 1;
        }
        var hid = new HidDescriptor(0x0B05, 0x1C7D, 1, 0xFF00, 1);
        var driver = new Driver(hid);
        Assert.Equal(Access.Read, driver.Access);
        Assert.Equal(Access.Read, new Driver(hid with { Interface = 0 }).StaticBrightnessAccess);
        Assert.Equal(Access.Read, new Driver(hid, true).StaticBrightnessAccess);
        driver.Release();
        Assert.Null(driver.ReadLive());
        Assert.Equal(Outcome.Locked, driver.SetStaticBrightness(baseline, 95, true).Outcome);
        driver.Reconnect();
        Assert.Equal(Access.ReadWrite, driver.StaticBrightnessAccess);
    }

    [Fact]
    public void PreviewAcceptsHundredthsAndInactiveZeroWithoutRelaxingWriteRules()
    {
        var t = new Travel(1.42m, .01m, .07m, .13m, .23m);
        Assert.False(t.Valid);
        Assert.True(t.ValidForDisplay(true));
        var off = t with { Press = 0, Release = 0 };
        Assert.True(off.ValidForDisplay(false));
        Assert.False(off.ValidForDisplay(true));
        Assert.False((t with { Actuation = 1.421m }).ValidForDisplay(true));
        Assert.False((t with { TopDeadZone = 1.42m }).ValidForDisplay(false));
        Assert.False((t with { BottomDeadZone = 3m }).ValidForDisplay(false));
    }

    [Fact]
    public async Task WebHidComparesMatchingSettingsAndDiscardsNoiseAndBulkData()
    {
        const string keyboard = "0B05:1C7D", mouse = "1532:00E6";
        List<object> rows = [];
        void Add(string device, string phase, string dir, byte[] frame) =>
            rows.Add(new { device, phase, dir, hex = Convert.ToHexString(frame), serial = "private" });
        Add(keyboard, "before", "in", values[Q.StaticEffect]);
        Add(keyboard, "before", "in", values[Q.FnMode]);
        Add(mouse, "before", "out", RazerHidCodec.SetPollRate2(1000));
        var dpi = UniHub.Adapter.PointerHid.Codec.EncodeDpi(new DpiTable(0, [new(800, 800)]));
        dpi[1] = 2;
        dpi[6] = 80;
        dpi[8] = 0x86;
        dpi[12] = 1;
        dpi[89] = UniHub.Adapter.PointerHid.Codec.Xor(dpi);
        Add(mouse, "before", "in", dpi);
        Add(mouse, "after", "out", UniHub.Adapter.PointerHid.Codec.EncodeDpi(new DpiTable(0, [new(801, 800)])));
        Add(keyboard, "after", "out", Frame("00512C00001E5F00FFFFA9C9FF"));
        Add(keyboard, "after", "in", values[Q.FnMode]);
        Add(keyboard, "after", "out", Frame("00515000008E"));
        Add(keyboard, "after", "out", Frame("0051FF0000AB"));
        Add(keyboard, "after", "out", new byte[512]);
        Add(keyboard, "after", "in", Frame("007100000042"));
        Add(mouse, "after", "out", RazerHidQuery.Encode(Query.GetBatteryLevel, 31));
        Add(mouse, "after", "out", RazerHidCodec.SetPollRate2(8000));
        var bad = RazerHidCodec.SetPollRate2(4000);
        bad[89] ^= 1;
        Add(mouse, "after", "out", bad);
        for (int i = 0; i < 40; i++) Add(keyboard, "after", "out", Frame("00515800001414"));

        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "UniHub.sln"))) root = root.Parent;
        Assert.NotNull(root);
        var file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, JsonSerializer.Serialize(rows));
            using var child = Process.Start(new ProcessStartInfo("pwsh")
            {
                ArgumentList = { "-NoProfile", "-NonInteractive", "-File", Path.Combine(root.FullName, "scripts", "parse-webhid-log.ps1"), file },
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            })!;
            var output = child.StandardOutput.ReadToEndAsync();
            var errors = child.StandardError.ReadToEndAsync();
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
            Assert.True(child.ExitCode == 0, await errors);
            Assert.DoesNotContain("private", await output);
            using var doc = JsonDocument.Parse(await output);
            var changes = doc.RootElement.GetProperty("changes").EnumerateArray().ToArray();
            Assert.Equal(4, changes.Length);
            JsonElement Change(string cmd) => changes.Single(x => x.GetProperty("command").GetString() == cmd);
            void Diff(string cmd, int offset, string from, string to)
            {
                var diff = Assert.Single(Change(cmd).GetProperty("diff").EnumerateArray());
                Assert.Equal(offset, diff.GetProperty("offset").GetInt32());
                Assert.Equal(from, diff.GetProperty("before").GetString());
                Assert.Equal(to, diff.GetProperty("after").GetString());
            }
            Diff("512C", 6, "64", "5F");
            Diff("0040", 10, "08", "01");
            Diff("0406", 14, "20", "21");
            Assert.False(Change("5150").GetProperty("hasBaseline").GetBoolean());
            Assert.Empty(Change("5150").GetProperty("diff").EnumerateArray());
        }
        finally { File.Delete(file); }
    }
}
