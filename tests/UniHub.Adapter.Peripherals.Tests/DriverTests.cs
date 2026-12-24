using P = UniHub.Adapter.PointerHid;
using H = UniHub.Adapter.HeadsetHid;
using G = UniHub.Adapter.GamepadHid;

namespace UniHub.Adapter.Peripherals.Tests;

public sealed class DriverTests
{
    // No native handles or hardware reports. Replies are scripted separately from writes.
    private sealed class Fake : P.IVerifiedSession, H.IVerifiedSession, G.IVerifiedSession
    {
        public List<string> Calls { get; } = [];
        public bool FailReads { get; set; }
        public int Rate { get; set; } = 500;

        private T Reply<T>(T result)
        {
            Calls.Add("read");
            if (FailReads) throw new IOException("Scripted disconnect");
            return result;
        }

        PollingRate UniHub.Transport.IReadOnlySource<PollingRate>.Read() =>
            Reply(new PollingRate(Rate, [500, 1000], "test"));
        Anc UniHub.Transport.IReadOnlySource<Anc>.Read() => Reply(new Anc(AncMode.Off));
        AdaptiveTrigger UniHub.Transport.IReadOnlySource<AdaptiveTrigger>.Read() =>
            Reply(new AdaptiveTrigger(TriggerMode.Off, TriggerMode.Off));
        public void Write(SetPollingRate change) => Calls.Add("write");
        public void Write(SetAnc change) => Calls.Add("write");
        public void Write(SetTriggers change) => Calls.Add("write");
        public void Dispose() => Calls.Add("dispose");
    }

    [Fact]
    public void ProductionConstructorsHaveNoWriteTransport()
    {
        using var mouse = new P.Driver();
        using var headset = new H.Driver();
        using var pad = new G.Driver();
        Assert.Equal(Access.Read, mouse.Access);
        Assert.Equal(Access.Read, headset.Access);
        Assert.Equal(Access.Read, pad.Access);
        Assert.Equal(Outcome.Locked, mouse.Write(new(1000)));
        Assert.Equal(Outcome.Locked, headset.Write(new(AncMode.Ambient)));
        Assert.Equal(Outcome.Locked, pad.Write(new(TriggerMode.Firm, TriggerMode.Firm)));
    }

    [Fact]
    public void PointerPullFirstThenVerifyEveryWriteAndLatchOnMismatch()
    {
        var first = new Fake();
        var next = new Fake();
        var queue = new Queue<Fake>([first, next]);
        using var driver = new P.Driver(() => [ProbeTests.Receiver], _ => queue.Dequeue());
        Assert.False(driver.ConfirmIndependentReadback(new(500)));
        Assert.Empty(first.Calls);
        driver.Pull();
        Assert.Equal(Access.Read, driver.Access);
        Assert.Equal(Outcome.Locked, driver.Write(new(500)));
        Assert.False(driver.ConfirmIndependentReadback(new(1000)));
        Assert.True(driver.ConfirmIndependentReadback(new(500)));
        Assert.Equal(Outcome.Invalid, driver.Write(new(999)));
        first.Rate = 1000;
        Assert.Equal(Outcome.Applied, driver.Write(new(1000)));
        Assert.Equal(Outcome.ReadbackMismatch, driver.Write(new(500)));
        Assert.Equal(Access.Read, driver.Access);
        Assert.True(driver.Locked);
        Assert.Equal(Outcome.Locked, driver.Write(new(1000)));
        driver.Pause();
        Assert.Equal(["read", "write", "read", "write", "read", "dispose"], first.Calls);
        driver.Pull();
        Assert.False(driver.ConfirmIndependentReadback(new(500)));
        Assert.Equal(Access.Read, driver.Access);
        Assert.Equal(Outcome.Locked, driver.Write(new(1000)));
        driver.Release();
        driver.Release();
        Assert.Equal(["read", "dispose"], next.Calls);
    }

    [Fact]
    public void HeadsetNeverOpensAudioAndLatchesAfterMismatch()
    {
        var fake = new Fake();
        using var driver = new H.Driver(() => [
            ProbeTests.Control with { Interface = 0 }, ProbeTests.Control with { Interface = 3 },
            ProbeTests.Control with { Page = 0xFF13 }, ProbeTests.Control
        ], endpoint =>
        {
            Assert.Equal(ProbeTests.Control, endpoint);
            return fake;
        });
        Assert.Single(driver.Pull());
        Assert.True(driver.ConfirmIndependentReadback(new(AncMode.Off)));
        Assert.Equal(Outcome.ReadbackMismatch, driver.Write(new(AncMode.NoiseCancel)));
        Assert.Equal(Access.Read, driver.Access);
        Assert.Equal(Outcome.Locked, driver.Write(new(AncMode.Off)));
        driver.Pause();
        Assert.Equal(["read", "write", "read", "dispose"], fake.Calls);
    }

    [Fact]
    public void GamepadLatchesAfterMismatch()
    {
        var fake = new Fake();
        using var driver = new G.Driver(() => [ProbeTests.Pad], _ => fake);
        driver.Pull();
        Assert.True(driver.ConfirmIndependentReadback(new(TriggerMode.Off, TriggerMode.Off)));
        Assert.Equal(Outcome.ReadbackMismatch, driver.Write(new(TriggerMode.Firm, TriggerMode.Off)));
        Assert.Equal(Access.Read, driver.Access);
        Assert.True(driver.Locked);
        Assert.False(driver.ConfirmIndependentReadback(new(TriggerMode.Off, TriggerMode.Off)));
        driver.Release();
        Assert.Equal(["read", "write", "read", "dispose"], fake.Calls);
    }

    [Fact]
    public void FailedReadbackFailsClosedAndInitialReadFailureReleases()
    {
        var fake = new Fake();
        using var driver = new P.Driver(() => [ProbeTests.Receiver], _ => fake);
        driver.Pull();
        Assert.True(driver.ConfirmIndependentReadback(new(500)));
        fake.FailReads = true;
        Assert.Throws<IOException>(() => driver.Write(new(1000)));
        Assert.Equal(Access.Read, driver.Access);
        Assert.True(driver.Locked);
        Assert.Null(driver.Current);
        Assert.Equal(Outcome.Locked, driver.Write(new(500)));
        driver.Release();

        var failed = new Fake { FailReads = true };
        using var headset = new H.Driver(() => [ProbeTests.Control], _ => failed);
        Assert.Throws<IOException>(() => headset.Pull());
        Assert.Equal(["read", "dispose"], failed.Calls);
        Assert.Equal(Access.Read, headset.Access);
    }

    [Fact]
    public void AmbiguousOrAbsentDevicesNeverOpen()
    {
        using var driver = new G.Driver(() => [ProbeTests.Pad, ProbeTests.Pad], _ => throw new Exception());
        Assert.Equal(2, driver.Pull().Count);
        Assert.Equal(Access.Read, driver.Access);
        var offline = new G.Driver(() => [], _ => throw new Exception());
        Assert.Empty(offline.Pull());
        offline.Dispose();
        Assert.Throws<ObjectDisposedException>(() => offline.Pull());
    }
}
