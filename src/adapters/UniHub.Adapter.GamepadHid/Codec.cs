using System.Buffers.Binary;
using UniHub.Shared;

namespace UniHub.Adapter.GamepadHid;

public enum ChargeState { Discharging, Charging, Full, VoltageOrTemperatureFault = 10, TemperatureFault, Error = 15 }
public readonly record struct Power(int? Percent, ChargeState State)
{
    public bool Charging => State == ChargeState.Charging;
}

public enum Effect : byte
{
    None = 0, Continuous = 1, Section = 2, Off = 5, Feedback = 0x21, Weapon = 0x25, Vibration = 0x26
}
public readonly record struct Triggers(Effect Left, Effect Right);
public enum ProfileSlot : byte { Triangle = 0x70, Square = 0x73, Cross = 0x76, Circle = 0x79 }
public readonly record struct Profile(ProfileSlot Slot, int LeftDeadZone, int RightDeadZone,
    byte? LeftPaddle, byte? RightPaddle);

// https://github.com/torvalds/linux/blob/master/drivers/hid/hid-playstation.c
// https://github.com/daidr/dualsense-tester/blob/main/src/router/DualSenseEdge/views/_Profile/profile.ts
public static class Codec
{
    private static uint Step(uint crc, byte b)
    {
        crc ^= b;
        for (int i = 0; i < 8; i++)
            crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xEDB88320u);
        return crc;
    }

    public static uint Crc32(ReadOnlySpan<byte> data, byte? prefix = null)
    {
        uint crc = prefix is byte seed ? Step(uint.MaxValue, seed) : uint.MaxValue;
        foreach (byte b in data) crc = Step(crc, b);
        return ~crc;
    }

    private static bool ValidBluetooth(ReadOnlySpan<byte> frame, byte prefix) =>
        frame.Length == 78 && frame[0] == 0x31 &&
        Crc32(frame[..74], prefix) == BinaryPrimitives.ReadUInt32LittleEndian(frame[74..]);

    public static Power DecodeBattery(ReadOnlySpan<byte> frame)
    {
        int offset = frame.Length == 64 && frame[0] == 1 ? 53 :
            ValidBluetooth(frame, 0xA1) ? 54 : throw new InvalidDataException("Invalid input report.");
        int level = frame[offset] & 15;
        var state = (ChargeState)(frame[offset] >> 4);
        if (!Enum.IsDefined(state)) throw new InvalidDataException("Unknown power state.");
        if (state == ChargeState.Full) return new(100, state);
        if (state is not (ChargeState.Charging or ChargeState.Discharging)) return new(null, state);
        if (level > 10) throw new InvalidDataException("Invalid battery level.");
        // Like hid-playstation, use the midpoint of each ten-percent bucket.
        return new(Math.Min(100, level * 10 + 5), state);
    }

    public static byte[] EncodeBatterySample(byte level, ChargeState state, bool bluetooth)
    {
        if (level > 10 || !Enum.IsDefined(state)) throw new ArgumentException("Invalid power state.");
        var frame = new byte[bluetooth ? 78 : 64];
        frame[0] = (byte)(bluetooth ? 0x31 : 1);
        frame[bluetooth ? 54 : 53] = (byte)(((int)state << 4) | level);
        if (bluetooth) BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(74), Crc32(frame.AsSpan(0, 74), 0xA1));
        return frame;
    }

    // Trigger effects are in output reports, not battery reports. Retain ten parameters per side.
    public static byte[] EncodeTriggers(Triggers modes, ReadOnlySpan<byte> left, ReadOnlySpan<byte> right,
        bool bluetooth, byte sequence = 0)
    {
        if (sequence > 15 || left.Length != 10 || right.Length != 10 ||
            !Enum.IsDefined(modes.Left) || !Enum.IsDefined(modes.Right))
            throw new ArgumentException("Invalid trigger parameters.");
        var frame = new byte[bluetooth ? 78 : 63];
        frame[0] = (byte)(bluetooth ? 0x31 : 2);
        if (bluetooth)
        {
            frame[1] = (byte)(sequence << 4);
            frame[2] = 0x10;
        }
        var data = frame.AsSpan(bluetooth ? 3 : 1);
        data[0] = 0x0C;
        data[10] = (byte)modes.Right;
        right.CopyTo(data[11..]);
        data[21] = (byte)modes.Left;
        left.CopyTo(data[22..]);
        if (bluetooth) BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(74), Crc32(frame.AsSpan(0, 74), 0xA2));
        return frame;
    }

    public static Triggers DecodeTriggers(ReadOnlySpan<byte> frame)
    {
        int start = frame.Length is 48 or 63 && frame[0] == 2 ? 1 :
            ValidBluetooth(frame, 0xA2) && frame[2] == 0x10 ? 3 : throw new InvalidDataException("Invalid output.");
        var modes = new Triggers((Effect)frame[start + 21], (Effect)frame[start + 10]);
        if ((frame[start] & 0x0C) != 0x0C || !Enum.IsDefined(modes.Left) || !Enum.IsDefined(modes.Right))
            throw new InvalidDataException("Missing or unknown trigger modes.");
        return modes;
    }

    // Profile body = three 58-byte chunks, excluding each report's two-byte header and transport CRC.
    // The last four body bytes protect the preceding 170 bytes. No identity fields are exported.
    public static Profile DecodeProfileReports(ReadOnlySpan<byte> first, ReadOnlySpan<byte> second,
        ReadOnlySpan<byte> third)
    {
        if (first.Length != 64 || second.Length != 64 || third.Length != 64 ||
            second[0] != first[0] + 1 || third[0] != first[0] + 2 ||
            first[1] != 0 || second[1] != 1 || third[1] != 2)
            throw new InvalidDataException("Wrong profile slot or chunk order.");
        Span<byte> body = stackalloc byte[174];
        first[2..60].CopyTo(body);
        second[2..60].CopyTo(body[58..]);
        third[2..60].CopyTo(body[116..]);
        return DecodeProfileBody((ProfileSlot)first[0], body);
    }

    private static bool ValidTarget(byte? value) => value is null or <= 13 or 16 or 17;

    public static Profile DecodeProfileBody(ProfileSlot slot, ReadOnlySpan<byte> body)
    {
        if (!Enum.IsDefined(slot) || body.Length != 174 || body[0] != 1 ||
            Crc32(body[..170]) != BinaryPrimitives.ReadUInt32LittleEndian(body[170..]))
            throw new InvalidDataException("Invalid Edge profile.");
        byte? left = (body[142] & 0x40) != 0 ? null : body[138];
        byte? right = (body[142] & 0x80) != 0 ? null : body[139];
        if (!ValidTarget(left) || !ValidTarget(right)) throw new InvalidDataException("Invalid paddle mapping.");
        return new(slot, (body[101] * 100 + 127) / 255, (body[110] * 100 + 127) / 255, left, right);
    }

    // Synthetic body for offline replay only. No profile identifiers or device-bound report headers.
    public static byte[] EncodeProfileSample(Profile profile)
    {
        if (!Enum.IsDefined(profile.Slot) || profile.LeftDeadZone is < 0 or > 100 ||
            profile.RightDeadZone is < 0 or > 100 || !ValidTarget(profile.LeftPaddle) || !ValidTarget(profile.RightPaddle))
            throw new ArgumentOutOfRangeException(nameof(profile));
        var body = new byte[174];
        body[0] = 1;
        body[101] = (byte)((profile.LeftDeadZone * 255 + 50) / 100);
        body[110] = (byte)((profile.RightDeadZone * 255 + 50) / 100);
        body[138] = profile.LeftPaddle ?? 0;
        body[139] = profile.RightPaddle ?? 0;
        if (profile.LeftPaddle is null) body[142] |= 0x40;
        if (profile.RightPaddle is null) body[142] |= 0x80;
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(170), Crc32(body.AsSpan(0, 170)));
        return body;
    }
}
