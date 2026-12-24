using System.Buffers.Binary;

namespace UniHub.Adapter.PointerHid;

public enum Query { GetFirmwareVersion, GetBatteryLevel, GetChargingStatus, GetDpiXY, GetPollRate, GetPollRate2 }

public sealed record Reading(Query Query, byte Transaction, byte? Status, int? Value = null, int? Second = null);

public static class RazerHidQuery
{
    internal const byte Transaction = 0x1F;

    // OpenRazer driver/razerchromacommon.c. No arbitrary payload or vendor command input.
    public static byte[] Encode(Query query, byte transaction)
    {
        if (transaction != Transaction) throw new ArgumentOutOfRangeException(nameof(transaction));
        byte[] report = new byte[91];
        report[2] = transaction;
        (int group, int command, int length) = query switch
        {
            Query.GetFirmwareVersion => (0, 0x81, 2),
            Query.GetBatteryLevel => (7, 0x80, 2),
            Query.GetChargingStatus => (7, 0x84, 2),
            Query.GetDpiXY => (4, 0x85, 7),
            Query.GetPollRate => (0, 0x85, 1),
            Query.GetPollRate2 => (0, 0xC0, 1),
            _ => throw new ArgumentOutOfRangeException(nameof(query))
        };
        report[6] = (byte)length;
        report[7] = (byte)group;
        report[8] = (byte)command;
        // V4 GetDpiXY uses NOSTORE (0). GetPollRate2 uses the OpenRazer GET size.
        report[89] = Codec.Xor(report);
        return report;
    }

    public static Reading Decode(Query query, byte transaction, ReadOnlySpan<byte> report)
    {
        return DecodeResponse(query, Encode(query, transaction), report);
    }

    internal static Reading DecodeResponse(Query query, byte[] request, ReadOnlySpan<byte> report)
    {
        byte transaction = request[2];
        if (!Codec.ValidFrame(report) || report[2] != transaction ||
            report[7] != request[7] || report[8] != request[8])
            return new(query, transaction, null);
        var result = new Reading(query, transaction, report[1]);
        // Never treat padding as data. In particular, 00/C0 returns two bytes.
        int size = query == Query.GetPollRate2 ? 2 : request[6];
        if (report[1] != 2 || report[6] != size) return result;
        int a = report[9], b = report[10];
        int x = BinaryPrimitives.ReadUInt16BigEndian(report[10..]);
        int y = BinaryPrimitives.ReadUInt16BigEndian(report[12..]);
        return query switch
        {
            Query.GetFirmwareVersion when a + b > 0 => result with { Value = a, Second = b },
            Query.GetBatteryLevel => result with { Value = (b * 100 + 127) / 255 },
            Query.GetChargingStatus when b <= 1 => result with { Value = b },
            Query.GetDpiXY when a <= 1 && Codec.ValidDpi(new(x, y)) => result with { Value = x, Second = y },
            Query.GetPollRate when a is 1 or 2 or 8 => result with { Value = 1000 / a },
            Query.GetPollRate2 when a <= 1 && b is 1 or 2 or 4 or 8 or 16 or 64 => result with { Value = 8000 / b },
            _ => result
        };
    }
}
