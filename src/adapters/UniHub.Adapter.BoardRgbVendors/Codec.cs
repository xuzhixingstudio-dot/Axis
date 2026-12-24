using System.Text;

namespace UniHub.Adapter.BoardRgbVendors;

public enum LightingMode { Off, Static, Pulse, Blink, Cycle, Rainbow, DirectStatic }

public readonly record struct Light(LightingMode Mode, byte Red = 0, byte Green = 0,
    byte Blue = 0, int Brightness = 255, int Speed = 0, int LedCount = 0);

internal static class Codec
{
    internal static string Text(ReadOnlySpan<byte> bytes)
    {
        int end = bytes.IndexOf((byte)0);
        if (end >= 0) bytes = bytes[..end];
        if (bytes.IsEmpty || bytes.ContainsAnyExceptInRange((byte)32, (byte)126))
            throw new InvalidDataException("设备描述为空或含非 ASCII 字符。");
        string text = Encoding.ASCII.GetString(bytes).Trim();
        return text.Length > 0 ? text : throw new InvalidDataException("设备描述为空。");
    }
}
