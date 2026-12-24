using System.Buffers.Binary;
using static UniHub.Adapter.MagneticKeyboard.GearCodec;

namespace UniHub.Adapter.MagneticKeyboard;

// Gear Link's common advanced-lighting service, not the m705 legacy effect
// selector. The caller must already know LED order. Never infer it from key IDs.
// Offline only: no per-zone baseline GET or verified m705 LED map.
internal static class FalchionAdvancedLighting
{
    internal static IEnumerable<byte[]> Encode(byte columns, byte rows, byte brightness, uint[][] frames)
    {
        if (columns == 0 || rows == 0 || brightness > 100 || frames.Length is 0 or > ushort.MaxValue ||
            frames[0].Length is 0 or > byte.MaxValue ||
            frames.Any(f => f.Length != frames[0].Length || f.Any(rgb => rgb > 0xFFFFFF)))
            throw new ArgumentException("RGB 帧尺寸、亮度或颜色无效。");
        yield return Frame(0xC1, 0, 0, Lo((ushort)frames.Length), Hi((ushort)frames.Length), columns, rows);
        uint sum = 0;
        for (int i = 0; i < frames.Length; i++)
        {
            var leds = frames[i];
            for (int j = 0; j < leds.Length; j += 19)
            {
                int remaining = leds.Length - j;
                int count = Math.Min(19, remaining);
                int state = j == 0 ? 1 : remaining <= 19 ? 2 : 0;
                var packet = Frame(0xC1, 1, (ushort)i, (byte)remaining, (byte)(state << 6 | count));
                for (int k = 0; k < count; k++)
                {
                    var color = leds[j + k];
                    for (int channel = 0; channel < 3; channel++)
                    {
                        var value = (byte)(color >> (16 - channel * 8));
                        packet[7 + k * 3 + channel] = value;
                        sum = unchecked(sum + value);
                    }
                }
                yield return packet;
            }
        }
        yield return Frame(0xC1, 2, ushort.MaxValue); // no secondary reactive layer
        yield return Frame(0xC1, 3, 0, brightness);
        var apply = Frame(0xC1, 4);
        BinaryPrimitives.WriteUInt32LittleEndian(apply.AsSpan(5), sum);
        yield return apply;
    }
}
