using System.Text.Json;
using UniHub.Adapter.MagneticKeyboard;
using Q = UniHub.Adapter.MagneticKeyboard.FalchionQuery;

namespace UniHub.Adapter.Peripherals.Tests;

public sealed class FalchionLiveProtocolTests
{
    private readonly Dictionary<Q, byte[]> samples = [];

    public FalchionLiveProtocolTests()
    {
        using var sample = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            "UniHub.Adapter.MagneticKeyboard", "fixtures", "falchion-75he-live.json")));
        Assert.Equal(0, sample.RootElement.GetProperty("settingsWritten").GetInt32());
        foreach (var run in sample.RootElement.GetProperty("runs").EnumerateArray())
        foreach (var row in run.GetProperty("reports").EnumerateArray())
        {
            var request = Convert.FromHexString(row.GetProperty("request").GetString()!);
            var response = row.GetProperty("response").GetString();
            Assert.Equal(65, request.Length);
            if (response is null)
            {
                Assert.True(request[1] == 0x25 && request[2] is 0x24 or 0x0D);
                continue;
            }
            var reply = Convert.FromHexString(response);
            Assert.Equal(65, reply.Length);
            if (row.TryGetProperty("error", out _))
            {
                Assert.Equal("00FFAA", response[..6]);
                Assert.Equal("001201", Convert.ToHexString(request[..3]));
                continue;
            }
            var query = Enum.Parse<Q>(row.GetProperty("query").GetString()!);
            Assert.Equal(request, FalchionCodec.Get(query));
            samples.Add(query, reply);
        }
        Assert.Equal(28, samples.Count);
        Assert.Equal(Enum.GetValues<Q>().Length, samples.Count);
    }

    private byte[] Reply(byte[] request) => samples.Single(kv =>
        FalchionCodec.Get(kv.Key).SequenceEqual(request)).Value.ToArray();

    [Fact]
    public void ColorComesFromTheSkuQueryNeverFromTheRegionByte()
    {
        // Reference's 12/12 reply ends in 01 06: ISO layout code 1, region 6 (CN). Every CN unit returns it, in any colour.
        var region = samples[Q.Layout];
        Assert.Equal("00121200000106", Convert.ToHexString(region[..7]));
        Assert.Null(FalchionAppearance.Decode(region));

        var request = FalchionAppearance.Get();
        Assert.Equal("001219", Convert.ToHexString(request[..3]));
        Assert.True(request.AsSpan(3).IndexOfAnyExcept((byte)0) < 0);
        byte[] Sku(byte id) { var reply = FalchionAppearance.Get(); reply[5] = id; return reply; }
        (byte Id, string? Key)[] table = [(1, "white"), (2, "pink"), (3, "red"), (4, "blue"), (0, null), (6, null), (0xF0, null)];
        foreach (var (id, key) in table)
        {
            Assert.Equal((int)id, new FalchionSession(_ => Sku(id)).ReadColorId());
            Assert.Equal(key, Driver.Colorway(id));
        }
        Assert.Null(new FalchionSession(_ => null).ReadColorId());
        Assert.Null(new FalchionSession(_ => new byte[64]).ReadColorId());
        Assert.Null(FalchionAppearance.Decode(Convert.FromHexString("00FFAA" + new string('0', 124))));
        Assert.Null(Driver.Colorway(null));
    }

    [Fact]
    public void ReferenceM705UsesPollingIndexAndSeparateGlobalAndPerKeyControls()
    {
        var status = new FalchionSession(Reply).Pull();
        Assert.Equal((6, 6, 0), (status.Count, status.Current, status.Effect));
        Assert.Equal(new FalchionStatic(100, 0xA9C9FF, 30, false), status.Static);
        Assert.Equal((8000, true, 1, 6, 0), (status.PollingHz, status.FnMode, status.Layout, status.Nation, status.Connection));
        Assert.False(status.SoftwareMode);
        Assert.False(status.DynamicLighting);
        Assert.Equal((1.4m, .2m, .2m), (status.ActuationMm, status.TopDeadZoneMm, status.BottomDeadZoneMm));
        Assert.True(status.RapidTrigger);
        Assert.Equal(new FalchionRapid(false, false, .2m, .2m, false, 0, 0), status.GlobalRapid);
        Assert.False(status.SpeedTap);
        Assert.Empty(status.SpeedPairs);
        Assert.Equal(new FalchionKey(0, 110, 1.4m, 1.4m, .2m, .2m,
            new(false, false, 0, 0, null, null, null)), status.Escape);
        var p = status.Panel;
        Assert.Equal((0, false, 2, 489, 498, 488), (p.Lever, p.WTMode, p.TouchMode, p.SlideBack, p.DoubleTap, p.SlideForward));
        Assert.Equal([true, true, false, false, false, false], p.LeverModes.ToArray());
        Assert.Equal([true, true, true, true], p.TouchModes.ToArray());
    }

    [Fact]
    public void DoNotCombineDifferentProfilesOrInterpretInactiveStaticLighting()
    {
        int reads = 0;
        var session = new FalchionSession(request =>
        {
            var reply = Reply(request);
            if (request[1] == 0x12 && request[2] == 0 && ++reads == 2) reply[11]--;
            return reply;
        });
        Assert.Throws<InvalidDataException>(() => session.Pull());
        samples[Q.Profile][10] = 4;
        samples.Remove(Q.StaticEffect);
        samples.Remove(Q.StaticAnalog);
        Assert.Null(new FalchionSession(Reply).Pull().Static);
    }

    [Fact]
    public void RejectUnrelatedEventsTruncationBadFlagsAndWrongPage()
    {
        foreach (var query in Enum.GetValues<Q>())
        {
            var frame = samples[query];
            Assert.Throws<InvalidDataException>(() => FalchionCodec.Validate(query, frame[..64]));
            var other = frame.ToArray();
            other[1] = 0x71;
            Assert.Throws<InvalidDataException>(() => FalchionCodec.Validate(query, other));
        }
        Assert.Throws<InvalidDataException>(() => FalchionCodec.Validate(Q.SpeedPairs1, samples[Q.SpeedPairs0]));
        samples[Q.FnMode][5] = 2;
        Assert.Throws<InvalidDataException>(() => FalchionCodec.Decode(samples));
        Assert.Throws<ArgumentOutOfRangeException>(() => FalchionCodec.Get((Q)255));
        Assert.Throws<ArgumentOutOfRangeException>(() => FalchionCodec.Set(Q.Profile, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => FalchionCodec.Set(Q.PollingIndex, 4000));
        Assert.Throws<ArgumentOutOfRangeException>(() => FalchionCodec.Set(Q.FnMode, 2));
    }

    [Theory]
    [InlineData(true, "005162000000", 1, 0)]
    [InlineData(false, "005131000000", 8000, 1000)]
    public void OfflineOnlyVerifyMismatchManualRetryAndRestore(bool fn, string prefix, int initial, int target)
    {
        var query = fn ? Q.FnMode : Q.PollingIndex;
        var baseline = FalchionCodec.Decode(samples);
        int writes = 0;
        bool skip = true;
        var session = new FalchionSession(request =>
        {
            if (request[1] != 0x51) return Reply(request);
            writes++;
            Assert.Equal(65, request.Length);
            if (writes <= 2) Assert.Equal(prefix.PadRight(130, '0'), Convert.ToHexString(request));
            if (!skip) samples[query][5] = request[5];
            return request.ToArray();
        });
        Assert.Equal(Outcome.ConfirmationRequired, session.Apply(baseline, query, target, false).Outcome);
        Assert.Equal(Outcome.Invalid, session.Apply(baseline, Q.Profile, 1, true).Outcome);
        Assert.Equal(Outcome.Locked, session.Apply(baseline with { Current = 1 }, query, target, true).Outcome);
        Assert.Equal(Outcome.Applied, session.Apply(baseline, query, initial, true).Outcome);
        Assert.Equal(0, writes);
        var failed = session.Apply(baseline, query, target, true);
        Assert.Equal(Outcome.ReadbackMismatch, failed.Outcome);
        Assert.Equal(initial, failed.Actual);
        Assert.Contains($"目标 {target}，实际 {initial}", failed.Warning);
        Assert.Equal(1, writes);
        skip = false;
        Assert.Equal(Outcome.Applied, session.Apply(session.Pull(), query, target, true).Outcome);
        Assert.Equal(Outcome.Locked, session.Apply(baseline, query, initial, true).Outcome);
        Assert.Equal(Outcome.Applied, session.Apply(session.Pull(), query, initial, true).Outcome);
        Assert.Equal(3, writes);
        Assert.Equal(initial, FalchionCodec.Setting(query, samples[query]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingBaselineOrAcknowledgementCannotSucceed(bool timeout)
    {
        var baseline = FalchionCodec.Decode(samples);
        int writes = 0;
        var session = new FalchionSession(request =>
        {
            if (request[1] == 0x51)
            {
                writes++;
                samples[Q.FnMode][5] = request[5];
                if (writes > 1) return request.ToArray();
                if (timeout) throw new OperationCanceledException();
                return null;
            }
            return Reply(request);
        });
        samples[Q.FnMode][6] = 1;
        Assert.Equal(Outcome.Locked, session.Apply(baseline, Q.FnMode, 0, true).Outcome);
        Assert.Equal(0, writes);
        samples[Q.FnMode][6] = 0;
        var result = session.Apply(baseline, Q.FnMode, 0, true);
        Assert.Equal(Outcome.ReadbackMismatch, result.Outcome);
        Assert.Equal(0, result.Actual);
        Assert.Equal(1, writes);
        Assert.Equal(Outcome.Applied, session.Apply(session.Pull(), Q.FnMode, 1, true).Outcome);
        Assert.True(session.Pull().FnMode);
    }
}
