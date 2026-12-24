using System.Buffers.Binary;

namespace UniHub.Adapter.QmkVia;

public enum LightingKind { None, RgbLight, RgbMatrix }
internal enum Field : byte { Brightness = 1, Mode, Speed, Color }

public readonly record struct Position(byte Layer, byte Row, byte Column);
public readonly record struct Hsv(byte Hue, byte Saturation, byte Value);
public sealed record Lighting(byte Mode, byte Speed, Hsv Color)
{
    public int Percent => (Color.Value * 100 + 127) / 255;
}

public static class Codec
{
    public const int PayloadSize = 32;
    public const int ReportSize = PayloadSize + 1;
    internal const int BlockSize = PayloadSize - 4;

    public static byte Brightness(int percent) => percent is >= 0 and <= 100
        ? (byte)((percent * 255 + 50) / 100) : throw new ArgumentOutOfRangeException(nameof(percent));

    public static string KeyName(ushort code) => code switch
    {
        0 => "KC_NO", 1 => "KC_TRNS",
        >= 4 and <= 29 => $"KC_{(char)('A' + code - 4)}",
        >= 30 and <= 39 => $"KC_{(code - 29) % 10}",
        >= 40 and <= 57 => Editing[code - 40],
        >= 58 and <= 69 => $"KC_F{code - 57}",
        >= 70 and <= 82 => Navigation[code - 70],
        >= 83 and <= 101 => Keypad[code - 83],
        >= 104 and <= 115 => $"KC_F{code - 91}",
        >= 224 and <= 231 => Modifiers[code - 224],
        _ when ModifiedKey(code) => $"{Modifiers[ModifierIndex(code)][3..]}({KeyName((byte)code)})",
        _ => $"0x{code:X4}"
    };

    private static readonly string[] Editing = ["KC_ENT", "KC_ESC", "KC_BSPC", "KC_TAB", "KC_SPC",
        "KC_MINS", "KC_EQL", "KC_LBRC", "KC_RBRC", "KC_BSLS", "KC_NUHS", "KC_SCLN", "KC_QUOT",
        "KC_GRV", "KC_COMM", "KC_DOT", "KC_SLSH", "KC_CAPS"];
    private static readonly string[] Navigation = ["KC_PSCR", "KC_SCRL", "KC_PAUS", "KC_INS",
        "KC_HOME", "KC_PGUP", "KC_DEL", "KC_END", "KC_PGDN", "KC_RGHT", "KC_LEFT", "KC_DOWN", "KC_UP"];
    private static readonly string[] Keypad = ["KC_NUM", "KC_PSLS", "KC_PAST", "KC_PMNS", "KC_PPLS", "KC_PENT",
        "KC_P1", "KC_P2", "KC_P3", "KC_P4", "KC_P5", "KC_P6", "KC_P7", "KC_P8", "KC_P9", "KC_P0",
        "KC_PDOT", "KC_NUBS", "KC_APP"];
    private static readonly string[] Modifiers = ["KC_LCTL", "KC_LSFT", "KC_LALT", "KC_LGUI",
        "KC_RCTL", "KC_RSFT", "KC_RALT", "KC_RGUI"];

    // Unknown 16-bit codes round-trip on reads only. Never bind QK_BOOT, EE_CLR or macros.
    public static bool CanBind(ushort code) => code is 0 or 1 or >= 224 and <= 231 ||
        BasicKey(code) || ModifiedKey(code);

    private static bool BasicKey(ushort code) => code is >= 4 and <= 101 or >= 104 and <= 115;
    private static bool ModifiedKey(ushort code) => ModifierIndex(code) >= 0 && BasicKey((byte)code);
    private static int ModifierIndex(ushort code) => (code >> 8) switch
    {
        0x01 => 0, 0x02 => 1, 0x04 => 2, 0x08 => 3,
        0x11 => 4, 0x12 => 5, 0x14 => 6, 0x18 => 7, _ => -1
    };

    internal static byte[] Version() => Frame(0x01);
    internal static byte[] Layers() => Frame(0x11);
    internal static byte[] Key(Position p) => Frame(0x04, p.Layer, p.Row, p.Column);
    internal static byte[] Bind(Position p, ushort code) =>
        Frame(0x05, p.Layer, p.Row, p.Column, (byte)(code >> 8), (byte)code);
    internal static byte[] Block(int offset, int size) =>
        Frame(0x12, checked((byte)(offset >> 8)), (byte)offset, checked((byte)size));

    // Generic construction cannot issue any lighting command, reset or jump.
    internal static byte[] Frame(params ReadOnlySpan<byte> data)
    {
        var payload = new byte[PayloadSize];
        data.CopyTo(payload);
        Validate(payload);
        return payload;
    }

    private static int LightHeader(ushort version, LightingKind kind, Field field, Span<byte> header)
    {
        if (kind is not (LightingKind.RgbLight or LightingKind.RgbMatrix) ||
            !Enum.IsDefined(field) || version is < 9 or > 12)
            throw new InvalidDataException("未确认 VIA 灯光协议。");
        if (version <= 10)
        {
            header[1] = (byte)(0x7F + (int)field);
            return 2;
        }
        header[1] = kind == LightingKind.RgbMatrix ? (byte)3 : (byte)2;
        header[2] = (byte)field;
        return 3;
    }

    internal static byte[] Light(ushort version, LightingKind kind, Field field, Lighting? target = null)
    {
        var payload = new byte[PayloadSize];
        int start = LightHeader(version, kind, field, payload);
        payload[0] = target is null ? (byte)0x08 : (byte)0x07;
        if (target is not null)
        {
            payload[start] = field switch
            {
                Field.Brightness => target.Color.Value,
                Field.Mode => target.Mode,
                Field.Speed => target.Speed,
                _ => target.Color.Hue
            };
            if (field == Field.Color) payload[start + 1] = target.Color.Saturation;
        }
        Validate(payload, version, kind);
        return payload;
    }

    // Return the number of bytes the reply must echo. Check again at the send boundary.
    internal static int Validate(ReadOnlySpan<byte> p, ushort version = 0, LightingKind kind = LightingKind.None)
    {
        if (p.Length != PayloadSize) throw new InvalidDataException("VIA 必须为 32 字节。");
        int length;
        switch (p[0])
        {
            case 0x01 or 0x11 or 0x0C or 0x0D: length = 1; break;
            case 0x04: length = 4; break;
            case 0x05 when CanBind(Word(p[4..])): length = 6; break;
            case 0x0E or 0x0F when version is >= 9 and <= 12 && p[3] is >= 1 and <= BlockSize &&
                Word(p[1..]) + p[3] <= ushort.MaxValue:
                length = p[0] == 0x0E ? 4 : 4 + p[3];
                break;
            case 0x12 when p[3] is >= 2 and <= BlockSize && (p[3] | p[2]) % 2 == 0 &&
                Word(p[1..]) + p[3] <= ushort.MaxValue:
                length = 4;
                break;
            case 0x07 or 0x08:
                var field = version <= 10 ? (Field)(p[1] - 0x7F) : (Field)p[2];
                Span<byte> header = stackalloc byte[3];
                length = LightHeader(version, kind, field, header);
                if (!p[1..length].SequenceEqual(header[1..length]))
                    throw new InvalidDataException("拒绝未知灯光通道。");
                if (p[0] == 0x07) length += field == Field.Color ? 2 : 1;
                break;
            case 0x10: throw new InvalidDataException("禁止宏重置。");
            case 0x0A or 0x0B:
                throw new InvalidDataException("禁止 EEPROM 重置与 Bootloader 跳转。");
            default: throw new InvalidDataException("禁止未批准的 VIA 命令或参数。");
        }
        if (p[length..].ContainsAnyExcept((byte)0)) throw new InvalidDataException("VIA 请求尾部非零。");
        return length;
    }

    internal static byte[] Report(ReadOnlySpan<byte> payload, ushort version, LightingKind kind)
    {
        Validate(payload, version, kind);
        var report = new byte[ReportSize];
        payload.CopyTo(report.AsSpan(1));
        return report;
    }

    internal static byte[] Decode(ReadOnlySpan<byte> request, ReadOnlySpan<byte> response,
        ushort version = 0, LightingKind kind = LightingKind.None)
    {
        int echo = Validate(request, version, kind);
        if (response.Length == ReportSize && response[0] == 0) response = response[1..];
        if (response.Length != PayloadSize || !response.StartsWith(request[..echo]))
            throw new InvalidDataException("VIA 应答长度、报告编号、命令或参数不匹配。");
        return response[echo..].ToArray();
    }

    internal static ushort Word(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt16BigEndian(bytes);

    internal static ushort Protocol(ReadOnlySpan<byte> data)
    {
        ushort version = Word(data);
        return version is >= 9 and <= 12 ? version
            : throw new NotSupportedException($"不支持 VIA v{version}，只支持 v9–v12。");
    }
}
