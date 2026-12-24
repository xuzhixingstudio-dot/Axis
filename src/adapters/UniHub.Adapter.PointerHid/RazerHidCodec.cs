using System.Buffers.Binary;

namespace UniHub.Adapter.PointerHid;

// Pure report constructors. No generic opcode, device path, or caller-supplied argument block.
public static class RazerHidCodec
{
    public static byte[] SetDpiXY(int x, int y)
    {
        if (!Codec.ValidDpi(new(x, y))) throw new ArgumentOutOfRangeException(nameof(x));
        byte[] args = new byte[7];
        args[0] = 1; // OpenRazer razer_chroma_misc_set_dpi_xy uses VARSTORE
        BinaryPrimitives.WriteUInt16BigEndian(args.AsSpan(1), (ushort)x);
        BinaryPrimitives.WriteUInt16BigEndian(args.AsSpan(3), (ushort)y);
        return Set(4, 5, args);
    }

    // Legacy Razer codec only. The V4 hardware path uses 00/40 exclusively.
    public static byte[] SetPollRate(int hz) => hz is 125 or 500 or 1000
        ? Set(0, 5, [(byte)(1000 / hz)]) : throw new ArgumentOutOfRangeException(nameof(hz));

    public static byte[] SetPollRate2(int hz) => Codec.Rates.Contains(hz)
        ? Set(0, 0x40, [1, (byte)(8000 / hz)]) : throw new ArgumentOutOfRangeException(nameof(hz));

    private static byte[] Set(byte group, byte command, ReadOnlySpan<byte> args)
    {
        var frame = new byte[Codec.FeatureLength];
        frame[2] = RazerHidQuery.Transaction;
        frame[6] = (byte)args.Length;
        frame[7] = group;
        frame[8] = command;
        args.CopyTo(frame.AsSpan(9));
        frame[89] = Codec.Xor(frame);
        return frame;
    }

    internal static byte? Status(ReadOnlySpan<byte> request, ReadOnlySpan<byte> response) =>
        Codec.ValidFrame(response) && response[2] == request[2] &&
        response[7..9].SequenceEqual(request[7..9]) ? response[1] : null;
}
