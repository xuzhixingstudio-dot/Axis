using System.Buffers.Binary;

namespace UniHub.Adapter.LiveScreenGuard;

public enum Command { LiveFrame = 1, Flash, Bootloader, BootAnimation }

/// <summary>UniHub preview envelope only. No device commands or opaque command payloads.</summary>
public static class Codec
{
    public const int MaxBufferedBytes = 32 * 1024 * 1024;
    public const int HeaderSize = 8;

    internal static int Size(Command command, ushort width, ushort height, int bytes)
    {
        if (command != Command.LiveFrame)
            throw new NotSupportedException("禁止 Flash、Bootloader、开机动画及未知指令。");
        if (width == 0 || height == 0 || (long)width * height * 3 != bytes ||
            bytes > MaxBufferedBytes - HeaderSize)
            throw new InvalidDataException("Invalid or oversized RGB24 frame.");
        return bytes + HeaderSize;
    }

    public static byte[] Encode(Command command, ushort width, ushort height, ReadOnlySpan<byte> rgb24)
    {
        var frame = new byte[Size(command, width, height, rgb24.Length)];
        "LIVE"u8.CopyTo(frame);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4), width);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(6), height);
        rgb24.CopyTo(frame.AsSpan(HeaderSize));
        return frame;
    }

    public static ReadOnlySpan<byte> Decode(ReadOnlySpan<byte> frame, out ushort width, out ushort height)
    {
        if (frame.Length < HeaderSize || !frame[..4].SequenceEqual("LIVE"u8))
            throw new InvalidDataException("Expected a live frame.");
        width = BinaryPrimitives.ReadUInt16LittleEndian(frame[4..]);
        height = BinaryPrimitives.ReadUInt16LittleEndian(frame[6..]);
        Size(Command.LiveFrame, width, height, frame.Length - HeaderSize);
        return frame[HeaderSize..];
    }
}
