using UniHub.Adapter.HeadsetHid;

namespace UniHub.Adapter.Peripherals.Tests;

public sealed class H9InzoneParityTests
{
    private sealed class Receiver : MemoryStream
    {
        internal byte[] Block = [1, 7, 255, 1];
        internal bool Ignore, Unstable, Linked = true;
        internal List<byte[]> Sent = [];
        private byte[] frame = [];

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default)
        {
            var tx = buffer.ToArray();
            Assert.True(Codec.ValidFrame(tx));
            Sent.Add(tx);
            bool set = tx[10] == 2;
            if (set)
            {
                Assert.Equal(0x41, tx[9]);
                if (!Ignore) Block = tx[13..17];
            }
            if (tx[9] == 0x41 && Unstable) Block[3] ^= 1;
            byte[] data = tx[9] switch
            {
                1 => [(byte)(Linked ? 1 : 0)], 4 => [0, 88], 0x22 => [50], 0x23 => [4, 255],
                0x41 => Block, _ => throw new InvalidOperationException()
            };
            frame = new byte[64];
            byte[] header = [2, (byte)(12 + data.Length), 4, 255, (byte)(9 + data.Length), 0, 150, 195,
                (byte)(tx[9] == 1 ? 0x12 : 0x14), tx[9], (byte)(set ? 0x20 : 0x10), tx[11], tx[12]];
            header.CopyTo(frame, 0);
            data.CopyTo(frame, 13);
            frame[13 + data.Length] = (byte)frame.Skip(5).Sum(v => v);
            return ValueTask.CompletedTask;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            frame.CopyTo(buffer);
            return ValueTask.FromResult(frame.Length);
        }
    }

    private static Driver Open(Receiver r) => new(() => [ProbeTests.Control], _ => new H9Session(r));

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void PartialEditsUseFreshBlockAndIndependentGet(int level)
    {
        var r = new Receiver();
        using var driver = Open(r);
        driver.Pull();
        Assert.Equal(new AmbientSettings(AncMode.NoiseCancel, 7, true), driver.Ambient);
        r.Block = [2, 8, 255, 0];
        Assert.Equal(Outcome.Applied, driver.SetAmbient(level));
        Assert.Equal(new AmbientSettings(AncMode.Ambient, level, false), driver.Ambient);
        Assert.Equal([2, (byte)level, 255, 0], r.Block);
        Assert.Equal([1, 0x41, 0x41, 0x41], r.Sent.TakeLast(4).Select(t => (int)t[9]));
        Assert.Equal([1, 1, 2, 1], r.Sent.TakeLast(4).Select(t => (int)t[10]));
        Assert.Equal(Outcome.Applied, driver.SetAmbient(voiceFocus: true));
        Assert.Equal([2, (byte)level, 255, 1], r.Block);
        Assert.Equal(Outcome.Applied, driver.SetAmbient(7, true, AncMode.NoiseCancel));
        Assert.Equal([1, 7, 255, 1], r.Block);
        driver.Release();
        Assert.Null(driver.Ambient);
    }

    [Fact]
    public void NoWritesOnDisconnectedOrInvalidInput()
    {
        var r = new Receiver { Linked = false };
        using var driver = Open(r);
        driver.Pull(true);
        Assert.Null(driver.Ambient);
        Assert.Equal(Outcome.Locked, driver.SetAmbient(1));
        Assert.Equal(Outcome.Invalid, driver.SetAmbient());
        Assert.Equal(Outcome.Invalid, driver.SetAmbient(0));
        Assert.Equal(Outcome.Invalid, driver.SetAmbient(21));
        Assert.Equal(Outcome.Invalid, driver.SetAmbient(mode: (AncMode)42));
        Assert.Single(r.Sent);
    }

    [Fact]
    public void VoiceMismatchCannotBeClearedByMatchingModeAlone()
    {
        var r = new Receiver { Ignore = true };
        using var driver = Open(r);
        driver.Pull();
        Assert.Equal(Outcome.ReadbackMismatch, driver.SetAmbient(voiceFocus: false));
        Assert.Contains("实际", driver.Notice);
        Assert.Equal(Outcome.Locked, driver.Write(new(AncMode.Off)));
        r.Unstable = true;
        Assert.False(driver.Revalidate());
        r.Unstable = false;
        Assert.True(driver.Revalidate());
        Assert.Single(r.Sent, t => t[10] == 2);
    }
}
