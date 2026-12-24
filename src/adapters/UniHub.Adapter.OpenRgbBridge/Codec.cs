using System.Buffers.Binary;

namespace UniHub.Adapter.OpenRgbBridge;

public readonly record struct Header(uint DeviceId, uint PacketId, uint PayloadSize);

public static class Codec
{
    public const int HeaderSize = 16;
    public const uint ControllerCount = 0;
    internal const uint Controller = 1, Version = 40, Protocol = 3;
    internal const int MaxLeds = 4096;

    // https://github.com/CalcProgrammer1/OpenRGB/blob/master/Documentation/OpenRGBSDK.md
    internal static byte[] Query(uint device, uint packet) =>
        [.. Encode(new(device, packet, 4)), (byte)Protocol, 0, 0, 0];

    public static byte[] SetCustomMode(uint device) => Encode(new(device, 1100, 0));

    public static byte[] UpdateLeds(uint device, int count, uint rgb)
    {
        if (count is < 1 or > MaxLeds) throw new ArgumentOutOfRangeException(nameof(count));
        if (rgb > 0xFFFFFF) throw new ArgumentOutOfRangeException(nameof(rgb));
        return UpdateLeds(device, Enumerable.Repeat(rgb, count).ToArray());
    }

    internal static byte[] UpdateLeds(uint device, uint[] colors)
    {
        int size = 6 + 4 * colors.Length;
        var frame = new byte[HeaderSize + size];
        Encode(new(device, 1050, (uint)size)).CopyTo(frame, 0);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(16), size);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(20), checked((ushort)colors.Length));
        int pos = 22;
        foreach (uint rgb in colors)
        {
            frame[pos++] = (byte)(rgb >> 16);
            frame[pos++] = (byte)(rgb >> 8);
            frame[pos++] = (byte)rgb;
            pos++;
        }
        return frame;
    }

    // Replay only a validated, previously observed mode. Never use persistent SaveMode.
    internal static byte[] RestoreMode(ControllerData original)
    {
        int size = 8 + original.Mode.Length;
        var frame = new byte[HeaderSize + size];
        Encode(new(original.Target.Index, 1101, (uint)size)).CopyTo(frame, 0);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(16), size);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(20), original.Active);
        original.Mode.CopyTo(frame, 24);
        return frame;
    }

    public static byte[] Encode(Header header)
    {
        var buffer = new byte[HeaderSize];
        "ORGB"u8.CopyTo(buffer);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(4), header.DeviceId);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(8), header.PacketId);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(12), header.PayloadSize);
        return buffer;
    }

    public static Header Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != HeaderSize || !bytes[..4].SequenceEqual("ORGB"u8))
            throw new InvalidDataException("Invalid ORGB header.");
        return new(BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]),
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]),
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[12..]));
    }
}
