using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using UniHub.Adapter.OpenRgbBridge;

namespace UniHub.Adapter.Peripherals.Tests;

public sealed class OpenRgbLightingTests
{
    [Fact]
    public void SdkWireLayoutIsRgbZeroAndIncludesPayloadSize()
    {
        Assert.Equal("4F524742010000004C04000000000000", Convert.ToHexString(Codec.SetCustomMode(1)));
        Assert.Equal("4F524742010000001A0400000E0000000E00000002001234560012345600",
            Convert.ToHexString(Codec.UpdateLeds(1, 2, 0x123456)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Codec.UpdateLeds(1, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Codec.UpdateLeds(1, 4, 0x1000000));
    }

    [Fact]
    public async Task BoardDiscoveryOnlySelectsUniqueMotherboardAndRejectsReassignment()
    {
        var server = new Server();
        var session = await LightingSession.FindBoardAsync(server.Connect, default);
        Assert.NotNull(session);
        Assert.False(Assert.Single(session.Targets).IsMemory);
        Assert.False(session.CanRestore);
        Assert.Empty(server.Writes);
        server.Boards[0].Type = 1;
        Assert.False(await session.BlackoutAsync());
        Assert.Empty(server.Writes);
        Assert.Null(await LightingSession.FindBoardAsync(server.Connect, default));
    }

    private sealed class Board(int index)
    {
        public byte[] Colors = [1, 2, 3, 0, 4, 5, 6, 0];
        public int Mode;
        public bool Renamed;
        public int Type = index == 0 ? 0 : 1;
        public byte[] Description()
        {
            using var stream = new MemoryStream();
            using var w = new BinaryWriter(stream);
            void Text(string value)
            {
                var bytes = Encoding.UTF8.GetBytes(value + "\0");
                w.Write((ushort)bytes.Length);
                w.Write(bytes);
            }
            w.Write(0);
            w.Write(Type);
            Text(Renamed ? "Different" : index == 0 ? "MSI Mystic Light" : $"DDR5 {index}");
            Text(index == 0 ? "MSI" : "RAM");
            Text("SDK"); Text("v1"); Text(""); Text($"slot{index}");
            w.Write((ushort)2);
            w.Write(Mode);
            foreach (var label in new[] { "Rainbow", "Direct" })
            {
                Text(label);
                w.Write(new byte[44]);
                w.Write(label == "Direct" ? 1 : 0);
                w.Write((ushort)0);
            }
            w.Write((ushort)1);
            Text("zone"); w.Write(0); w.Write(2); w.Write(2); w.Write(2); w.Write((ushort)0);
            w.Write((ushort)2);
            Text("a"); w.Write(1);
            Text("b"); w.Write(2);
            w.Write((ushort)2);
            w.Write(Colors);
            stream.Position = 0;
            w.Write((int)stream.Length);
            return stream.ToArray();
        }
    }

    private sealed class Server
    {
        public Board[] Boards = Enumerable.Range(0, 5).Select(i => new Board(i)).ToArray();
        public List<uint> Writes = [];
        public bool IgnoreColors, CorruptSize;
        public ValueTask<Stream> Connect(CancellationToken token) => new(new Duplex(this));

        private sealed class Duplex(Server peer) : MemoryStream
        {
            private readonly Queue<byte> replies = new();
            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
            {
                int count = Math.Min(3, Math.Min(replies.Count, buffer.Length));
                for (int i = 0; i < count; i++) buffer.Span[i] = replies.Dequeue();
                return ValueTask.FromResult(count);
            }

            public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default)
            {
                var frame = buffer.Span;
                var header = Codec.Decode(frame[..16]);
                Assert.Equal((uint)frame.Length - 16, header.PayloadSize);
                var board = peer.Boards[header.DeviceId];
                void Reply(byte[] data)
                {
                    foreach (byte b in Codec.Encode(header with { PayloadSize = (uint)data.Length })) replies.Enqueue(b);
                    foreach (byte b in data) replies.Enqueue(b);
                }
                if (header.PacketId is 1 or 40) Assert.Equal(3, BinaryPrimitives.ReadInt32LittleEndian(frame[16..]));
                switch (header.PacketId)
                {
                    case 40: Reply([5, 0, 0, 0]); break;
                    case 0: Reply(BitConverter.GetBytes(peer.Boards.Length)); break;
                    case 1:
                        var data = board.Description();
                        if (peer.CorruptSize) data[0]++;
                        Reply(data);
                        break;
                    case 1100:
                        peer.Writes.Add(1100);
                        board.Mode = 1;
                        break;
                    case 1050:
                        peer.Writes.Add(1050);
                        Assert.Equal(1, board.Mode);
                        Assert.Equal(2, BinaryPrimitives.ReadUInt16LittleEndian(frame[20..]));
                        if (!peer.IgnoreColors) board.Colors = frame[22..].ToArray();
                        break;
                    case 1101:
                        peer.Writes.Add(1101);
                        Assert.Equal(0, BinaryPrimitives.ReadInt32LittleEndian(frame[20..]));
                        Assert.Equal("Rainbow", Encoding.UTF8.GetString(frame.Slice(26, 7)));
                        board.Mode = 0;
                        break;
                    default: throw new Xunit.Sdk.XunitException("Unexpected SDK command.");
                }
                return ValueTask.CompletedTask;
            }
        }
    }

    [Fact]
    public async Task GenericBoardAndDualChannelSdkWritesAreIndependentAndRestorable()
    {
        var peer = new Server { Boards = [new(0) { Renamed = true }, new(1), new(2)] };
        using var lights = new MsiLighting(new(() => throw new InvalidOperationException()), peer.Connect)
            { UseSdkBoard = true };
        Assert.True(await lights.PullAsync());
        Assert.Equal(2, lights.Memory!.Count);
        Assert.Equal(Outcome.Applied, lights.SetMemory(new(MemoryAction.Static, 0x112233)));
        Assert.Equal(0, peer.Boards[0].Mode);
        Assert.Equal(Outcome.Applied, lights.SetEffect(LightEffect.Static, 0x123456));
        Assert.Equal("1234560012345600", Convert.ToHexString(peer.Boards[0].Colors));
        Assert.Equal("1122330011223300", Convert.ToHexString(peer.Boards[1].Colors));
        Assert.Equal(Outcome.Applied, await lights.RestoreAsync());
        Assert.All(peer.Boards, b => Assert.Equal("0102030004050600", Convert.ToHexString(b.Colors)));
    }

    [Fact]
    public async Task FiveControllersPullColorBlackoutAndRestore()
    {
        var peer = new Server();
        var session = new LightingSession(peer.Connect, 0, 1, 2, 3, 4);
        Assert.False(await session.BlackoutAsync());
        Assert.True(await session.PullAsync());
        Assert.Empty(peer.Writes);
        Assert.Equal(5, session.Targets.Count);
        Assert.True(await session.SetColorAsync(0xAABBCC));
        Assert.All(peer.Boards, b => Assert.Equal("AABBCC00AABBCC00", Convert.ToHexString(b.Colors)));
        Assert.True(await session.BlackoutAsync());
        Assert.All(peer.Boards, b => Assert.All(b.Colors, c => Assert.Equal(0, c)));
        Assert.True(await session.RestoreAsync());
        Assert.All(peer.Boards, b =>
        {
            Assert.Equal(0, b.Mode);
            Assert.Equal("0102030004050600", Convert.ToHexString(b.Colors));
        });
        Assert.Equal(30, peer.Writes.Count);
        Assert.False(await session.RestoreAsync());
    }

    [Fact]
    public async Task FailedReadbackLatchesAndStopsRemainingControllers()
    {
        var peer = new Server { IgnoreColors = true };
        var session = new LightingSession(peer.Connect, 0, 1);
        Assert.True(await session.PullAsync());
        Assert.False(await session.BlackoutAsync());
        Assert.Equal(Health.Degraded, session.Health);
        Assert.True(await session.PullAsync());
        Assert.Equal(Access.Read, session.Access);
        Assert.False(await session.BlackoutAsync());
        Assert.Equal([1100u, 1050u], peer.Writes);
    }

    [Fact]
    public async Task TopologyChangeOrExternalControlPreventsWrite()
    {
        var peer = new Server();
        var session = new LightingSession(peer.Connect, 0, 1);
        Assert.True(await session.PullAsync());
        peer.Boards[1].Renamed = true;
        Assert.False(await session.BlackoutAsync());
        Assert.Empty(peer.Writes);
        Assert.True(await session.PullAsync());
        peer.Boards[0].Colors[0]++;
        Assert.False(await session.SetColorAsync(1));
        Assert.Empty(peer.Writes);
    }

    [Fact]
    public async Task UnsupportedAndMalformedControllersStayReadOnly()
    {
        var peer = new Server { CorruptSize = true };
        var session = new LightingSession(peer.Connect, 0);
        Assert.False(await session.PullAsync());
        peer.CorruptSize = false;
        peer.Boards[0].Type = 2;
        Assert.False(await session.PullAsync());
        Assert.Equal(Access.Read, session.Access);
        Assert.Empty(peer.Writes);
    }

    [Fact]
    public async Task OfflinePausedAndMaintenanceNeverSendColors()
    {
        var session = new LightingSession(_ => throw new SocketException(), 0);
        Assert.False(await session.PullAsync());
        var peer = new Server();
        session = new LightingSession(peer.Connect, 1);
        Assert.True(await session.PullAsync());
        session.SetMaintenance(true);
        session.Resume();
        Assert.False(await session.PullAsync());
        Assert.False(await session.BlackoutAsync());
        Assert.Empty(peer.Writes);
    }
}
