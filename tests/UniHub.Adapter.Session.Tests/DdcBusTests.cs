using UniHub.Adapter.WindowsDisplay;

namespace UniHub.Adapter.Session.Tests;

public sealed class DdcBusTests
{
    private const int Receive = unchecked((int)0xC0262583);
    private const int Transmit = unchecked((int)0xC0262582);
    private const int InvalidData = unchecked((int)0xC0262585);
    private static readonly Output Panel = new("m", "SDM27Q102*30", "DISPLAY1", true, false,
        2560, 1440, 0, 0, 480, true, true);

    [Fact]
    public void StandardMonitorUsesOnlyTwoCodesAndRejectsUnstableOrMismatchedWrites()
    {
        int reads = 0, writes = 0;
        var panel = Panel with { Model = "Generic 4K" };
        var ddc = new M10sDdc(() => [panel], _ =>
            [new(16, ++reads == 3 ? 51 : 50, 255) { Parameter = true }, new(18, 80, 100), new(0xE0, 1, 4)],
            (_, code, value) => { writes++; return new(code, value - 1, 255); });
        Assert.Equal([16, 18], ddc.Read("m").Items.Keys.Order().Select(k => (int)k));
        Assert.Equal(Outcome.Locked, ddc.Apply("m", new(16, 90)).Result);
        Assert.Equal(0, writes);
        Assert.Equal(Outcome.ReadbackMismatch, ddc.Apply("m", new(16, 90)).Result);
        Assert.Equal(Access.Read, ddc.Read("m").Items[16].Access);
        Assert.Equal(Access.ReadWrite, ddc.Read("m").Items[18].Access);
        Assert.Equal(1, writes);
        Assert.Equal(Access.ReadWrite, ddc.Recheck("m", 16).Items[16].Access);
    }

    private static Reading Failed(int error) => new(0x10, null, null) { Error = error };

    [Fact]
    public void QueriesWaitAcrossFeaturesAndBatchesAndRecoverAfterBothTransientErrors()
    {
        List<int> waits = [];
        var bus = new DdcBus(waits.Add);
        Queue<Reading> replies = new([Failed(Receive), Failed(Transmit), new(0x10, 64, 100), new(0x12, 75, 100)]);
        Assert.Equal(64, bus.Read(replies.Dequeue).Value);
        Assert.Equal(75, bus.Read(replies.Dequeue).Value);
        Assert.Equal([60, 80, 150, 60], waits);
    }

    [Theory]
    [InlineData(Receive, 3)]
    [InlineData(Transmit, 3)]
    [InlineData(InvalidData, 1)]
    public void RetriesAreBoundedAndExclusiveToTransportFailures(int error, int expected)
    {
        int attempts = 0;
        var result = new DdcBus(_ => { }).Read(() => { attempts++; return Failed(error); });
        Assert.Equal(error, result.Error);
        Assert.Equal(expected, attempts);
    }

    [Fact]
    public void AFailedPullOnlyOmitsTheUnavailableCodeAndRecoversOnNextPull()
    {
        bool broken = true;
        var ddc = new M10sDdc(() => [Panel], _ =>
            [broken ? Failed(Receive) : new(0x10, 50, 100), new(0x12, 75, 100)], (_, _, _) => throw new Exception());
        var first = ddc.Read("m", out var reasons);
        Assert.Equal(Receive, first.ReadError);
        Assert.Equal(Access.ReadWrite, Assert.Single(first.Items).Value.Access);
        Assert.Contains("HDR 已开启", Assert.Single(reasons));
        Assert.DoesNotContain("HDR", Failed(Receive).Explain(false));
        broken = false;
        var next = ddc.Read("m", out reasons);
        Assert.Empty(reasons);
        Assert.Null(next.ReadError);
        Assert.Equal(Access.ReadWrite, next.Items[0x10].Access);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NeverRetrySetOrVerificationAndNeverUnlockOnNormalPull(bool sent)
    {
        List<int> waits = [];
        var bus = new DdcBus(waits.Add);
        int writes = 0, reads = 0;
        var ddc = new M10sDdc(() => [Panel], _ => [new(0x10, 50, 100), new(0x12, 75, 100)],
            (_, _, _) => bus.WriteAndVerify(() => { writes++; return sent; }, () =>
            {
                reads++;
                return Failed(Receive);
            }));
        var (result, actual) = ddc.Apply("m", new(0x10, 70));
        Assert.Equal(Outcome.ReadbackMismatch, result);
        Assert.Equal(Health.Degraded, actual.Items[0x10].Health);
        Assert.Equal(Access.Read, actual.Items[0x10].Access);
        Assert.Equal(Access.ReadWrite, actual.Items[0x12].Access);
        Assert.Equal(Outcome.Locked, ddc.Apply("m", new(0x10, 60)).Result);
        Assert.Equal(1, writes);
        Assert.Equal(sent ? 1 : 0, reads);
        Assert.Equal(sent ? new[] { 60, 100 } : [60], waits);
    }
}
