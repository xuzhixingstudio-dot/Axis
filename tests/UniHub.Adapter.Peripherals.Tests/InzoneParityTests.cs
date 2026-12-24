using System.Buffers.Binary;
using UniHub.Adapter.HeadsetHid;

namespace UniHub.Adapter.Peripherals.Tests;

public sealed class InzoneParityTests
{
    private sealed class Receiver : MemoryStream
    {
        internal bool Linked = true, Ignore, DropReadback, BadAck;
        internal byte Mix = 50, Tone = 4, Timer = 5;
        internal int StaleTimerReads;
        private byte oldTimer;
        internal byte[] Ambient = [1, 8, 255, 1];
        internal readonly List<byte[]> Requests = [];
        private byte[]? response;

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default)
        {
            byte[] tx = buffer.ToArray();
            Assert.True(Codec.ValidFrame(tx));
            Requests.Add(tx);
            bool set = tx[10] == 2;
            byte id = tx[9];
            if (set && !Ignore)
            {
                switch (id)
                {
                    case 0x22: Mix = tx[13]; break;
                    case 0x23: Tone = tx[13]; break;
                    case 0x41: Ambient = tx[13..17]; break;
                    case 0x81: oldTimer = Timer; Timer = tx[13]; break;
                    default: throw new InvalidOperationException();
                }
            }
            byte minutes = Timer;
            if (id == 8 && StaleTimerReads > 0 && Requests.Any(q => q[9] == 0x81))
            {
                minutes = oldTimer;
                StaleTimerReads--;
            }
            byte[] data = id switch
            {
                1 => [(byte)(Linked ? 1 : 0)],
                4 => [1, 72],
                8 => [3, 1, 0, 0, 2, minutes, 0, 0, 1, 1, 0, 1],
                0x22 => [Mix],
                0x23 => [Tone, 255],
                0x41 => Ambient,
                0x81 when set => [Timer, Timer],
                _ => throw new InvalidOperationException()
            };
            response = Reply(id, data, BinaryPrimitives.ReadUInt16LittleEndian(tx.AsSpan(11)),
                set ? (byte)(BadAck ? 0xA0 : 0x20) : (byte)0x10);
            if (!set && DropReadback && Requests.Any(q => q[10] == 2)) response = null;
            return ValueTask.CompletedTask;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            if (response == null) throw new IOException("No further reports.");
            response.CopyTo(buffer);
            response = null;
            return ValueTask.FromResult(64);
        }
    }

    private static byte[] Reply(byte id, byte[] payload, ushort tid = 2, byte kind = 0x10)
    {
        byte[] frame = new byte[64];
        byte[] header = [2, (byte)(12 + payload.Length), 4, 255, (byte)(9 + payload.Length), 0, 0x96, 0xC3,
            (byte)(id == 1 ? 0x12 : 0x14), id, kind];
        header.CopyTo(frame, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(11), tid);
        payload.CopyTo(frame, 13);
        frame[13 + payload.Length] = (byte)frame.Skip(5).Sum(b => b);
        return frame;
    }

    private static Driver Open(params Receiver[] receivers)
    {
        var queue = new Queue<Receiver>(receivers);
        return new(() => [ProbeTests.Control with { Interface = 0 }, ProbeTests.Control with { Interface = 3 },
            ProbeTests.Control with { Page = 0xFF13 }, ProbeTests.Control], endpoint =>
        {
            Assert.Equal(ProbeTests.Control, endpoint);
            return new H9Session(queue.Dequeue());
        });
    }

    [Fact]
    public void DelayedTimerOnlyPollsStatusAndOffGridMixCannotSend()
    {
        var peer = new Receiver { Timer = 15, StaleTimerReads = 2, Mix = 40 };
        using var driver = Open(peer);
        driver.Pull(includeTimer: true);
        Assert.Equal(Outcome.Invalid, driver.SetBalance(41));
        Assert.Throws<ArgumentOutOfRangeException>(() => Codec.EncodeBalance(41, 2));
        Assert.Equal(Outcome.Applied, driver.SetAutoPowerOff(30));
        Assert.Equal(30, driver.Status!.AutoPowerOffMinutes);
        Assert.Single(peer.Requests, q => q[10] == 2);
        Assert.Equal([0x81, 8, 8, 8], peer.Requests.TakeLast(4).Select(q => (int)q[9]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(15)]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(180)]
    public void TimerUsesH9IiDoubleMinutePayloadAndIndependentSystemStatus(int minutes)
    {
        var peer = new Receiver { Timer = (byte)(minutes == 5 ? 0 : 5) };
        using var driver = Open(peer);
        Assert.Single(driver.Pull(includeTimer: true));
        Assert.Equal(Access.ReadWrite, driver.TimerAccess);
        Assert.Equal(Outcome.Applied, driver.SetAutoPowerOff(minutes));
        var tx = Assert.Single(peer.Requests, q => q[10] == 2);
        Assert.Equal(Codec.EncodeAutoPowerOff(minutes, BinaryPrimitives.ReadUInt16LittleEndian(tx.AsSpan(11))), tx);
        Assert.Equal([2, 14, 1, 0, 252, 10, 150, 195, 65, 129, 2], tx[..11]);
        Assert.Equal([(byte)minutes, (byte)minutes], tx[13..15]);
        Assert.Equal((0x1D + tx[11] + tx[12] + 2 * minutes) & 255, tx[15]);
        Assert.Equal([1, 8, 0x81, 8], peer.Requests.TakeLast(4).Select(q => (int)q[9]));
        Assert.Equal(1, peer.Requests[^1][10]);
        Assert.NotEqual(tx[11], peer.Requests[^1][11]);
        Assert.Equal(minutes, driver.Status!.AutoPowerOffMinutes);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(40)]
    [InlineData(100)]
    public void GameChatUsesRawScaleAndReadsBackAfterNotification(int balance)
    {
        var peer = new Receiver();
        using var driver = Open(peer);
        driver.Pull();
        Assert.Equal(new Battery(72, true), driver.Status!.Battery);
        Assert.Equal(Access.ReadWrite, driver.BalanceAccess);
        Assert.Equal(Outcome.Applied, driver.SetBalance(balance));
        Assert.Equal(balance, driver.Status.GameChatRaw);
        Assert.Equal([1, 0x22, 0x22, 0x22], peer.Requests.TakeLast(4).Select(q => (int)q[9]));
        var set = Assert.Single(peer.Requests, q => q[10] == 2);
        Assert.Equal(Codec.EncodeBalance(balance, BinaryPrimitives.ReadUInt16LittleEndian(set.AsSpan(11))), set);
        Assert.Equal(1, peer.Requests[^1][10]);
    }

    [Theory]
    [InlineData(0x81, 0x1E, 0x05)]
    [InlineData(0x81, 7, 7)]
    [InlineData(0x23, 11, 255)]
    [InlineData(0x80, 5, 5)]
    public void RejectsUnverifiedPayloadEvenWithValidChecksum(byte id, byte first, byte second)
    {
        var frame = Codec.EncodeAutoPowerOff(5, 0x8002);
        frame[9] = id;
        frame[13] = first;
        frame[14] = second;
        frame[15] = (byte)frame[6..15].Sum(b => b);
        Assert.False(Codec.ValidFrame(frame));
    }

    [Fact]
    public void UnsupportedOrInvalidSettingsCannotSend()
    {
        var peer = new Receiver { Timer = 7, Mix = 255 };
        using var driver = Open(peer);
        driver.Pull(includeTimer: true);
        Assert.Null(driver.Status!.AutoPowerOffMinutes);
        Assert.Null(driver.Status.GameChatRaw);
        Assert.Null(driver.Status.TenBandEqPreset);
        Assert.Null(driver.Status.SpatialAudioEnabled);
        Assert.Equal(Outcome.Locked, driver.SetAutoPowerOff(5));
        Assert.Equal(Outcome.Locked, driver.SetBalance(0));
        Assert.Equal(Outcome.Invalid, driver.SetAutoPowerOff(16));
        Assert.Equal(Outcome.Invalid, driver.SetBalance(-1));
        Assert.Equal(Outcome.Invalid, driver.SetBalance(101));
        Assert.Equal(Outcome.Invalid, driver.SetSidetoneEnabled(true, 0));
        Assert.All(peer.Requests, r => Assert.Equal(1, r[10]));
        Assert.Throws<ArgumentOutOfRangeException>(() => Codec.EncodeAutoPowerOff(256, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => Codec.EncodeSidetone(11, 3));
        Assert.Throws<InvalidDataException>(() => Codec.DecodeAutoPowerOff(Reply(8, [0, 0, 0, 0, 0, 5])));
        Assert.Throws<InvalidDataException>(() => Codec.DecodeLink(Reply(1, [2])));
        Assert.Throws<InvalidDataException>(() => Codec.DecodeSidetone(Reply(0x23, [1, 50])));
        Assert.Throws<InvalidDataException>(() => Codec.DecodeBattery(Reply(4, [0, 255])));
        Assert.Throws<InvalidDataException>(() => Codec.DecodeBattery(Reply(4, [1])));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FaultedFieldMustBeReadBeforeManualRetry(bool timer)
    {
        var peer = new Receiver { Ignore = true };
        using var driver = Open(peer);
        driver.Pull(includeTimer: true);
        Outcome Submit() => timer ? driver.SetAutoPowerOff(30) : driver.SetBalance(30);
        Assert.Equal(Outcome.ReadbackMismatch, Submit());
        Assert.Contains("目标 30", driver.Notice);
        Assert.Contains(timer ? "实际 5。" : "实际 50。", driver.Notice);
        Assert.Equal(Outcome.Locked, Submit());
        if (timer) peer.Timer = 13;
        else peer.Mix = 255;
        Assert.False(driver.Revalidate());
        peer.Timer = 5;
        peer.Mix = 50;
        peer.Ignore = false;
        Assert.True(driver.Revalidate());
        Assert.Single(peer.Requests, q => q[10] == 2);
        Assert.Null(driver.Notice);
        Assert.Equal(Outcome.Applied, Submit());
        Assert.Equal(2, peer.Requests.Count(q => q[10] == 2));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ActiveNotificationsAndMissingGetAreNeverProofOfSuccess(bool badAck)
    {
        var peer = new Receiver { BadAck = badAck, DropReadback = !badAck };
        using var driver = Open(peer);
        driver.Pull();
        Assert.Equal(Outcome.ReadbackMismatch, driver.SetBalance(80));
        Assert.Contains("实际 未知", driver.Notice);
        Assert.Null(driver.Status);
        Assert.Single(peer.Requests, r => r[10] == 2);
    }

    [Fact]
    public void ReconnectRestoresOnlyAfterFreshPullAndReleaseDisposes()
    {
        var initial = new Receiver { Ignore = true };
        var offline = new Receiver { Linked = false };
        var reconnected = new Receiver();
        using var driver = Open(initial, offline, reconnected);
        driver.Pull(includeTimer: true);
        Assert.Equal(Outcome.ReadbackMismatch, driver.SetBalance(90));
        driver.Pull(includeTimer: true);
        Assert.False(initial.CanRead);
        Assert.Single(offline.Requests);
        Assert.True(driver.Locked);
        Assert.Null(driver.Status!.SidetoneEnabled);
        driver.Pull(includeTimer: true);
        Assert.False(driver.Locked);
        Assert.False(offline.CanRead);
        Assert.All(reconnected.Requests, q => Assert.Equal(1, q[10]));
        Assert.Equal(Outcome.Applied, driver.SetSidetoneEnabled(false));
        Assert.False(driver.Status!.SidetoneEnabled);
        Assert.Equal(Outcome.Applied, driver.SetSidetoneEnabled(true, 8));
        Assert.True(driver.Status.SidetoneEnabled);
        Assert.Equal(8, driver.Status.Sidetone);
        Assert.Equal(Outcome.Applied, driver.Write(new(AncMode.Ambient)));
        Assert.Equal([2, 8, 255, 1], reconnected.Ambient);
        driver.Release();
        Assert.False(reconnected.CanRead);
        Assert.Null(driver.Status);
        Assert.Empty(driver.Pull());
        Assert.Equal(Outcome.Locked, driver.SetBalance(10));
        Assert.Equal(Outcome.Locked, driver.SetAutoPowerOff(15));
    }
}
