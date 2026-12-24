using Microsoft.Extensions.Time.Testing;
using UniHub.Adapter.WindowsDisplay;

namespace UniHub.Adapter.Session.Tests;

public sealed class DdcLatencyTests
{
    private Output panel = new("m", "SDM27Q102*30", "DISPLAY1", true, false, 2560, 1440, 0, 0, 480, true, false);
    private readonly FakeTimeProvider clock = new();
    private readonly List<byte[]> reads = [];
    private readonly Dictionary<byte, int> values = new() { [0x51] = 16, [0x14] = 11 };
    private int full, writes;
    private Reading Get(byte c) => new(c, values.GetValueOrDefault(c), c switch
    {
        0x51 => 2, 0xFF => 3, 0xE0 => 7, 0x14 => 255, _ => 100
    }) { Parameter = true };
    private M10sDdc Create() => new(() => [panel],
        _ => { full++; return M10sMenu.Codes.Select(Get).ToArray(); },
        (_, c, v) => { writes++; values[c] = v; return Get(c); },
        (_, codes) => { reads.Add([.. codes]); return codes.Select(Get).ToArray(); }, clock);

    [Fact]
    public void BrightnessNeverScansEvenOnColdWrite()
    {
        var ddc = Create();
        var result = ddc.Apply("m", new(0x10, 70));
        Assert.Equal(Outcome.Applied, result.Result);
        Assert.Equal(70, result.Actual.Items[0x10].Value);
        Assert.Equal(1, writes);
        Assert.Equal(0, full);
        Assert.Equal(2, reads.Count);
        Assert.All(reads, codes => Assert.Equal(new byte[] { 0x10 }, codes));
    }

    [Fact]
    public void WritesAndFastReadsRetainMenuAndVerifiedValues()
    {
        var ddc = Create();
        var initial = ddc.Read("m");
        Assert.Equal(32, initial.Items.Count);
        var after = ddc.Apply("m", new(0x8C, 50)).Actual;
        Assert.True(after.SupportsSizePreview);
        Assert.Equal("FPS Pro+", after.Choices[0xE0][8]);
        Assert.Equal(initial.Choices.Keys.Order(), after.Choices.Keys.Order());
        Assert.Equal(50, ddc.Read("m", out _).Items[0x8C].Value);
        Assert.Equal(new byte[] { 16, 18 }, reads[^1]);
        Assert.Equal(1, full);
        clock.Advance(TimeSpan.FromSeconds(30));
        reads.Clear();
        for (int i = 0; i < 30; i++)
        {
            Assert.Equal(32, ddc.Read("m").Items.Count);
            clock.Advance(TimeSpan.FromSeconds(2));
        }
        Assert.Equal(1, full);
        Assert.All(reads, batch => Assert.Equal(2, batch.Length));
        Assert.Equal(32, reads.SelectMany(batch => batch).Distinct().Count());
        Assert.Equal(15, reads.Count(batch => batch.SequenceEqual(new byte[] { 0x10, 0x12 })));
        Assert.Contains(reads, batch => batch.SequenceEqual(new byte[] { 0x51, 0xFF }));
        ddc.ReadFull("m");
        panel = panel with { Active = false };
        Assert.Empty(ddc.Read("m").Items);
        panel = panel with { Active = true };
        ddc.Read("m");
        Assert.Equal(3, full);
    }

    [Theory]
    [InlineData(17, 0, 2560, 1440, false)]
    [InlineData(16, 1, 2560, 1440, false)]
    [InlineData(16, 1, 2368, 1332, true)]
    [InlineData(16, 2, 2368, 1332, false)]
    public void SizeRequiresMatchingModeAndResolution(int resolution, int mode, int w, int h, bool allowed)
    {
        panel = panel with { Width = w, Height = h };
        values[0x51] = resolution;
        values[0xFF] = mode;
        Assert.Equal(allowed, Create().Read("m").SupportsSizePreview);
    }

    [Fact]
    public void FocusGroupsRefreshVisibleFieldsWithoutProbingTheWholeMenu()
    {
        var ddc = Create();
        ddc.ReadGroup("m", M10sGroup.Picture);
        Assert.Contains((byte)0x62, reads[^1]);
        Assert.Contains((byte)0x64, reads[^1]);
        Assert.Contains((byte)0x60, reads[^1]);
        Assert.DoesNotContain((byte)0xFF, reads[^1]);
        ddc.ReadGroup("m", M10sGroup.Color);
        Assert.Contains((byte)0x8A, reads[^1]);
        Assert.Contains((byte)0x90, reads[^1]);
        Assert.DoesNotContain((byte)0xE0, reads[^1]);
        Assert.True(ddc.ReadGroup("m", M10sGroup.Display).SupportsSizePreview);
        values[0x51] = 17;
        Assert.False(ddc.ReadGroup("m", M10sGroup.Display).SupportsSizePreview);
        Assert.Equal(0, full);
        Assert.Equal(0, writes);
    }

    [Fact]
    public void PresetDefersRelatedFieldsUntilNextPoll()
    {
        var ddc = Create();
        ddc.Read("m");
        Assert.Equal(Outcome.Applied, ddc.Apply("m", new(0xE0, 1)).Result);
        Assert.All(reads, r => Assert.Equal(new byte[] { 0xE0 }, r));
        ddc.Read("m");
        Assert.Contains((byte)0x16, reads[^1]);
        Assert.DoesNotContain((byte)0xFF, reads[^1]);
        ddc.ReadGroup("m", M10sGroup.Audio);
        Assert.Equal(new byte[] { 0x62, 0x64 }, reads[^1]);
        Assert.Equal(1, full);
    }

    [Fact]
    public void BrokenMonitorBacksOffWithoutBlockingOthersOrReplayingSet()
    {
        int calls = 0;
        var bus = new DdcBus(_ => { }, clock);
        void Fail() => bus.ReadBatch("a", M10sMenu.Codes, c =>
        {
            calls++;
            return new(c, null, null) { Error = unchecked((int)0xC0262583) };
        });
        Fail();
        Fail();
        Assert.Equal(6, calls);
        Assert.Equal(2, bus.ReadBatch("b", [16, 18], Get).Length);
        clock.Advance(TimeSpan.FromSeconds(1));
        Fail();
        clock.Advance(TimeSpan.FromSeconds(1));
        Fail();
        Assert.Equal(9, calls);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Null(bus.ReadBatch("a", [16], Get)[0].Error);
    }
}
