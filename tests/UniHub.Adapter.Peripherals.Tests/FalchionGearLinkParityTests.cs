using System.Text.Json;
using UniHub.Adapter.MagneticKeyboard;
using static UniHub.Adapter.MagneticKeyboard.GearCodec;
using E = UniHub.Adapter.MagneticKeyboard.FalchionEdit;
using B = UniHub.Adapter.MagneticKeyboard.FalchionBinding;
using P = UniHub.Adapter.MagneticKeyboard.FalchionPanelKind;

namespace UniHub.Adapter.Peripherals.Tests;

public sealed class FalchionGearLinkParityTests
{
    private static readonly JsonElement Live = JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(
        Path.Combine(AppContext.BaseDirectory, "UniHub.Adapter.MagneticKeyboard", "fixtures",
            "falchion-gearlink-1to1-live.json")));

    private static string Id(string command) => ("00" + command).PadRight(130, '0');
    private static Dictionary<string, byte[]> Baseline() => Live.GetProperty("baseline").EnumerateObject()
        .ToDictionary(p => Id(p.Name), p => Convert.FromHexString(p.Value.GetString()!));
    private static byte[] Bytes(JsonElement record, string field) => Convert.FromHexString(record.GetProperty(field).GetString()!);
    private static FalchionConfiguration Read(Dictionary<string, byte[]> reports) =>
        new FalchionSession(q => reports[Convert.ToHexString(q)].ToArray()).ScanConfiguration();

    [Fact]
    public void AllPhysicalKeysLayersAndBanksAreReadFromReference()
    {
        var reports = Baseline();
        var live = Read(reports);
        Assert.Equal(454, live.Reports.Count);
        Assert.True(live.Matches(reports));
        Assert.Equal(83, live.Keys.Length);
        Assert.Equal(82, live.Keys.Count(k => k.Fn is B.Normal { Target: 0 }));
        Assert.Equal(76, live.Keys.Count(k => k.ActuationMm == 1.40m));
        Assert.Equal(6, live.Keys.Count(k => k.ActuationMm == 1.50m));
        var a = Assert.Single(live.Keys, k => k.Key.Code == "KeyA");
        Assert.Equal((4, 31, 40735), ((int)a.Key.HidUsage!, (int)a.Key.Index, (int)a.Key.FnIndex!));
        Assert.Equal(new FalchionRapid(true, true, .50m, .50m, false, null, null), a.Rapid);
        Assert.Equal(1m, a.ActuationMm);
        Assert.Equal(10, live.Lights.Count);
        Assert.Equal(0xA9C9FFu, live.Lights[FalchionEffect.Static].Colors[0]);
        Assert.Equal(7, live.Lights[FalchionEffect.Rainbow].Locations.Length);
        foreach (var light in live.Lights.Values)
        {
            var pages = light.Encode();
            var queries = FalchionLight.Queries(light.Effect);
            for (int i = 0; i < pages.Length; i++)
                Assert.Equal(reports[Convert.ToHexString(queries[i])][3..], pages[i][3..]);
        }
    }

    [Fact]
    public void LayoutKeepsReservedFnKeysAndIsoEnterDistinct()
    {
        Assert.Equal(84, FalchionLayout.Iso.Length);
        foreach (var keys in new[] { FalchionLayout.Ansi, FalchionLayout.Iso })
        {
            Assert.Equal(keys.Length, keys.DistinctBy(k => k.Index).Count());
            Assert.Equal(keys.Length, keys.DistinctBy(k => (k.Row, k.Column)).Count());
            Assert.All(keys.Where(k => k.FnAssignable), k => Assert.Equal((ushort?)(0x9F00 + k.Index), k.FnIndex));
            Assert.Null(keys.Single(k => k.Code == "Copilot").HidUsage);
            Assert.False(keys.Single(k => k.Code == "Escape").FnAssignable);
            Assert.True(keys.Single(k => k.Code == "Space").WidthUnits > 6);
        }
    }

    private static E Target(string name, FalchionConfiguration live) => name switch
    {
        "EndAP" => new E.Actuation(81, 1.50m),
        "EndAP141" => new E.Actuation(81, 1.41m),
        "EndAP151" => new E.Actuation(81, 1.51m),
        "ART" => new E.Rapid(31, true, false, true, .55m, .45m),
        "AShared" => new E.Rapid(31, true, false, false, .5m, .5m),
        "AContinuous" => new E.Rapid(31, true, true, true, .5m, .5m),
        "EndZone" => new E.Zones(81, .40m, .30m),
        "EndTop30" => new E.Zones(81, .30m, .20m),
        "EndBottom30" => new E.Zones(81, .20m, .30m),
        "GlobalDZ30" => new E.Zones(null, .30m, .30m),
        "GlobalTop30" => new E.Zones(null, .30m, .20m),
        "EndRemap" or "FnEnd" => new E.Remap(81, name == "FnEnd", 80),
        "TouchBind" => new E.Gesture(FalchionGesture.Backward, 488),
        "Touch" or "Lever" => new E.Mode(Enum.Parse<P>(name), 1),
        "TouchEnable" or "LeverEnable" => new E.Enable(Enum.Parse<P>(name[..^6]), 1, false),
        "StaticAnalog" => new E.StaticAnalog(true),
        _ => new E.Lighting(live.Lights[Enum.Parse<FalchionEffect>(name)])
    };

    [Fact]
    public void EveryLiveWriteHasItsOwnBackupGetAndExactRecovery()
    {
        var original = Baseline();
        var live = Read(original);
        var runs = Live.GetProperty("runs").EnumerateArray().ToArray();
        Assert.Equal(32, runs.Length);
        Assert.Equal(28, runs.Count(x => x.GetProperty("matched").GetBoolean()));
        foreach (var run in runs)
        {
            var name = run.GetProperty("name").GetString()!;
            var query = Id(run.GetProperty("get").GetString()!);
            Assert.Equal(original[query], Bytes(run, "baseline"));
            Assert.Equal(original[query], Bytes(run, "restored"));
            Assert.Equal(Bytes(run, "restore"), Bytes(run, "restoreAck"));
            Assert.Equal(original.Count, run.GetProperty("backupCount").GetInt32());
            Assert.Equal(original.Count, run.GetProperty("verifiedCount").GetInt32());
            Assert.Empty(run.GetProperty("differences").EnumerateArray());
            Assert.True(run.GetProperty("recovered").GetBoolean());
            var plan = new FalchionPlan(live);
            if (!run.GetProperty("matched").GetBoolean())
            {
                var set = Bytes(run, "set");
                Assert.Equal(set, Bytes(run, "ack"));
                Assert.Equal(set[8] / 10 * 10, Bytes(run, "readback")[6]);
                Assert.Equal(set[7] / 10 * 10, Bytes(run, "readback")[5]);
                Assert.Throws<ArgumentOutOfRangeException>(() => plan.Encode(new E.Zones(81, set[8] / 100m, set[7] / 100m)));
                continue;
            }

            var writes = plan.Encode(Target(name, live));
            var packets = run.TryGetProperty("packets", out var p) ? p.EnumerateArray().ToArray() : [run];
            Assert.Equal(packets.Length, writes.Length);
            for (int i = 0; i < writes.Length; i++)
            {
                Assert.Equal(Bytes(packets[i], "set"), writes[i]);
                Assert.Equal(Bytes(packets[i], "ack"), writes[i]);
            }
            Assert.Equal(Bytes(run, "readback"), plan.Expected[query]);
            if (run.TryGetProperty("changed", out var changes))
            {
                var captured = Baseline();
                foreach (var change in changes.EnumerateObject())
                    captured[Id(change.Name)] = Convert.FromHexString(change.Value.GetString()!);
                Assert.True(Read(captured).Matches(plan.Expected), name);
            }
        }
    }

    [Theory]
    [InlineData("ok", Outcome.Applied)]
    [InlineData("stale", Outcome.Locked)]
    [InlineData("echoOnly", Outcome.ReadbackMismatch)]
    [InlineData("wrongAck", Outcome.ReadbackMismatch)]
    [InlineData("lostAck", Outcome.ReadbackMismatch)]
    [InlineData("otherKey", Outcome.ReadbackMismatch)]
    [InlineData("profile", Outcome.ReadbackMismatch)]
    public void SingleWriteRequiresFullIndependentReadback(string fault, Outcome expected)
    {
        var reports = Baseline();
        var live = Read(reports);
        var run = Live.GetProperty("runs").EnumerateArray().Single(r => r.GetProperty("name").GetString() == "EndAP151");
        int sent = 0;
        if (fault == "stale") reports[Id("250900001F00")][6] = 30;
        var session = new FalchionSession(q =>
        {
            if (q[1] != 0x51) return reports[Convert.ToHexString(q)].ToArray();
            Assert.Equal(Bytes(run, "set"), q);
            sent++;
            if (fault != "echoOnly")
                foreach (var change in run.GetProperty("changed").EnumerateObject())
                    reports[Id(change.Name)] = Convert.FromHexString(change.Value.GetString()!);
            if (fault == "lostAck") throw new OperationCanceledException();
            if (fault == "otherKey") reports[Id("250600001F00")][64] = 1;
            if (fault == "profile") reports[Id("1200")][11] = 5;
            return fault == "wrongAck" ? new byte[65] : q.ToArray();
        });
        var result = session.Edit(live, new E.Actuation(81, 1.51m));
        Assert.Equal(expected, result.Outcome);
        Assert.Equal(fault == "stale" ? 0 : 1, sent);
        Assert.Equal(fault is "stale" or "echoOnly" ? 1.4m : 1.51m,
            result.Actual!.Keys.Single(k => k.Key.Index == 81).ActuationMm);
    }

    [Theory]
    [InlineData("success", Outcome.Applied, 4)]
    [InlineData("stop", Outcome.Partial, 2)]
    [InlineData("lostAck", Outcome.ReadbackMismatch, 2)]
    [InlineData("wrongValue", Outcome.ReadbackMismatch, 4)]
    [InlineData("stale", Outcome.Locked, 0)]
    public void WasdUsesOneBaselineAndVerifiesBothChangedBlocksPerKey(string fault, Outcome outcome, int count)
    {
        var reports = Baseline();
        var live = Read(reports);
        var keys = live.Keys.Where(k => k.Key.Code is "KeyW" or "KeyA" or "KeyS" or "KeyD")
            .Select(k => k.Key.Index).ToArray();
        Assert.Equal(4, keys.Length);
        if (fault == "stale") reports[Id("250900001F00")][6] = 30;
        using var stop = new CancellationTokenSource();
        int before = 0, writes = 0;
        List<string> after = [];
        var session = new FalchionSession(q =>
        {
            if (q[1] != 0x51)
            {
                if (writes == 0) before++;
                else after.Add(Convert.ToHexString(q));
                return reports[Convert.ToHexString(q)].ToArray();
            }
            ushort key = Word(q, 5);
            Assert.Equal(keys[writes++], key);
            Assert.Equal(0x4F, q[2]);
            if (fault == "stop" && writes == 2) stop.Cancel();
            if (fault == "lostAck" && writes == 2) return null;
            q.AsSpan(7, 2).CopyTo(reports[Convert.ToHexString(KeyGet(4, key))].AsSpan(5));
            if (fault != "wrongValue" || writes != 4)
                q.AsSpan(7, 2).CopyTo(reports[Convert.ToHexString(KeyGet(2, key))].AsSpan(7));
            return q.ToArray();
        });
        var result = session.ApplyBatch(live, [.. keys.Select(k => new E.Actuation(k, 1.70m))], stop.Token);
        Assert.Equal(outcome, result.Outcome);
        Assert.Equal(count, writes);
        Assert.Equal(live.Reports.Count + 1, before);
        if (writes == 0) return;
        Assert.Equal(fault == "stop" ? 8 : 12, after.Count);
        foreach (ushort key in fault == "stop" ? keys[..2] : keys)
        {
            Assert.Contains(Convert.ToHexString(KeyGet(4, key)), after);
            Assert.Contains(Convert.ToHexString(KeyGet(2, key)), after);
            if (outcome == Outcome.Applied) Assert.Equal(1.70m, result.Actual!.Keys.Single(k => k.Key.Index == key).ActuationMm);
        }
    }

    [Fact]
    public void OnlyCompleteUniformCoverageUsesGlobalZoneSet()
    {
        var reports = Baseline();
        var live = Read(reports);
        var edits = live.Keys.Select(k => new E.Zones(k.Key.Index, .30m, .30m)).ToArray();
        int writes = 0, verified = 0;
        var session = new FalchionSession(q =>
        {
            if (q[1] != 0x51)
            {
                if (writes > 0 && q[1] == 0x25 && q[2] is 9 or 10) verified++;
                return reports[Convert.ToHexString(q)].ToArray();
            }
            Assert.Equal(FalchionWrite.DeadZone(.30m, .30m).Request, q);
            writes++;
            foreach (var k in live.Keys)
                q.AsSpan(5, 2).CopyTo(reports[Convert.ToHexString(KeyGet(9, k.Key.Index))].AsSpan(5));
            q.AsSpan(5, 2).CopyTo(reports[Id("250A")].AsSpan(5));
            return q.ToArray();
        });
        Assert.Equal(Outcome.Applied, session.ApplyBatch(live, edits).Outcome);
        Assert.Equal(1, writes);
        Assert.Equal(live.Keys.Length + 1, verified);
        var subset = FalchionPlan.Batch(live, [edits[0], edits[1]]);
        Assert.All(subset.Writes!, q => Assert.Equal(0x59, q[2]));
        edits[^1] = edits[0];
        var duplicate = FalchionPlan.Batch(live, edits);
        Assert.DoesNotContain(duplicate.Writes ?? [], q => q[2] == 0x58);
    }

    [Fact]
    public void GuardAgainstOverwritesAndUnknownKeys()
    {
        var live = Read(Baseline());
        var session = new FalchionSession(_ => throw new InvalidOperationException("Unexpected I/O"));
        foreach (var edit in new E[] { new E.Actuation(81, .2m), new E.Actuation(81, 1.235m),
            new E.Actuation(999, 1m), new E.Zones(81, .25m, .2m), new E.Mode(P.Lever, 2),
            new E.Rapid(31, true, false, false, .4m, .5m),
            new E.Lighting(live.Lights[FalchionEffect.Rainbow] with { Brightness = 101 }) })
            Assert.Equal(Outcome.Invalid, session.Edit(live, edit).Outcome);
        foreach (var edit in new E[] { new E.Enable(P.Touch, 2, false), new E.Remap(110, true, 80),
            new E.Remap(81, false, 4080), new E.Rapid(81, true, true, true, .5m, .5m) })
            Assert.Equal(Outcome.Locked, session.Edit(live, edit).Outcome);
        var driver = new Driver(new(0x0B05, 0x1C7D, 1, 0xFF00, 1), true);
        Assert.Equal(Outcome.ConfirmationRequired, driver.ApplyConfiguration(live, new E.Mode(P.Touch, 0), false).Outcome);
        Assert.Equal(Outcome.Locked, driver.ApplyConfiguration(live, new E.StaticAnalog(true), true).Outcome);
        driver.Release();
        Assert.Null(driver.ReadConfiguration());
        Assert.Equal(Outcome.Locked, driver.ApplyConfiguration(live, new E.Actuation(81, 1.45m), true).Outcome);
    }

    [Fact]
    public void OfflineTriggerFormatsAndRestrictions()
    {
        var dks = ReadBinding(Frame(0x25, 2, 2, 100, 0, 94, 1, 31, 0, 0x1B, 18, 0, 0, 32, 0, 1, 33, 0, 2));
        var actions = Assert.IsType<B.Dks>(dks).Actions;
        Assert.Equal(new DksAction(31, 0, 1, 2, 3), actions[0]);
        var frames = Binding(81, dks);
        Assert.Equal(4, frames.Length);
        Assert.Equal(Frame(0x51, 0x23, 81, 100, 0, 94, 1, 31, 0, 0x1B, 1), frames[0]);
        Assert.Equal(4, frames[3][12]);
        var mt = ReadBinding(Frame(0x25, 2, 3, 200, 0, 58, 0, 31, 0));
        Assert.Equal(new B.ModTap(58, 31, 200), mt);
        var parts = Binding(81, mt);
        Assert.Equal(Frame(0x51, 0x24, 81, 0, 58, 0, 200, 0), parts[0]);
        Assert.Equal(Frame(0x51, 0x24, 81, 1, 31, 0, 200, 0), parts[1]);
        var toggle = ReadBinding(Frame(0x25, 2, 1, 80, 0, 140, 0));
        Assert.Null(Assert.IsType<B.Toggle>(toggle).DurationMs);
        Assert.Throws<ArgumentOutOfRangeException>(() => Binding(81, toggle));
        Assert.Equal(Frame(0x51, 0x22, 81, 80, 0, 140, 0, 200, 0), Binding(81, new B.Toggle(80, 1.4m, 200))[0]);
        Assert.Equal(Frame(0x51, 0x55, 0, 31, 0, 33, 0, 0), SpeedPair(31, 33, false));
        Assert.Throws<ArgumentException>(() => SpeedPair(31, 31, true));
        Assert.False(CalibrationSucceeded(81, Frame(0x80, 0x26, 0, 80, 0, 1)));
        Assert.True(CalibrationSucceeded(81, Frame(0x80, 0x26, 0, 81, 0, 1)));
    }

    [Fact]
    public void AdvancedFramesAreOfflineAndUseLedOrderNotRogIndices()
    {
        var rgb = Enumerable.Repeat(0x010203u, 40).ToArray();
        var frames = FalchionAdvancedLighting.Encode(16, 6, 90, [rgb]).ToArray();
        Assert.Equal(7, frames.Length);
        Assert.Equal(Frame(0xC1, 0, 0, 1, 0, 16, 6), frames[0]);
        Assert.Equal("2853010203", Convert.ToHexString(frames[1][5..10]));
        Assert.Equal("1513010203", Convert.ToHexString(frames[2][5..10]));
        Assert.Equal("0282010203", Convert.ToHexString(frames[3][5..10]));
        Assert.Equal(Frame(0xC1, 2, 65535), frames[4]);
        Assert.Equal(Frame(0xC1, 3, 0, 90), frames[5]);
        Assert.Equal(Frame(0xC1, 4, 0, 240), frames[6]);
        Assert.Throws<ArgumentException>(() => FalchionAdvancedLighting.Encode(16, 6, 100, [rgb, [0]]).ToArray());
    }

    [Fact]
    public void DeviceWdlAndRestrictedProfileCommandsAreDistinct()
    {
        var live = Read(Baseline());
        var plan = new FalchionPlan(live);
        Assert.Equal(Frame(0x73, 0, 0, 1), Assert.Single(plan.Encode(new E.DeviceDynamicLighting(true))));
        Assert.Equal(Frame(0x12, 0x16, 0, 1), plan.Expected[Id("1216")]);
        var driver = new Driver(new(0x0B05, 0x1C7D, 1, 0xFF00, 1));
        Assert.Equal(Outcome.Locked, driver.ApplyConfiguration(live, new E.DeviceDynamicLighting(true), true).Outcome);
        Assert.Equal(Frame(0x51, 0, 0, 6), SelectProfile(6));
        Assert.Throws<ArgumentOutOfRangeException>(() => SelectProfile(0));
        var pairs = SpeedPairs([(31, 33), (18, 32)], true);
        Assert.Equal(Frame(0x51, 0x55, 0, 18, 0, 32, 0, 1), pairs[1]);
        Assert.Throws<ArgumentException>(() => SpeedPairs([(31, 33), (18, 31)], true));
    }

    [Fact]
    public void MultiPacketFailureStopsAndNeverResends()
    {
        var baseline = Baseline();
        var live = Read(baseline);
        int sent = 0;
        var session = new FalchionSession(q =>
        {
            if (q[1] != 0x51) return baseline[Convert.ToHexString(q)].ToArray();
            sent++;
            return sent == 2 ? null : q.ToArray();
        });
        var result = session.Edit(live, new E.Lighting(live.Lights[FalchionEffect.Rainbow]));
        Assert.Equal(Outcome.ReadbackMismatch, result.Outcome);
        Assert.Equal(2, sent);
        Assert.Equal(0, result.Actual!.Status.Effect);
    }

    [Fact]
    public void GlobalRapidPagesAreBoundedAndProtectSharedSettings()
    {
        var baseline = Baseline();
        var header = baseline[Id("2522")];
        header[5] = header[6] = 1;
        baseline.Add(Id("2523"), Frame(0x25, 0x23, 0, 31, 0));
        var live = Read(baseline);
        Assert.Equal((ushort)31, Assert.Single(live.GlobalRapidKeys));
        Assert.Empty(new FalchionPlan(live).Encode(new E.Rapid(31, true, false, true, .4m, .5m)));
        header[5] = 2;
        Assert.Throws<InvalidDataException>(() => Read(baseline));
    }

    [Fact]
    public void KeyTravelIsSelectedKeyOnlyAndNeverInferredFromConfiguration()
    {
        byte[] data = new byte[20];
        new byte[] { 0x7E, 81, 0, 94, 1 }.CopyTo(data, 0);
        Assert.Equal(new FalchionTravel(81, 3.50m), FalchionTravel.Decode(data, 81));
        Assert.Null(FalchionTravel.Decode(data, 31));
        Assert.Null(FalchionTravel.Decode(TravelNotify(81), 81));
        data[3]++;
        Assert.Null(FalchionTravel.Decode(data, 81));
        Assert.Throws<InvalidDataException>(() => Validate(KeyGet(4, 81), Frame(0x25, 9)));
        Assert.Throws<InvalidDataException>(() => Validate(KeyGet(4, 81), new byte[64]));
    }
}
