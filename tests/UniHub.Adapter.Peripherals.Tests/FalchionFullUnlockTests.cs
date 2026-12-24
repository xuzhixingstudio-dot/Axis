using System.Text.Json;
using UniHub.Adapter.MagneticKeyboard;
using C = UniHub.Adapter.MagneticKeyboard.FalchionControl;
using Q = UniHub.Adapter.MagneticKeyboard.FalchionQuery;

namespace UniHub.Adapter.Peripherals.Tests;

public sealed class FalchionFullUnlockTests
{
    private readonly Dictionary<Q, byte[]> reports = [];
    private readonly Dictionary<string, JsonElement> runs;

    private static JsonElement Fixture(string name) => JsonSerializer.Deserialize<JsonElement>(
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "UniHub.Adapter.MagneticKeyboard", "fixtures", name)));

    public FalchionFullUnlockTests()
    {
        foreach (var run in Fixture("falchion-75he-live.json").GetProperty("runs").EnumerateArray())
        foreach (var row in run.GetProperty("reports").EnumerateArray())
            if (row.GetProperty("response").GetString() is string hex && !row.TryGetProperty("error", out _))
                reports.Add(Enum.Parse<Q>(row.GetProperty("query").GetString()!), Convert.FromHexString(hex));
        runs = Fixture("falchion-live-write-roundtrip.json").GetProperty("runs").EnumerateArray()
            .ToDictionary(run => run.GetProperty("test").GetString()!);
    }

    private byte[] Get(byte[] request) => reports.Single(pair =>
        FalchionCodec.Get(pair.Key).SequenceEqual(request)).Value.ToArray();

    private static byte[] Frame(JsonElement run, string field)
    {
        var bytes = Convert.FromHexString(run.GetProperty(field).GetString()!);
        Assert.Equal(65, bytes.Length);
        return bytes;
    }

    [Theory]
    [InlineData("Color", "Color", 0x10B981, 0xA9C9FF)]
    [InlineData("Blackout", "Brightness", 0, 100)]
    [InlineData("Actuation", "Actuation", 145, 140)]
    [InlineData("Sensitivity", "RapidSensitivity", 25, 20)]
    [InlineData("FnMode", "FnMode", 0, 1)]
    public void ReferenceFramesRequireIndependentReadAndExplicitRetry(string name, string setting, int target, int initial)
    {
        var control = Enum.Parse<C>(setting);
        var run = runs[name];
        var query = Enum.Parse<Q>(run.GetProperty("query").GetString()!);
        Assert.Equal(FalchionCodec.Get(query), Frame(run, "get"));
        Assert.Equal(reports[query], Frame(run, "baseline"));
        int writes = 0, gets = 0;
        var session = new FalchionSession(request =>
        {
            if (request[1] != 0x51)
            {
                if (request.SequenceEqual(FalchionCodec.Get(query))) gets++;
                return Get(request);
            }
            writes++;
            Assert.Equal(Frame(run, writes == 3 ? "restore" : "set"), request);
            // First attempt is an echo without a state change. Never retry it automatically.
            if (writes > 1) reports[query] = Frame(run, writes == 3 ? "restored" : "readback");
            return Frame(run, writes == 3 ? "restoreAck" : "ack");
        });

        var baseline = FalchionCodec.Decode(reports);
        Assert.Equal(Outcome.ConfirmationRequired, session.Change(baseline, control, target, false).Outcome);
        Assert.Equal((0, 0), (writes, gets));
        var failed = session.Change(baseline, control, target, true);
        Assert.Equal(Outcome.ReadbackMismatch, failed.Outcome);
        Assert.Contains($"目标 {target}，实际 {initial}", failed.Warning);
        Assert.Equal((1, 2), (writes, gets));
        Assert.Equal(Outcome.Applied, session.Change(session.Pull(), control, target, true).Outcome);
        Assert.Equal(Outcome.Locked, session.Change(baseline, control, initial, true).Outcome);
        Assert.Equal(Outcome.Applied, session.Change(session.Pull(), control, initial, true).Outcome);
        Assert.Equal(3, writes);
        Assert.Equal(Frame(run, "baseline"), reports[query]);
    }

    [Theory]
    [InlineData("DeadZone")]
    [InlineData("RapidTrigger")]
    public void FailedReferenceExperimentsStayReadOnly(string name)
    {
        var run = runs[name];
        var write = name == "DeadZone" ? FalchionWrite.DeadZone(.25m, .25m) : FalchionWrite.RapidTrigger(false);
        Assert.Equal(write.Request, Frame(run, "set"));
        Assert.False(write.Verified(Frame(run, "ack"), Frame(run, "readback")));
        Assert.Equal(Frame(run, "baseline"), Frame(run, "restored"));
        var session = new FalchionSession(_ => throw new InvalidOperationException("unexpected IO"));
        foreach (var q in new[] { write.Query, Q.Profile, Q.SpeedTap })
            Assert.Equal(Outcome.Invalid, session.Apply(FalchionCodec.Decode(reports), q, 1, true).Outcome);
    }

    [Theory]
    [InlineData("timeout")]
    [InlineData("echo")]
    [InlineData("slot")]
    [InlineData("independent")]
    [InlineData("release")]
    [InlineData("keyCount")]
    [InlineData("enabled")]
    [InlineData("reserved")]
    public void RapidMismatchStopsEvenWhenPressMatches(string fault)
    {
        int writes = 0;
        var session = new FalchionSession(request =>
        {
            if (request[1] != 0x51) return Get(request);
            writes++;
            var reply = reports[Q.RapidSettings] = Frame(runs["Sensitivity"], "readback");
            switch (fault)
            {
                case "timeout": throw new OperationCanceledException();
                case "echo": return null;
                case "slot": reports[Q.Profile][11]--; break;
                case "independent": reply[3] = 1; break;
                case "release": reply[10]++; break;
                case "keyCount": reply[6]++; break;
                case "enabled": reply[13]++; break;
                case "reserved": reply[64]++; break;
            }
            return request.ToArray();
        });
        var result = session.Change(session.Pull(), C.RapidSensitivity, 25, true);
        Assert.Equal(Outcome.ReadbackMismatch, result.Outcome);
        Assert.Equal(25, result.Actual);
        Assert.Equal(1, writes);
    }

    [Fact]
    public void RejectStaleContextBeforeAnySet()
    {
        var session = new FalchionSession(Get);
        var baseline = session.Pull();
        foreach (var (control, query, offset, target) in new[]
        {
            (C.Color, Q.StaticEffect, 6, 0), (C.Color, Q.DynamicLighting, 5, 0),
            (C.Actuation, Q.Actuation, 5, 145), (C.Actuation, Q.DeadZone, 6, 145),
            (C.FnMode, Q.SoftwareMode, 5, 0), (C.FnMode, Q.Connection, 5, 0),
            (C.RapidSensitivity, Q.RapidTrigger, 5, 25), (C.RapidSensitivity, Q.RapidSettings, 5, 25),
            (C.RapidSensitivity, Q.RapidSettings, 12, 25), (C.RapidSensitivity, Q.RapidSettings, 9, 25)
        })
        {
            reports[query][offset] ^= 1;
            Assert.Equal(Outcome.Locked, session.Change(baseline, control, target, true).Outcome);
            reports[query][offset] ^= 1;
        }
        var custom = baseline with { GlobalRapid = baseline.GlobalRapid with { KeyCount = 2, KeyPages = 1 } };
        Assert.False(Driver.SupportsRapidSensitivity(custom));
        Assert.Equal(Outcome.Locked, session.Change(custom, C.RapidSensitivity, 25, true).Outcome);
    }

    [Fact]
    public void ValidateHundredthsRgbAndTravelAgainstBothDeadZones()
    {
        var baseline = FalchionCodec.Decode(reports);
        var noZones = baseline with { TopDeadZoneMm = 0, BottomDeadZoneMm = 0 };
        foreach (var (control, min, max) in new[]
        {
            (C.Color, 0, 0xFFFFFF), (C.Brightness, 0, 100), (C.Actuation, 10, 350), (C.RapidSensitivity, 1, 250)
        })
        {
            Assert.Null(FalchionSession.Preflight(noZones, control, min, true));
            Assert.Null(FalchionSession.Preflight(noZones, control, max, true));
            Assert.Equal(Outcome.Invalid, FalchionSession.Preflight(noZones, control, min - 1, true)?.Outcome);
            Assert.Equal(Outcome.Invalid, FalchionSession.Preflight(noZones, control, max + 1, true)?.Outcome);
        }
        Assert.Equal(Outcome.Invalid, FalchionSession.Preflight(baseline, C.Actuation, 20, true)?.Outcome);
        Assert.Equal(Outcome.Invalid, FalchionSession.Preflight(baseline, C.Actuation, 331, true)?.Outcome);
        Assert.Equal("5E01", Convert.ToHexString(FalchionWrite.Actuation(3.50m).Request[5..7]));
        Assert.Equal("0032", Convert.ToHexString(FalchionWrite.DeadZone(.50m, 0).Request[5..7]));
        Assert.Throws<ArgumentOutOfRangeException>(() => FalchionWrite.DeadZone(0, -.01m));
        Assert.Throws<ArgumentOutOfRangeException>(() => FalchionWrite.DeadZone(.01m, .51m));
        Assert.Throws<ArgumentOutOfRangeException>(() => FalchionWrite.RapidSensitivity(.015m));
        Assert.Throws<ArgumentOutOfRangeException>(() => FalchionWrite.Static(baseline.Static! with { Color = 0x1000000 }));
    }

    [Fact]
    public void HardwareNeverSendsPollingCommandsEvenWhenConfirmed()
    {
        var session = new FalchionSession(_ => throw new InvalidOperationException("unexpected IO"), hardware: true);
        foreach (var hz in new[] { 1000, 4000, 8000 })
            Assert.Equal(Outcome.Locked, session.Apply(FalchionCodec.Decode(reports), Q.PollingIndex, hz, true).Outcome);
    }

    [Fact]
    public void ReleaseLocksEveryEntryPointUntilReconnect()
    {
        var baseline = FalchionCodec.Decode(reports);
        var hid = new HidDescriptor(0x0B05, 0x1C7D, 1, 0xFF00, 1);
        var driver = new Driver(hid);
        Assert.Equal(Access.Read, new Driver(hid, true).StaticColorAccess);
        Assert.Equal(Access.Read, new Driver(hid with { Interface = 0 }).ActuationAccess);
        driver.Release();
        Assert.Equal(Access.Read, driver.ActuationAccess);
        Assert.Equal(Access.Read, driver.RapidSensitivityAccess);
        Assert.Equal(Access.Read, driver.StaticColorAccess);
        Assert.Equal(Access.Read, driver.FnModeAccess);
        Assert.Null(driver.ReadLive());
        Assert.Equal(Outcome.Locked, driver.SetStaticColor(baseline, 0, false).Outcome);
        Assert.Equal(Outcome.Locked, driver.SetStaticBrightness(baseline, 0, false).Outcome);
        Assert.Equal(Outcome.Locked, driver.SetActuation(baseline, 145, false).Outcome);
        Assert.Equal(Outcome.Locked, driver.SetRapidSensitivity(baseline, 25, false).Outcome);
        Assert.Equal(Outcome.Locked, driver.SetFnMode(baseline, false, false).Outcome);
        driver.Reconnect();
        Assert.Equal(Access.ReadWrite, driver.ActuationAccess);
        Assert.Equal(Access.ReadWrite, driver.FnModeAccess);
        Assert.Equal(Access.ReadWrite, driver.RapidSensitivityAccess);
        Assert.Equal(Access.ReadWrite, driver.StaticColorAccess);
        Assert.Equal(Outcome.ConfirmationRequired, driver.SetFnMode(baseline, false, false).Outcome);
    }
}
