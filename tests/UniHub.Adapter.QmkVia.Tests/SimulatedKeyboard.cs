using System.Buffers.Binary;

namespace UniHub.Adapter.QmkVia.Tests;

// Stateful firmware double. It always echoes SET even when the hardware ignores a change.
internal sealed class SimulatedKeyboard : Channel
{
    internal byte Version = 12;
    internal byte SlotCount = 3;
    internal byte[] Macros = new byte[58];
    internal bool CorruptMacroData;
    internal bool CorruptAfterCommit;
    internal byte Layers = 2;
    internal readonly byte[] Map = new byte[320];
    internal readonly byte[] Light = [0, 255, 1, 100, 17, 34];
    internal readonly List<byte[]> Sent = [];
    internal bool IgnoreWrites;
    internal bool Offline;
    internal bool DropAfterSet;
    internal bool BadBlock;
    internal int Closed;
    internal int Opens;
    internal byte[] Commands => Sent.Select(p => p[0]).ToArray();

    internal Driver Connect() => new(new Device(0xCAFE, 0x0001, "fake"), () => { Opens++; return this; });

    protected override byte[] Transfer(byte[] report)
    {
        Assert.Equal(33, report.Length);
        Assert.Equal(0, report[0]);
        if (Offline) throw new IOException("device offline");
        var p = report[1..];
        Sent.Add(p);
        var response = report.ToArray();
        var r = response.AsSpan(1);
        switch (p[0])
        {
            case 1: r[2] = Version; break;
            case 0x0C: r[1] = SlotCount; break;
            case 0x0D: BinaryPrimitives.WriteUInt16BigEndian(r[1..], (ushort)Macros.Length); break;
            case 0x0E or 0x0F:
                int startByte = BinaryPrimitives.ReadUInt16BigEndian(p.AsSpan(1));
                var block = Macros.AsSpan(startByte, p[3]);
                if (p[0] == 0x0E) block.CopyTo(r[4..]);
                else if (!IgnoreWrites)
                {
                    p.AsSpan(4, p[3]).CopyTo(block);
                    if (CorruptMacroData && startByte == 0) Macros[0] ^= 1;
                    if (CorruptAfterCommit && startByte == Macros.Length - 1 && block[0] == 0) Macros[^2] ^= 1;
                    if (DropAfterSet) Offline = true;
                }
                break;
            case 0x11: r[1] = Layers; break;
            case 0x12:
                int offset = BinaryPrimitives.ReadUInt16BigEndian(p.AsSpan(1));
                Map.AsSpan(offset, p[3]).CopyTo(r[4..]);
                if (BadBlock) r[3]++;
                break;
            case 4 or 5:
                int index = ((p[1] * 5 + p[2]) * 16 + p[3]) * 2;
                if (p[0] == 4) Map.AsSpan(index, 2).CopyTo(r[4..]);
                else if (!IgnoreWrites) p.AsSpan(4, 2).CopyTo(Map.AsSpan(index));
                break;
            case 7 or 8:
                int field = Version <= 10 ? p[1] - 127 : p[2];
                int start = Version <= 10 ? 2 : 3;
                int size = field == 4 ? 2 : 1;
                if (p[0] == 8) Light.AsSpan(field, size).CopyTo(r[start..]);
                else if (!IgnoreWrites) p.AsSpan(start, size).CopyTo(Light.AsSpan(field));
                break;
            default: Assert.Fail($"Unexpected opcode {p[0]:X2}"); break;
        }
        if (DropAfterSet && p[0] is 5 or 7) Offline = true;
        return response;
    }

    public override void Dispose() => Closed++;
}
