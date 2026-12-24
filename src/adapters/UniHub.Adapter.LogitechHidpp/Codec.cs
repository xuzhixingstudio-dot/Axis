using System.Buffers.Binary;
using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.Adapter.LogitechHidpp;

public enum Error
{
    Unknown, InvalidArgument, InvalidAddress, ResourceError, HostUnavailable, UnknownDevice,
    Unsupported, Busy, OutOfRange, Hardware, NotAllowed, InvalidFeature, InvalidFunction
}

public sealed class ProtocolException(byte format, byte code, Error error)
    : IOException($"HID++ {format:X2}/{code:X2} {error}")
{
    public byte Format => format;
    public byte Code => code;
    public Error Error => error;
}

public enum Charge { Unknown, Discharging, Charging, AlmostFull, Full, Slow, Fault, NotCharging }
public sealed record Power(ushort Feature, int? Percent, int? Millivolts, Charge State, byte Flags)
{
    public Battery? Battery => Percent is int value && State is not (Charge.Unknown or Charge.Fault)
        ? new(value, State is Charge.Charging or Charge.AlmostFull or Charge.Slow) : null;
}

public sealed record Sensor(byte Index, int Current, ImmutableArray<RangeSpec> Choices)
{
    public bool Supports(int value) => Choices.Any(range => range.Contains(value));
}

internal static class Codec
{
    internal const ushort Root = 0, FeatureSet = 1, Name = 5, Status = 0x1000, Voltage = 0x1001,
        Unified = 0x1004, Dpi = 0x2201, Rate = 0x8060, ExtendedRate = 0x8061;

    internal static byte[] Encode(byte device, byte index, byte function, byte software,
        ReadOnlySpan<byte> data, bool useLong)
    {
        if (device is not (0xFF or >= 1 and <= 6) || index is 0x8F or 0xFF ||
            function > 15 || software is 0 or > 15 || data.Length > (useLong ? 16 : 3))
            throw new ArgumentException("Invalid HID++ request.");
        var report = new byte[useLong ? 20 : 7];
        report[0] = useLong ? (byte)0x11 : (byte)0x10;
        report[1] = device;
        report[2] = index;
        report[3] = (byte)((function << 4) | software);
        data.CopyTo(report.AsSpan(4));
        return report;
    }

    // A shared receiver can interleave notifications, other clients and other slots.
    internal static byte[]? Decode(ReadOnlySpan<byte> request, ReadOnlySpan<byte> report)
    {
        if (report is not ([0x10, ..] and { Length: 7 } or [0x11, ..] and { Length: 20 }))
            throw new InvalidDataException("Invalid HID++ report length or ID.");
        if (report[1] != request[1]) return null;
        if (report[2] is 0x8F or 0xFF)
        {
            if (!report.Slice(3, 2).SequenceEqual(request.Slice(2, 2))) return null;
            throw new ProtocolException(report[2], report[5], MapError(report[2], report[5]));
        }
        if (!report.Slice(2, 2).SequenceEqual(request.Slice(2, 2))) return null;
        if (request[2] == 0 && request[3] >> 4 == 1 && request[6] != report[6]) return null;
        return report[4..].ToArray();
    }

    private static Error MapError(byte format, byte code) => format == 0x8F ? code switch
    {
        1 => Error.Unsupported, 2 => Error.InvalidAddress, 3 or 11 => Error.InvalidArgument,
        4 or 10 => Error.HostUnavailable, 7 => Error.Busy, 8 => Error.UnknownDevice,
        9 => Error.ResourceError, _ => Error.Unknown
    } : code switch
    {
        2 => Error.InvalidArgument, 3 => Error.OutOfRange, 4 => Error.Hardware, 5 => Error.NotAllowed,
        6 => Error.InvalidFeature, 7 => Error.InvalidFunction, 8 => Error.Busy, 9 => Error.Unsupported,
        _ => Error.Unknown
    };

    internal static ushort Word(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt16BigEndian(data);

    internal static Power Battery(ushort feature, ReadOnlySpan<byte> data, bool hasPercent = true)
    {
        if (feature == Voltage)
        {
            byte flags = data[2];
            var state = (flags & 0x87) switch
            {
                < 128 => Charge.Discharging, 128 => Charge.Charging, 129 => Charge.Full,
                130 => Charge.NotCharging, _ => Charge.Unknown
            };
            return new(feature, null, Word(data) is 0 or 65535 ? null : Word(data), state, flags);
        }
        if (feature is not (Status or Unified)) throw new ArgumentOutOfRangeException(nameof(feature));
        var charge = data[2] switch
        {
            0 => Charge.Discharging, 1 => Charge.Charging, 2 => Charge.AlmostFull,
            3 => Charge.Full, 4 => Charge.Slow, 5 or 6 => Charge.Fault, _ => Charge.Unknown
        };
        bool valid = hasPercent && data[0] <= 100 && (feature == Unified || data[0] != 0);
        return new(feature, valid ? data[0] : null, null, charge, data[1]);
    }

    internal static int CurrentDpi(byte sensor, ReadOnlySpan<byte> data)
    {
        if (data[0] != sensor) throw new InvalidDataException("Wrong DPI sensor.");
        int value = Word(data[1..]);
        if (value == 0 && data.Length >= 5) value = Word(data[3..]);
        return value != 0 ? value : throw new InvalidDataException("Missing DPI.");
    }

    internal static ImmutableArray<RangeSpec> DpiChoices(byte sensor, ReadOnlySpan<byte> data)
    {
        if (data.Length != 16 || data[0] != sensor)
            throw new InvalidDataException("Expected long DPI list for requested sensor.");
        var result = ImmutableArray.CreateBuilder<RangeSpec>();
        for (int i = 1; i + 1 < data.Length; i += 2)
        {
            int word = Word(data[i..]);
            if (word == 0) break;
            if (word < 0xE000)
            {
                result.Add(new(word, word, 1));
                continue;
            }
            int step = word & 0x1FFF;
            i += 2;
            if (step == 0 || result.Count == 0 || i + 1 >= data.Length || result[^1].Min != result[^1].Max)
                throw new InvalidDataException("Invalid DPI range.");
            int end = Word(data[i..]);
            int start = (int)result[^1].Min;
            if (end <= start || end >= 0xE000 || (end - start) % step != 0)
                throw new InvalidDataException("Invalid DPI bounds.");
            result[^1] = new(start, end, step);
        }
        if (result.Count == 0) throw new InvalidDataException("Empty DPI list.");
        return result.ToImmutable();
    }

    // Legacy bits are periods in ms minus one. Extended bits are zero-based rate codes.
    private static ReadOnlySpan<int> Rates(ushort feature) => feature switch
    {
        Rate => [1000, 500, 0, 250, 0, 0, 0, 125],
        ExtendedRate => [125, 250, 500, 1000, 2000, 4000, 8000],
        _ => throw new ArgumentOutOfRangeException(nameof(feature))
    };

    internal static ImmutableArray<int> RateOptions(ushort feature, ReadOnlySpan<byte> data)
    {
        int mask = feature == Rate ? data[0] : Word(data);
        var rates = Rates(feature);
        var options = ImmutableArray.CreateBuilder<int>();
        for (int i = 0; i < rates.Length; i++)
            if ((mask & (1 << i)) != 0 && rates[i] > 0) options.Add(rates[i]);
        options.Sort();
        return options.ToImmutable();
    }

    internal static int Hertz(ushort feature, byte value)
    {
        var rates = Rates(feature);
        int index = value - (feature == Rate ? 1 : 0);
        return index >= 0 && index < rates.Length && rates[index] != 0
            ? rates[index] : throw new InvalidDataException("Unsupported report period.");
    }

    internal static byte RateCode(ushort feature, int hz)
    {
        int index = Rates(feature).IndexOf(hz);
        if (hz <= 0 || index < 0) throw new ArgumentOutOfRangeException(nameof(hz));
        return (byte)(index + (feature == Rate ? 1 : 0));
    }
}
