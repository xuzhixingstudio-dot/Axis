using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace UniHub.Adapter.LiveScreenGuard;

public readonly record struct DeckKey(byte Index, bool Down);

// D200 control collection only. Output is for offline inspection; no HID writer.
public static class DeckCodec
{
    internal const int KeyCount = 14;
    internal const int ReportBytes = 1025;

    private static bool Input(ReadOnlySpan<byte> report, byte cmd, byte proto, int length,
        out ReadOnlySpan<byte> payload)
    {
        payload = default;
        if (report.Length == ReportBytes && report[0] == 0) report = report[1..];
        if (report.Length != ReportBytes - 1 || !report.StartsWith("||"u8) ||
            report[2] != cmd || report[3] != proto || BinaryPrimitives.ReadInt32LittleEndian(report[4..]) != length ||
            report[(8 + length)..].ContainsAnyExcept((byte)0)) return false;
        payload = report.Slice(8, length);
        return true;
    }

    public static bool TryKey(ReadOnlySpan<byte> report, out DeckKey key)
    {
        key = default;
        if (!Input(report, 1, 1, 4, out var p) || p is not [1, < KeyCount, 1, <= 1]) return false;
        key = new(p[1], p[3] == 1);
        return true;
    }

    public static byte[] Brightness(int percent)
    {
        if (percent is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(percent));
        return Reports(0x0A, Encoding.ASCII.GetBytes(percent.ToString(CultureInfo.InvariantCulture)))[0];
    }

    // Only observed single-byte packed decimal acknowledgements are accepted.
    // They cannot prove the prior level or unambiguously represent 100.
    public static bool TryBrightnessAck(ReadOnlySpan<byte> report, out int percent)
    {
        percent = 0;
        if (!Input(report, 3, 0x0A, 1, out var p) || p[0] > 0x99 || (p[0] & 15) > 9) return false;
        percent = (p[0] >> 4) * 10 + (p[0] & 15);
        return true;
    }

    public static byte[][] Icon(int key, ReadOnlySpan<byte> rgb24)
    {
        if (key is < 0 or >= KeyCount) throw new ArgumentOutOfRangeException(nameof(key));
        int width = key == 13 ? 402 : 196;
        if (rgb24.Length != width * 196 * 3) throw new ArgumentException("Expected one RGB24 tile.");
        byte[] png = Png(width, rgb24);
        // The filename is a content identifier in the device format.
        string path = $"Images/{Convert.ToHexStringLower(SHA1.HashData(png))}.png";
        string slot = $"{key % 5}_{key / 5}";
        var view = new { Icon = path, Text = "", Font = new { ShowTitle = false } };
        var item = new Dictionary<string, object> { ["State"] = 0, ["ViewParam"] = new[] { view } };
        if (key == 13) item["SmallViewMode"] = 2;
        using var data = new MemoryStream();
        using (var zip = new ZipArchive(data, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var manifest = zip.CreateEntry("manifest.json").Open())
                JsonSerializer.Serialize(manifest, new Dictionary<string, object> { [slot] = item });
            using var icon = zip.CreateEntry(path, CompressionLevel.NoCompression).Open();
            icon.Write(png);
        }
        return Reports(0x0D, data.ToArray());
    }

    private static byte[][] Reports(byte protocol, byte[] payload)
    {
        const int chunk = ReportBytes - 1;
        byte[] frame = new byte[8 + payload.Length];
        "||"u8.CopyTo(frame);
        frame[3] = protocol;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4), payload.Length);
        payload.CopyTo(frame, 8);
        var reports = new byte[(frame.Length + chunk - 1) / chunk][];
        for (int i = 0; i < reports.Length; i++)
        {
            reports[i] = new byte[ReportBytes];
            frame.AsSpan(i * chunk, Math.Min(chunk, frame.Length - i * chunk)).CopyTo(reports[i].AsSpan(1));
        }
        return reports;
    }

    // Build the RGB image locally so no caller can supply opaque archive entries or paths.
    private static byte[] Png(int width, ReadOnlySpan<byte> pixels)
    {
        using var png = new MemoryStream();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        byte[] header = [0, 0, 0, 0, 0, 0, 0, 196, 8, 2, 0, 0, 0];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        Chunk("IHDR"u8, header);
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            for (int y = 0; y < 196; y++)
            {
                zlib.WriteByte(0);
                zlib.Write(pixels.Slice(y * width * 3, width * 3));
            }
        }
        Chunk("IDAT"u8, compressed.ToArray());
        Chunk("IEND"u8, []);
        return png.ToArray();

        void Chunk(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
        {
            Span<byte> word = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
            png.Write(word);
            int start = (int)png.Position;
            png.Write(type);
            png.Write(data);
            uint crc = uint.MaxValue;
            foreach (byte b in png.GetBuffer().AsSpan(start, data.Length + 4))
            {
                crc ^= b;
                for (int bit = 0; bit < 8; bit++)
                    crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0 : 0xEDB88320u);
            }
            BinaryPrimitives.WriteUInt32BigEndian(word, ~crc);
            png.Write(word);
        }
    }
}
