using System.Buffers.Binary;
using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.Adapter.PointerHid;

public readonly record struct DpiStage(int X, int Y);
public sealed record DpiTable(int ActiveIndex, ImmutableArray<DpiStage> Stages);
public readonly record struct Calibration(int LodMm, bool MotionSync, decimal RotationDeg);
public enum DongleIndicator : byte { Off, Battery, ConnectionQuality, PollingRate, DpiStage }
public readonly record struct DongleIndicators(DongleIndicator First, DongleIndicator Second, DongleIndicator Third);

// V4 report families: https://github.com/openrazer/openrazer/issues/2760
// Windows prepends ID 0 to the 90-byte report. All functions operate on memory only.
public static class Codec
{
    public const int FeatureLength = 91;
    public static ReadOnlySpan<int> Rates => [125, 500, 1000, 2000, 4000, 8000];

    internal static byte Xor(ReadOnlySpan<byte> frame)
    {
        byte result = 0;
        foreach (byte b in frame[3..89]) result ^= b;
        return result;
    }

    public static bool ValidFrame(ReadOnlySpan<byte> frame) =>
        frame.Length == FeatureLength && frame[0] == 0 && frame[90] == 0 &&
        frame[3..6].IndexOfAnyExcept((byte)0) < 0 && frame[6] <= 80 && frame[89] == Xor(frame);

    internal static byte[] Frame(byte group, byte command, ReadOnlySpan<byte> args, byte status = 0)
    {
        var frame = new byte[FeatureLength];
        frame[1] = status;
        frame[2] = 0x1F;
        frame[6] = (byte)args.Length;
        frame[7] = group;
        frame[8] = command;
        args.CopyTo(frame.AsSpan(9));
        frame[89] = Xor(frame);
        return frame;
    }

    private static ReadOnlySpan<byte> Payload(ReadOnlySpan<byte> frame, byte group, byte command,
        int minimum, bool allowSet = false)
    {
        if (!ValidFrame(frame) || frame[7] != group || frame[6] < minimum ||
            !((frame[1] == 2 && frame[8] == command) ||
              (allowSet && frame[1] == 0 && frame[8] == (command & 0x7F))))
            throw new InvalidDataException("Unexpected, incomplete or failed Viper frame.");
        return frame.Slice(9, frame[6]);
    }

    // Synthetic responses for replay. Battery and charging are separate read-only properties.
    public static (byte[] Level, byte[] Charge) EncodeBatterySample(Battery battery)
    {
        if (battery.Percent is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(battery));
        return (Frame(7, 0x80, [0, (byte)((battery.Percent * 255 + 50) / 100)], 2),
            Frame(7, 0x84, [0, (byte)(battery.Charging ? 1 : 0)], 2));
    }

    public static Battery DecodeBattery(ReadOnlySpan<byte> level, ReadOnlySpan<byte> charge)
    {
        var value = Payload(level, 7, 0x80, 2);
        var state = Payload(charge, 7, 0x84, 2);
        if (value.Length != 2 || state.Length != 2 || state[1] > 1)
            throw new InvalidDataException("Invalid battery data.");
        return new((value[1] * 100 + 127) / 255, state[1] == 1);
    }

    public static byte[] EncodePolling(int hz) => RazerHidCodec.SetPollRate2(hz);

    public static int DecodePolling(ReadOnlySpan<byte> frame)
    {
        var args = Payload(frame, 0, 0xC0, 2, true);
        foreach (int hz in Rates)
            if (args.Length == 2 && args[0] == 1 && args[1] == 8000 / hz) return hz;
        throw new InvalidDataException("Unknown polling code.");
    }

    internal static bool ValidDpi(DpiStage stage) =>
        stage is { X: >= 100 and <= 50000, Y: >= 100 and <= 50000 };

    internal static bool ValidTable(DpiTable table) =>
        !table.Stages.IsDefaultOrEmpty && table.Stages.Length <= 5 &&
        (uint)table.ActiveIndex < table.Stages.Length && table.Stages.All(ValidDpi);

    public static byte[] EncodeDpi(DpiTable table)
    {
        if (!ValidTable(table)) throw new ArgumentOutOfRangeException(nameof(table));
        Span<byte> args = new byte[3 + 7 * table.Stages.Length];
        args[0] = 1;
        args[1] = (byte)(table.ActiveIndex + 1);
        args[2] = (byte)table.Stages.Length;
        for (int i = 0; i < table.Stages.Length; i++)
        {
            var entry = args[(3 + i * 7)..];
            entry[0] = (byte)i;
            BinaryPrimitives.WriteUInt16BigEndian(entry[1..], (ushort)table.Stages[i].X);
            BinaryPrimitives.WriteUInt16BigEndian(entry[3..], (ushort)table.Stages[i].Y);
        }
        return Frame(4, 6, args);
    }

    public static DpiTable DecodeDpi(ReadOnlySpan<byte> frame)
    {
        var args = Payload(frame, 4, 0x86, 3, true);
        int count = args[2];
        bool reply = frame[1] == 2;
        int used = 3 + 7 * count;
        if (args[0] != 1 || count is < 1 or > 5 || args[1] < 1 || args[1] > count ||
            args.Length != (reply ? 80 : used) || args[used..].IndexOfAnyExcept((byte)0) >= 0)
            throw new InvalidDataException("Invalid DPI table.");
        var stages = ImmutableArray.CreateBuilder<DpiStage>(count);
        for (int i = 0; i < count; i++)
        {
            var entry = args[(3 + i * 7)..];
            var stage = new DpiStage(BinaryPrimitives.ReadUInt16BigEndian(entry[1..]),
                BinaryPrimitives.ReadUInt16BigEndian(entry[3..]));
            // Synapse writes zero-based indices, the fixed-size GET returns one-based indices.
            if (entry[0] != (reply ? i + 1 : i) || entry[5] != 0 || entry[6] != 0 || !ValidDpi(stage))
                throw new InvalidDataException("Invalid DPI stage.");
            stages.Add(stage);
        }
        return new(args[1] - 1, stages.MoveToImmutable());
    }

    public static byte[] EncodeSleep(int seconds) => ViperV4.SetSleep(seconds);

    public static int DecodeSleep(ReadOnlySpan<byte> frame)
    {
        var args = Payload(frame, 7, 0x83, 2, true);
        int seconds = BinaryPrimitives.ReadUInt16BigEndian(args);
        if (args.Length != 2 || !ViperV4.ValidSleep(seconds)) throw new InvalidDataException("Invalid idle time.");
        return seconds;
    }

    public static byte[] EncodeThreshold(int percent)
    {
        if (percent is < 5 or > 100) throw new ArgumentOutOfRangeException(nameof(percent));
        return Frame(7, 1, [(byte)((percent * 255 + 50) / 100)]);
    }

    public static int DecodeThreshold(ReadOnlySpan<byte> frame)
    {
        var args = Payload(frame, 7, 0x81, 1, true);
        if (args.Length != 1 || args[0] < 13) throw new InvalidDataException("Invalid low-power threshold.");
        return (args[0] * 100 + 127) / 255;
    }

    // 00E6 only, gated on a successful receiver query. OpenRazer documents 02; #2760 observed it in the default only.
    public static byte[] GetIndicators() => Frame(7, 0x95, [0, 0, 0]);

    public static byte[] EncodeIndicators(DongleIndicators indicators)
    {
        static byte Mode(DongleIndicator value) =>
            Enum.IsDefined(value) ? (byte)value : throw new ArgumentOutOfRangeException(nameof(value));
        return Frame(7, 0x15, [Mode(indicators.First), Mode(indicators.Second), Mode(indicators.Third)]);
    }

    public static DongleIndicators DecodeIndicators(ReadOnlySpan<byte> frame)
    {
        var args = Payload(frame, 7, 0x95, 3, true);
        if (args.Length != 3 || args.ContainsAnyExceptInRange((byte)0, (byte)4))
            throw new InvalidDataException("Invalid receiver indicator modes.");
        return new((DongleIndicator)args[0], (DongleIndicator)args[1], (DongleIndicator)args[2]);
    }

    // Local calibration model only. Legacy model, not the V4 Synapse wire format.
    public static byte[] EncodeCalibrationModel(Calibration value)
    {
        decimal angle = value.RotationDeg;
        if (value.LodMm is < 1 or > 3 || angle is < -30 or > 30 || angle * 100 != decimal.Truncate(angle * 100))
            throw new ArgumentOutOfRangeException(nameof(value));
        byte[] model = [(byte)value.LodMm, (byte)(value.MotionSync ? 1 : 0), 0, 0];
        BinaryPrimitives.WriteInt16LittleEndian(model.AsSpan(2), (short)(angle * 100));
        return model;
    }

    public static Calibration DecodeCalibrationModel(ReadOnlySpan<byte> model)
    {
        if (model.Length != 4 || model[0] is < 1 or > 3 || model[1] > 1 ||
            BinaryPrimitives.ReadInt16LittleEndian(model[2..]) is < -3000 or > 3000)
            throw new InvalidDataException("Invalid calibration model.");
        return new(model[0], model[1] == 1, BinaryPrimitives.ReadInt16LittleEndian(model[2..]) / 100m);
    }
}
