using System.Collections.Immutable;
using static UniHub.Adapter.MagneticKeyboard.GearCodec;

namespace UniHub.Adapter.MagneticKeyboard;

public enum FalchionEffect : byte
{
    Static, Breathing, ColorCycle, Reactive, Rainbow, Ripple, StarryNight, Quicksand, Current, RainDrop
}

public sealed record FalchionLight(FalchionEffect Effect, byte Speed, byte Brightness, bool Dual, bool Random,
    byte Direction, byte Width, ImmutableArray<uint> Colors, ImmutableArray<byte> Locations, uint Background)
{
    public static ImmutableArray<byte> SpeedCodes(FalchionEffect effect) => effect switch
    {
        FalchionEffect.Static => [30, 255],
        FalchionEffect.Breathing => [42, 30, 15],
        FalchionEffect.ColorCycle => [62, 31, 18],
        FalchionEffect.Reactive => [22, 15, 8],
        FalchionEffect.Rainbow => [85, 62, 35, 60], // 60 is the Reference preset.
        FalchionEffect.Ripple => [120, 100, 80],
        FalchionEffect.StarryNight => [25, 15, 10],
        FalchionEffect.Quicksand => [20, 15, 12],
        FalchionEffect.Current => [12, 10, 7],
        FalchionEffect.RainDrop => [27, 20, 14],
        _ => throw new ArgumentOutOfRangeException(nameof(effect))
    };

    internal static byte[][] Queries(FalchionEffect effect)
    {
        var count = effect switch
        {
            FalchionEffect.Rainbow or FalchionEffect.Ripple => 3,
            FalchionEffect.Quicksand => 2,
            _ => 1
        };
        return [.. Enumerable.Range(0, count).Reverse().Select(i => Frame(0x25, 14, (ushort)(i << 8 | (byte)effect)))];
    }

    private static uint Rgb(byte[] frame, int offset) =>
        (uint)(frame[offset] << 16 | frame[offset + 1] << 8 | frame[offset + 2]);

    internal static FalchionLight Decode(FalchionEffect effect, Func<byte[], byte[]> get)
    {
        var pages = Queries(effect).Select(get).ToArray();
        var r = pages[0];
        if (r[6] > 100 || (r[7] & ~0x11) != 0) throw new InvalidDataException();
        var colors = ImmutableArray.CreateBuilder<uint>();
        var locations = ImmutableArray.CreateBuilder<byte>();
        uint background;
        if (pages.Length == 3)
        {
            if (r[10] > 7) throw new InvalidDataException();
            for (var i = 0; i < r[10]; i++)
            {
                var (page, offset) = Stop(i);
                locations.Add(pages[page][offset]);
                colors.Add(Rgb(pages[page], offset + 1));
            }
            background = Rgb(pages[2], 9);
        }
        else if (pages.Length == 2)
        {
            for (int i = 0; i < 6; i++) colors.Add(Rgb(pages[i / 3], (i < 3 ? 10 : 5) + i % 3 * 3));
            background = Rgb(pages[1], 14);
        }
        else
        {
            colors.Add(Rgb(r, 10));
            colors.Add(Rgb(r, 13));
            background = Rgb(r, 16);
        }
        return new(effect, r[5], r[6], (r[7] & 16) != 0, (r[7] & 1) != 0, r[8], r[9],
            colors.ToImmutable(), locations.ToImmutable(), background);
    }

    private static (int Page, int Offset) Stop(int i) => i < 2 ? (0, 11 + 4 * i) :
        i < 6 ? (1, 5 + 4 * (i - 2)) : (2, 5);

    private static void Put(byte[] page, int i, uint color)
    {
        if (color > 0xFFFFFF) throw new ArgumentOutOfRangeException(nameof(color));
        page[i] = (byte)(color >> 16);
        page[i + 1] = (byte)(color >> 8);
        page[i + 2] = (byte)color;
    }

    internal byte[][] Encode()
    {
        var pages = Queries(Effect);
        if (!SpeedCodes(Effect).Contains(Speed) || Brightness > 100 || Colors.IsDefaultOrEmpty ||
            Locations.IsDefault || Direction is 9 or (> 15 and not 255) ||
            pages.Length == 1 && (Direction != 255 || Width != 255 || Colors.Length != 2) ||
            pages.Length != 1 && Dual || pages.Length != 3 && Locations.Length != 0 ||
            pages.Length == 2 && Colors.Length != 6 || pages.Length == 3 &&
            (Colors.Length > 7 || Locations.Length != Colors.Length || Locations.Any(x => x > 100)))
            throw new ArgumentException("灯效参数与模式不符。");
        foreach (var page in pages) (page[1], page[2]) = (0x51, 0x2C);
        var r = pages[0];
        r[5] = Speed;
        r[6] = Brightness;
        r[7] = (byte)(Flag(Dual) << 4 | Flag(Random));
        r[8] = Direction;
        r[9] = Width;
        if (pages.Length == 3)
        {
            r[10] = (byte)Colors.Length;
            for (int i = 0; i < 7; i++)
            {
                var (page, offset) = Stop(i);
                if (i < Colors.Length)
                {
                    pages[page][offset] = Locations[i];
                    Put(pages[page], offset + 1, Colors[i]);
                }
                else pages[page][offset] = Random ? (byte)0 : (byte)255;
            }
            Put(pages[2], 9, Background);
        }
        else if (pages.Length == 2)
        {
            for (int i = 0; i < 6; i++) Put(pages[i / 3], (i < 3 ? 10 : 5) + i % 3 * 3, Colors[i]);
            Put(pages[1], 14, Background);
        }
        else
        {
            Put(r, 10, Colors[0]);
            Put(r, 13, Colors[1]);
            Put(r, 16, Background);
        }
        return pages;
    }
}
