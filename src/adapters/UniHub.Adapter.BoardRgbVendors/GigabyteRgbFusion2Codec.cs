using System.Buffers.Binary;

namespace UniHub.Adapter.BoardRgbVendors;

public sealed record FusionInfo(byte Product, byte DeviceNumber, string Description, Version Firmware,
    uint ChipId, string BoardOrder, string Strip1Order, string Strip2Order);

public static class GigabyteRgbFusion2Codec
{
    public const int Size = 64;
    internal static byte[] Query() => Report(0x60);

    private static byte[] Report(byte command)
    {
        var result = new byte[Size];
        result[0] = 0xCC;
        result[1] = command;
        return result;
    }

    public static FusionInfo Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length != Size || data[0] != 0xCC || data.Slice(4, 4).IndexOfAnyExcept((byte)0) < 0)
            throw new InvalidDataException("RGB Fusion 设备信息无效。");
        return new(data[1], data[2], Codec.Text(data.Slice(12, 28)),
            new Version(data[4], data[5], data[6], data[7]), BinaryPrimitives.ReadUInt32LittleEndian(data[56..]),
            Order(data[52..]), Order(data[44..]), Order(data[48..]));
    }

    private static string Order(ReadOnlySpan<byte> data)
    {
        byte b = data[0], g = data[1], r = data[2];
        if (data[3] != 0 || b > 2 || g > 2 || r > 2 || b == g || b == r || g == r)
            return "Unknown";
        Span<char> order = stackalloc char[3];
        order[b] = 'B';
        order[g] = 'G';
        order[r] = 'R';
        return new string(order);
    }

    public static Light Normalize(Light light)
    {
        if (light.Mode is not (LightingMode.Static or LightingMode.Off or LightingMode.Pulse
            or LightingMode.Blink or LightingMode.Cycle) || light.LedCount != 0)
            throw new ArgumentOutOfRangeException(nameof(light));
        if (light.Mode == LightingMode.Off) return new(LightingMode.Off, Brightness: 0);
        if (light.Mode == LightingMode.Cycle) light = light with { Red = 0, Green = 0, Blue = 0 };
        return light with
        {
            Brightness = Math.Clamp(light.Brightness, 0, light.Mode == LightingMode.Pulse ? 100 : 255),
            Speed = light.Mode == LightingMode.Static ? 0 : Math.Clamp(light.Speed, 0, 9)
        };
    }

    internal static byte[] Effect(byte zone, Light light)
    {
        if (zone > 7) throw new ArgumentOutOfRangeException(nameof(zone));
        light = Normalize(light);
        var data = Report((byte)(0x20 + zone));
        data[2] = (byte)(1 << zone);
        data[11] = light.Mode switch
        {
            LightingMode.Pulse => 2, LightingMode.Blink => 3, LightingMode.Cycle => 4,
            _ => 1 // Off uses static black at zero brightness.
        };
        data[12] = (byte)light.Brightness;
        data[14] = light.Blue;
        data[15] = light.Green;
        data[16] = light.Red;
        int speed = light.Speed;
        switch (light.Mode)
        {
            case LightingMode.Pulse:
                int fade = speed <= 6 ? 400 + 100 * speed : 1000 + (speed - 6) * 200;
                Periods(fade, fade, 200);
                break;
            case LightingMode.Blink:
                Periods(100, 100, 700 + 200 * speed);
                break;
            case LightingMode.Cycle:
                int period = 300 + speed * 100 + Math.Max(0, speed - 8) * 1300;
                Periods(period, period - 200, 0);
                data[30] = 7;
                break;
        }
        return data;

        void Periods(int rise, int fall, int hold)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(22), (ushort)rise);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(24), (ushort)fall);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(26), (ushort)hold);
        }
    }

    internal static byte[] Apply(byte mask)
    {
        if (mask == 0) throw new ArgumentOutOfRangeException(nameof(mask));
        var data = Report(0x28);
        data[2] = mask;
        return data;
    }
}
