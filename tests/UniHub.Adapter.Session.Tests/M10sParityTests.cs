using UniHub.Adapter.WindowsDisplay;

namespace UniHub.Adapter.Session.Tests;

public sealed class M10sParityTests
{
    private static readonly Output Panel = new("screen", "SDM27Q102*30", "DISPLAY1", true, false,
        2560, 1440, 0, 0, 480, true, false);

    [Theory]
    [InlineData(0x14, 11, 5, 6)]
    [InlineData(0x14, 5, 8, 0)]
    [InlineData(0x14, 8, 12, 13)]
    [InlineData(0x14, 12, 11, 9)]
    [InlineData(0x16, 90, 100, 101)]
    [InlineData(0x18, 90, 0, -1)]
    [InlineData(0x1A, 90, 45, 101)]
    [InlineData(0xDC, 1, 0, 4)]
    [InlineData(0xDC, 0, 1, 6)]
    [InlineData(0xDC, 1, 2, 4)]
    [InlineData(0xDC, 2, 3, 255)]
    [InlineData(0xDC, 3, 5, -1)]
    [InlineData(0x60, 15, 17, 16)]
    [InlineData(0x60, 17, 18, 16)]
    [InlineData(0x60, 18, 15, 16)]
    public void AllowsOnlyMeasuredRangeOrPresetList(byte code, int current, int target, int invalid)
    {
        int max = M10sDdc.Presets.ContainsKey(code) ? 255 : 100;
        int writes = 0;
        var ddc = new M10sDdc(() => [Panel], _ => [new(code, current, max)], (id, c, value) =>
        {
            Assert.Equal((Panel.Id, code, target), (id, c, value));
            writes++;
            return new(c, value, max);
        });
        var vcp = ddc.Read(Panel.Id).Items[code];
        if (M10sDdc.Presets.TryGetValue(code, out var options)) Assert.Equal(options.Keys, vcp.Options);
        else Assert.Equal(new RangeSpec(0, 100, 1), vcp.Range);
        Assert.Equal(Outcome.Invalid, ddc.Apply(Panel.Id, new(code, invalid)).Result);
        var (result, actual) = ddc.Apply(Panel.Id, new(code, target));
        Assert.Equal(Outcome.Applied, result);
        Assert.Equal(target, actual.Items[code].Value);
        Assert.Equal(1, writes);
    }

    [Theory]
    [InlineData(50)]
    [InlineData(100)]
    [InlineData(2)]
    public void FluctuatingModeCannotSendASet(int second)
    {
        int count = 0;
        var ddc = new M10sDdc(() => [Panel], _ => [new(0xDC, ++count == 1 ? 1 : second, 255)],
            (_, _, _) => throw new Exception());
        var result = ddc.Apply(Panel.Id, new(0xDC, 5));
        Assert.Equal(Outcome.Locked, result.Result);
        Assert.Contains("未写入", Assert.Single(result.Actual.Diagnostics));
        if (second is 50 or 100)
        {
            Assert.Equal(Access.Read, ddc.Read(Panel.Id, out var reason).Items[0xDC].Access);
            Assert.Contains(second.ToString(), Assert.Single(reason));
        }
    }

    [Fact]
    public void VendorExtensionIsNeverWritableEvenWithExplicitApproval()
    {
        var ddc = new M10sDdc(() => [Panel], _ => [new(0xFD, 2, 4), new(0xD6, 1, 255)],
            (_, _, _) => throw new Exception());
        var value = ddc.Read(Panel.Id).Items[0xFD];
        Assert.Equal(2, value.Value);
        Assert.Equal(4, value.Range.Max);
        Assert.Equal(Access.Read, Codec.Control(new(0xFD, 2, 4), true, [2, 3])!.Access);
        Assert.Equal(Outcome.Locked, ddc.Apply(Panel.Id, new(0xFD, 3)).Result);
        Assert.Equal(Outcome.Locked, ddc.Retry(Panel.Id, new(0xFD, 3)).Result);
        Assert.Equal(Outcome.Locked, ddc.Apply(Panel.Id, new(0xD6, 4)).Result);
        Assert.True(Codec.M10sOnly(0xFD));
    }

    [Theory]
    [InlineData(0x14, 7, 255)]
    [InlineData(0x16, 50, 255)]
    [InlineData(0x18, 101, 100)]
    [InlineData(0xDC, 4, 255)]
    public void UnexpectedStateCannotAuthorizeWrites(byte code, int current, int max)
    {
        var ddc = new M10sDdc(() => [Panel], _ => [new(code, current, max)],
            (_, _, _) => throw new Exception());
        Assert.Equal(Access.Read, ddc.Read(Panel.Id).Items[code].Access);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ResetStopsAtFirstMismatchAndOnlyRetriesOnRequest(bool mismatch)
    {
        List<byte> writes = [];
        Dictionary<byte, int> gains = new() { [0x16] = 70, [0x18] = 75, [0x1A] = 80 };
        var ddc = new M10sDdc(() => [Panel], _ => gains.Select(p => new Reading(p.Key, p.Value, 100)).ToArray(),
            (_, c, v) =>
            {
                writes.Add(c);
                gains[c] = mismatch && c == 0x18 ? 99 : v;
                return new(c, gains[c], 100);
            });
        var (result, actual) = ddc.RestoreRgbDefaults(Panel.Id);
        if (mismatch)
        {
            Assert.Equal(Outcome.ReadbackMismatch, result);
            Assert.Equal(99, actual.Items[0x18].Value);
            var message = Assert.Single(actual.Diagnostics);
            Assert.Contains("目标 100", message);
            Assert.Contains("实际 99", message);
            ddc.Read(Panel.Id, out var diagnostics);
            Assert.Equal(message, Assert.Single(diagnostics));
            Assert.Equal(Outcome.Locked, ddc.RestoreRgbDefaults(Panel.Id).Result);
            Assert.Equal([0x16, 0x18], writes);
            mismatch = false;
            var retry = ddc.Retry(Panel.Id, new(0x18, 100));
            Assert.Equal(Outcome.Applied, retry.Result);
            Assert.Empty(retry.Actual.Diagnostics);
            (result, actual) = ddc.RestoreRgbDefaults(Panel.Id);
            Assert.Equal([0x16, 0x18, 0x18, 0x1A], writes);
        }
        else Assert.Equal([0x16, 0x18, 0x1A], writes);
        Assert.Equal(Outcome.Applied, result);
        Assert.All(actual.Items.Values, item => Assert.Equal(100, item.Value));
    }

    [Fact]
    public void ResetChecksEveryChannelBeforeWriting()
    {
        var ddc = new M10sDdc(() => [Panel], _ => [new(0x16, 50, 100), new(0x18, 50, 100)],
            (_, _, _) => throw new Exception());
        Assert.Equal(Outcome.NotFound, ddc.RestoreRgbDefaults(Panel.Id).Result);
    }

    [Theory]
    [InlineData(0x14, 5, 8)]
    [InlineData(0xDC, 1, 2)]
    public void TransportFailureAndUnstableReadsDoNotReplayAndDetachAllowsFreshPull(byte code, int a, int b)
    {
        int calls = 0;
        bool connected = true, unstable = false;
        var ddc = new M10sDdc(() => connected ? [Panel] : [],
            _ => [new(code, unstable && ++calls % 2 == 1 ? b : a, 255)], (_, _, _) => throw new IOException());
        var (result, actual) = ddc.Apply(Panel.Id, new(code, b));
        Assert.Equal(Outcome.ReadbackMismatch, result);
        Assert.Contains("实际 未知", Assert.Single(actual.Diagnostics));
        unstable = true;
        Assert.Equal(Outcome.Locked, ddc.Retry(Panel.Id, new(code, a)).Result);
        connected = false;
        Assert.Empty(ddc.Read(Panel.Id).Items);
        connected = true;
        Assert.Equal(Access.ReadWrite, ddc.Read(Panel.Id).Items[code].Access);
    }
}
