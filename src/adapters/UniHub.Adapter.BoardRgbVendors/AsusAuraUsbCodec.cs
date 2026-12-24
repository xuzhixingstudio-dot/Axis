using System.Buffers.Binary;

namespace UniHub.Adapter.BoardRgbVendors;

public sealed record AuraInfo(string Firmware, byte FixedLeds, byte RgbHeaders, byte AddressableHeaders)
{
    public int FixedChannels => FixedLeds == 0 ? 0 : 1;
    public int ChannelCount => FixedChannels + AddressableHeaders;
}

public static class AsusAuraUsbCodec
{
    public const int Size = 65;
    internal static byte[] FirmwareQuery() => Report(0x82);
    internal static byte[] ConfigQuery() => Report(0xB0);

    private static byte[] Report(byte command)
    {
        var data = new byte[Size];
        data[0] = 0xEC;
        data[1] = command;
        return data;
    }

    public static AuraInfo Decode(ReadOnlySpan<byte> firmware, ReadOnlySpan<byte> config)
    {
        if (firmware.Length != Size || !firmware.StartsWith((ReadOnlySpan<byte>)[0xEC, 0x02]) ||
            config.Length != Size || !config.StartsWith((ReadOnlySpan<byte>)[0xEC, 0x30]))
            throw new InvalidDataException("Aura 固件或配置应答无效。");
        var table = config.Slice(4, 60);
        var info = new AuraInfo(Codec.Text(firmware.Slice(2, 16)), table[0x1B], table[0x1D], table[2]);
        if (info.ChannelCount is 0 or > 16 || info.RgbHeaders > info.FixedLeds)
            throw new InvalidDataException("Aura 通道配置不一致。");
        return info;
    }

    public static Light Normalize(Light light)
    {
        if (light.Mode is not (LightingMode.Static or LightingMode.Pulse or LightingMode.Cycle or
            LightingMode.Rainbow or LightingMode.Off or LightingMode.DirectStatic) ||
            (light.Mode == LightingMode.DirectStatic ? light.LedCount is < 1 or > 255 : light.LedCount != 0))
            throw new ArgumentOutOfRangeException(nameof(light));
        if (light.Mode is LightingMode.Off or LightingMode.Cycle or LightingMode.Rainbow)
            return new(light.Mode);
        int brightness = Math.Clamp(light.Brightness, 0, 255);
        byte Scale(byte c) => (byte)((c * brightness + 127) / 255);
        return new(light.Mode, Scale(light.Red), Scale(light.Green), Scale(light.Blue), LedCount: light.LedCount);
    }

    // OpenRGB's fallback mapping. The host must confirm it for the exact board/firmware.
    public static byte EffectChannel(AuraInfo info, byte zone)
    {
        if (zone >= info.ChannelCount || info.ChannelCount > 16)
            throw new ArgumentOutOfRangeException(nameof(zone));
        if (info.FixedChannels == 0 || !info.Firmware.StartsWith("AULA3-AR32", StringComparison.Ordinal))
            return zone;
        return zone == 0 ? info.AddressableHeaders : (byte)(zone - 1);
    }

    internal static IEnumerable<byte[]> Effect(AuraInfo info, byte zone, Light light)
    {
        light = Normalize(light);
        var effect = Report(0x35);
        effect[2] = EffectChannel(info, zone);
        effect[5] = light.Mode switch
        {
            LightingMode.Off => 0, LightingMode.Static => 1, LightingMode.Pulse => 2,
            LightingMode.Cycle => 4, LightingMode.Rainbow => 5, LightingMode.DirectStatic => 0xFF,
            _ => throw new ArgumentOutOfRangeException(nameof(light))
        };
        bool fixedZone = zone < info.FixedChannels;
        int argbIndex = zone - info.FixedChannels;
        if (light.Mode == LightingMode.DirectStatic)
        {
            if (argbIndex >= 4 || (fixedZone && light.LedCount != info.FixedLeds))
                throw new InvalidDataException("Aura 直控通道或灯数不匹配。");
            yield return effect;
            for (int start = 0; start < light.LedCount; start += 20)
            {
                int count = Math.Min(20, light.LedCount - start);
                var direct = Report(0x40);
                direct[2] = (byte)(fixedZone ? 4 : argbIndex);
                if (start + count == light.LedCount) direct[2] |= 0x80;
                direct[3] = (byte)start;
                direct[4] = (byte)count;
                Fill(direct, 0, count, light);
                yield return direct;
            }
            yield break;
        }

        int offset = fixedZone ? 0 : info.FixedLeds + argbIndex;
        int length = fixedZone ? info.FixedLeds : 1;
        if (offset + length > 16) throw new InvalidDataException("Aura 灯区超出 16 位掩码。");
        var color = Report(0x36);
        BinaryPrimitives.WriteUInt16BigEndian(color.AsSpan(2), (ushort)(((1 << length) - 1) << offset));
        Fill(color, offset, length, light);
        yield return effect;
        yield return color;
    }

    private static void Fill(byte[] data, int start, int count, Light light)
    {
        for (int i = start; i < start + count; i++)
        {
            data[5 + i * 3] = light.Red;
            data[6 + i * 3] = light.Green;
            data[7 + i * 3] = light.Blue;
        }
    }
}
