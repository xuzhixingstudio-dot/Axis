using System.Text.Json;
using UniHub.Adapter.HeadsetHid;

namespace UniHub.Adapter.Peripherals.Tests;

public sealed class H9LiveProtocolTests
{
    [Fact]
    public void ReferenceLinkReplyHasNonzeroPaddingAndNoBatteryReading()
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            "fixtures", "h9-ii-live.json")));
        var observations = doc.RootElement.GetProperty("observations");
        foreach (var frame in observations[0].GetProperty("frames").EnumerateArray())
        {
            Assert.True(Codec.ValidFrame(Convert.FromHexString(frame.GetProperty("tx").GetString()!)));
            Assert.Equal(JsonValueKind.Null, frame.GetProperty("rx").ValueKind);
        }
        var link = observations[1].GetProperty("frames")[0];
        Assert.Equal(Codec.Get(1, 0x5920), Convert.FromHexString(link.GetProperty("tx").GetString()!));
        var report = Enumerable.Repeat((byte)0xa5, 64).ToArray();
        Convert.FromHexString(link.GetProperty("rx").GetString()!).CopyTo(report, 0);
        Assert.True(Codec.ValidFrame(report));
        Assert.Equal(0, report[13]);
        report[8] = 0x14;
        report[14] += 2;
        Assert.False(Codec.ValidFrame(report));
    }

    private sealed class Peer : MemoryStream
    {
        internal bool Linked = true, Ignore, Stale, UnexpectedTone;
        internal byte? Silent;
        internal byte[] Ambient = [1, 7, 255, 1];
        internal byte Tone = 5;
        internal List<byte[]> Sent = [];
        private readonly Queue<byte[]> replies = new();

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var command = buffer.ToArray();
            Assert.True(Codec.ValidFrame(command));
            Sent.Add(command);
            byte id = command[9];
            if (id == Silent) return ValueTask.CompletedTask;
            bool set = command[10] == 2;
            if (set && !Ignore)
            {
                if (id == 0x41) Ambient = command[13..17];
                else if (id == 0x23) Tone = command[13];
                else throw new InvalidOperationException();
            }
            byte[] data = id switch
            {
                1 => [(byte)(Linked ? 1 : 0)],
                4 => [1, 79],
                0x41 => Ambient,
                0x23 => [Tone, (byte)(UnexpectedTone ? 50 : 255)],
                0x22 => [40],
                _ => throw new InvalidOperationException()
            };
            byte[] reply = new byte[64];
            byte[] prefix = [2, (byte)(12 + data.Length), 4, 255, (byte)(9 + data.Length), 0, 150, 195,
                (byte)(id == 1 ? 18 : 20), id, (byte)(set ? 32 : 16), command[11], command[12]];
            prefix.CopyTo(reply, 0);
            data.CopyTo(reply, 13);
            reply[13 + data.Length] = (byte)reply.Skip(5).Sum(x => x);
            if (Stale && id == 4)
            {
                reply[11]++;
                reply[15]++;
            }
            replies.Enqueue(reply);
            return ValueTask.CompletedTask;
        }

        private static async Task<int> WaitForTimeout(CancellationToken token)
        {
            await Task.Delay(Timeout.Infinite, token);
            return 0;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Sent[^1][9] == Silent) return new(WaitForTimeout(cancellationToken));
            if (!replies.TryDequeue(out var frame)) throw new IOException("No response.");
            frame.CopyTo(buffer);
            return ValueTask.FromResult(64);
        }
    }

    private static Driver Open(Peer peer) => new(() => [ProbeTests.Control], _ => new H9Session(peer));

    [Theory]
    [InlineData(1, 1)]
    [InlineData(4, 2)]
    public void SilentHeadsetStopsAtFirstMissingProbe(byte id, int count)
    {
        var peer = new Peer { Silent = id };
        using var driver = Open(peer);
        Assert.Single(driver.Pull(true));
        Assert.Equal(count, peer.Sent.Count);
        Assert.False(driver.Status!.Connected);
        Assert.Contains("待开机", driver.Notice);
        Assert.Equal(Outcome.Locked, driver.SetBalance(40));
        Assert.Equal(Access.Read, driver.TimerAccess);
    }

    [Fact]
    public void ProbeTimeoutCannotUnlockFailedWrite()
    {
        var peer = new Peer { Ignore = true };
        using var driver = new Driver(() => [ProbeTests.Control], _ => new H9Session(peer));
        driver.Pull();
        Assert.Equal(Outcome.ReadbackMismatch, driver.SetSidetone(2));
        peer = new Peer { Silent = 1 };
        driver.Pull();
        peer = new Peer();
        driver.Pull();
        Assert.True(driver.Locked);
        Assert.Equal(Outcome.Locked, driver.SetSidetone(2));
    }

    [Fact]
    public void OfflineDongleNeverUnlocksAndMaintenanceReleases()
    {
        var peer = new Peer { Linked = false };
        using var driver = Open(peer);
        driver.Pull();
        Assert.False(driver.Status!.Connected);
        Assert.Null(driver.Status.Battery);
        Assert.Equal(Outcome.Locked, driver.SetSidetone(3));
        Assert.Equal(Outcome.Locked, driver.Write(new(AncMode.Off)));
        Assert.Single(peer.Sent);
        driver.SetMaintenance(true);
        Assert.False(peer.CanRead);
        driver.Resume();
        Assert.Empty(driver.Pull());
    }

    [Theory]
    [InlineData(AncMode.Ambient, 2)]
    [InlineData(AncMode.Off, 0)]
    [InlineData(AncMode.NoiseCancel, 1)]
    public void PreservesAmbientBlockAndGetsIndependentReadback(AncMode mode, byte wire)
    {
        var peer = new Peer();
        using var driver = Open(peer);
        driver.Pull();
        Assert.Equal(new H9Status(true, new(79, true), new(AncMode.NoiseCancel), 5, 40), driver.Status);
        Assert.All(peer.Sent, q => Assert.Equal(1, q[10]));
        Assert.Equal(Outcome.Applied, driver.Write(new(mode)));
        Assert.Equal([wire, 7, 255, 1], peer.Ambient);
        Assert.Equal(1, peer.Sent[^1][10]);
        Assert.NotEqual(peer.Sent[^1][11], peer.Sent[^2][11]);
        Assert.Equal(Outcome.Applied, driver.SetSidetone(0));
        Assert.Equal(0, driver.Status!.Sidetone);
        Assert.Equal(Outcome.Applied, driver.SetSidetone(10));
        Assert.Equal(10, peer.Tone);
        Assert.Equal(Outcome.Invalid, driver.SetSidetone(11));
    }

    [Fact]
    public void BadOrMissingFieldsNeverBecomeDefaults()
    {
        var peer = new Peer { Stale = true, UnexpectedTone = true, Ambient = [0, 7, 0, 0] };
        using var driver = Open(peer);
        driver.Pull();
        Assert.Null(driver.Status!.Battery);
        Assert.Null(driver.Status.Anc);
        Assert.Null(driver.Status.Sidetone);
        Assert.Equal(40, driver.Status.GameChatRaw);
        Assert.Equal(Outcome.Locked, driver.SetSidetone(1));
        Assert.Throws<InvalidDataException>(() => Codec.Set(0x22, 5, [40]));
        Assert.Throws<InvalidDataException>(() => Codec.Set(0x23, 5, [11, 255]));
        Assert.Throws<ArgumentOutOfRangeException>(() => Codec.Get(0x42, 5));
    }

    [Fact]
    public void MismatchRequiresExplicitVerificationBeforeRetry()
    {
        var peer = new Peer { Ignore = true };
        using var driver = Open(peer);
        driver.Pull();
        Assert.Equal(Outcome.ReadbackMismatch, driver.SetSidetone(0));
        Assert.Equal(Health.Degraded, driver.Health);
        Assert.Equal(Access.Read, driver.SidetoneAccess);
        Assert.Equal(Access.Read, driver.Access);
        Assert.Equal(Outcome.Locked, driver.SetSidetone(0));
        Assert.Single(peer.Sent, q => q[10] == 2);
        peer.Ignore = false;
        Assert.True(driver.Revalidate());
        Assert.Equal(Outcome.Applied, driver.SetSidetone(0));
        peer.Ignore = true;
        Assert.Equal(Outcome.ReadbackMismatch, driver.Write(new(AncMode.Ambient)));
        Assert.Equal(Health.Degraded, driver.Health);
        Assert.Equal(Outcome.Locked, driver.Write(new(AncMode.Off)));
        driver.Pause();
        Assert.False(peer.CanRead);
    }
}
