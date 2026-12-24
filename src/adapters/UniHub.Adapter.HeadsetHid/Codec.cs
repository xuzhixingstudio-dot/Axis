using System.Buffers.Binary;
using UniHub.Shared;

namespace UniHub.Adapter.HeadsetHid;

// https://github.com/marcinjakubowski/zoneout/blob/master/SPECS.md
// https://github.com/penguinwokrs/openinzone/blob/main/docs/PROTOCOL.md
public static class Codec
{
    public const int Length = 64;

    // HeadsetControl sony_inzone_protocol.hpp, EID_BATTERY_INFO.
    // TIDs 0 and 1 are reserved to avoid matching unsolicited notifications.
    public static byte[] BatteryQuery(ushort transaction) => Get(4, transaction);

    public static bool IsBatteryQuery(ReadOnlySpan<byte> frame) =>
        frame.Length == Length && BinaryPrimitives.ReadUInt16LittleEndian(frame[11..]) is >= 2 and var tid
        && frame.SequenceEqual(BatteryQuery(tid));

    public static Battery BatteryReply(ReadOnlySpan<byte> frame, ushort transaction)
    {
        if (transaction < 2 || !ValidFrame(frame) || frame[9] != 4 || frame[10] != 0x10 ||
            BinaryPrimitives.ReadUInt16LittleEndian(frame[11..]) != transaction)
            throw new InvalidDataException("Unmatched H9 II battery reply.");
        return DecodeBattery(frame);
    }

    private static byte Sum(ReadOnlySpan<byte> data)
    {
        int sum = 0;
        foreach (byte b in data) sum += b;
        return (byte)(sum & 255);
    }

    private static bool SupportsQuery(byte id) => id is 1 or 4 or 8 or 0x22 or 0x23 or 0x41;

    internal static byte[] Get(byte id, ushort tid)
    {
        if (!SupportsQuery(id)) throw new ArgumentOutOfRangeException(nameof(id));
        return Frame(id, tid, [], get: true);
    }

    private static bool SupportedSetting(byte id, ReadOnlySpan<byte> data) => id switch
    {
        0x41 => data is [<= 2, <= 20, 255, <= 1],
        0x23 => data is [<= 10, 255],
        0x22 => data is [var balance] && IsBalanceValue(balance),
        0x81 => data.Length == 2 && data[0] == data[1] && IsTimerValue(data[0]),
        _ => false
    };

    // Keep raw block edits limited to ANC and sidetone. Balance and timer use typed encoders.
    internal static byte[] Set(byte id, ushort tid, ReadOnlySpan<byte> data)
    {
        if (id is not (0x41 or 0x23) || !SupportedSetting(id, data))
            throw new InvalidDataException("Unsupported H9 II setting.");
        return Frame(id, tid, data);
    }

    public static bool DecodeLink(ReadOnlySpan<byte> frame)
    {
        var data = Payload(frame);
        if (frame[2] != 4 || frame[9] != 1 || data is not [<= 1])
            throw new InvalidDataException("Unknown 2.4 GHz status.");
        return data[0] == 1;
    }

    public static byte[] EncodeSidetone(int level, ushort transaction)
    {
        if (level is < 0 or > 10) throw new ArgumentOutOfRangeException(nameof(level));
        return Set(0x23, transaction, [(byte)level, 255]);
    }

    public static int DecodeSidetone(ReadOnlySpan<byte> frame)
    {
        var data = Payload(frame);
        if (frame[9] != 0x23 || data is not [<= 10, 255])
            throw new InvalidDataException("Unsupported sidetone scale.");
        return data[0];
    }

    public static bool IsTimerValue(int minutes) => minutes is 0 or 5 or 15 or 30 or 60 or 180;

    // HeadsetControl setSonyInactiveTime(..., h9ii_format: true). H9 uses a different payload.
    public static byte[] EncodeAutoPowerOff(int minutes, ushort transaction)
    {
        if (!IsTimerValue(minutes)) throw new ArgumentOutOfRangeException(nameof(minutes));
        return Frame(0x81, transaction, [(byte)minutes, (byte)minutes]);
    }

    // H9 II system status (ZoneOut Req 8) reports minutes at absolute offset 18.
    public static int DecodeAutoPowerOff(ReadOnlySpan<byte> frame)
    {
        var data = Payload(frame);
        if (frame[2] != 4 || frame[9] != 8 || data.Length < 12 || !IsTimerValue(data[5]))
            throw new InvalidDataException("Unsupported H9 II power timer.");
        return data[5];
    }

    private static byte[] Frame(byte command, ushort transaction, ReadOnlySpan<byte> data, bool sample = false, bool get = false)
    {
        if (!sample && transaction < 2) throw new ArgumentOutOfRangeException(nameof(transaction));
        var frame = new byte[Length];
        frame[0] = 2;
        frame[1] = (byte)(12 + data.Length);
        frame[2] = (byte)(sample ? 4 : 1);
        frame[3] = (byte)(sample ? 0xFF : 0);
        frame[4] = (byte)(sample ? frame[1] - 3 : 0xFC);
        frame[5] = (byte)(sample ? 0 : frame[1] - 4);
        frame[6] = 0x96;
        frame[7] = 0xC3;
        frame[8] = (byte)(sample ? 0x14 : command == 1 ? 0x21 : 0x41);
        frame[9] = command;
        frame[10] = (byte)(sample ? 0x10 : get ? 1 : 2);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(11), transaction);
        data.CopyTo(frame.AsSpan(13));
        int end = frame[1] + 1;
        frame[end] = Sum(frame.AsSpan()[(sample ? 5 : 6)..end]);
        return frame;
    }

    public static bool ValidFrame(ReadOnlySpan<byte> frame)
    {
        if (frame.Length != Length || frame[0] != 2 || frame[1] is < 12 or > 62 ||
            frame[6] != 0x96 || frame[7] != 0xC3) return false;
        if (frame[2] == 1 && frame[10] == 1)
            return SupportsQuery(frame[9]) &&
                BinaryPrimitives.ReadUInt16LittleEndian(frame[11..]) is >= 2 and var tid &&
                frame.SequenceEqual(Get(frame[9], tid));
        bool header = frame[2] switch
        {
            4 => frame[3] == 0xFF && frame[4] == frame[1] - 3 && frame[5] == 0 &&
                 frame[8] == (frame[9] == 1 ? 0x12 : 0x14) && frame[10] is 0x10 or 0x20 or 0xA0,
            1 => frame[3] == 0 && frame[4] == 0xFC && frame[5] == frame[1] - 4 &&
                 frame[8] == 0x41 && frame[10] == 2 && BinaryPrimitives.ReadUInt16LittleEndian(frame[11..]) >= 2 &&
                 SupportedSetting(frame[9], frame.Slice(13, frame[1] - 12)),
            _ => false
        };
        int end = frame[1] + 1;
        return header && Sum(frame[(frame[2] == 4 ? 5 : 6)..end]) == frame[end] &&
            // Reference's receiver leaves nonzero data after the checksum. Never parse that padding.
            (frame[2] == 4 || frame[(end + 1)..].IndexOfAnyExcept((byte)0) < 0);
    }

    private static ReadOnlySpan<byte> Payload(ReadOnlySpan<byte> frame)
    {
        if (!ValidFrame(frame)) throw new InvalidDataException("Invalid INZONE header or checksum.");
        return frame.Slice(13, frame[1] - 12);
    }

    public static byte[] EncodeBatterySample(Battery battery, ushort transaction = 0)
    {
        if (battery.Percent is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(battery));
        return Frame(4, transaction, [(byte)(battery.Charging ? 1 : 0), (byte)battery.Percent], true);
    }

    public static Battery DecodeBattery(ReadOnlySpan<byte> frame)
    {
        var data = Payload(frame);
        int offset = frame[9] switch { 4 when data.Length == 2 => 0, 6 when data.Length >= 8 => 1, _ => -1 };
        if (frame[2] != 4 || offset < 0 || data[offset] > 1 || data[offset + 1] > 100)
            throw new InvalidDataException("No valid H9 II battery status.");
        return new(data[offset + 1], data[offset] == 1);
    }

    internal static byte ModeByte(AncMode mode) => mode switch
    {
        AncMode.Off => 0, AncMode.NoiseCancel => 1, AncMode.Ambient => 2,
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    public static byte[] EncodeAnc(AncMode mode, ushort transaction) =>
        Set(0x41, transaction, [ModeByte(mode), 20, 255, 0]);

    public static AncMode DecodeAnc(ReadOnlySpan<byte> frame)
    {
        var data = Payload(frame);
        byte value = frame[9] switch
        {
            7 when frame[2] == 4 && data.Length >= 7 => data[3],
            0x41 when frame[2] == 4 && data.Length == 1 => data[0],
            0x41 when data.Length == 4 && data[1] <= 20 && data[2] == 255 && data[3] <= 1 => data[0],
            _ => throw new InvalidDataException("No ANC data.")
        };
        return value switch
        {
            0 => AncMode.Off, 1 => AncMode.NoiseCancel, 2 => AncMode.Ambient,
            _ => throw new InvalidDataException("Unknown ANC mode.")
        };
    }

    // Balance uses the native 0..100 scale, neutral at 50.
    public const int BalanceStep = 10;
    public static bool IsBalanceValue(int balance) => balance is >= 0 and <= 100 && balance % BalanceStep == 0;

    public static byte[] EncodeBalance(int balance, ushort transaction)
    {
        if (!IsBalanceValue(balance)) throw new ArgumentOutOfRangeException(nameof(balance));
        return Frame(0x22, transaction, [(byte)balance]);
    }

    public static int DecodeBalance(ReadOnlySpan<byte> frame)
    {
        var data = Payload(frame);
        return frame[9] switch
        {
            0x22 when data.Length == 1 && data[0] <= 100 => data[0],
            6 when frame[2] == 4 && data.Length >= 8 && data[6] <= 100 => data[6],
            _ => throw new InvalidDataException("No valid game/chat balance.")
        };
    }

    // Host-side EQ model, NOT a vendor command. Ten signed dB gains, version and sum.
    public static byte[] EncodeEqModel(ReadOnlySpan<int> gains)
    {
        if (gains.Length != 10) throw new ArgumentException("Expected ten bands.", nameof(gains));
        byte[] model = new byte[12];
        model[0] = 1;
        for (int i = 0; i < gains.Length; i++)
        {
            if (gains[i] is < -12 or > 12) throw new ArgumentOutOfRangeException(nameof(gains));
            model[i + 1] = unchecked((byte)gains[i]);
        }
        model[11] = Sum(model.AsSpan(0, 11));
        return model;
    }

    public static int[] DecodeEqModel(ReadOnlySpan<byte> model)
    {
        if (model.Length != 12 || model[0] != 1 || Sum(model[..11]) != model[11])
            throw new InvalidDataException("Invalid EQ model.");
        int[] gains = new int[10];
        for (int i = 0; i < gains.Length; i++)
        {
            gains[i] = unchecked((sbyte)model[i + 1]);
            if (gains[i] is < -12 or > 12) throw new InvalidDataException("Invalid EQ gain.");
        }
        return gains;
    }
}
