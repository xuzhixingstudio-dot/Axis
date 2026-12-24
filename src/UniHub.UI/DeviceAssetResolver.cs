using UniHub.Shared;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace UniHub.UI;

internal static class ProductPreview
{
    internal static double Intensity(uint? color, int percent) => color == null ? 0 : Math.Clamp(percent, 0, 100) / 100d;
}

// Only normalized local filenames are accepted. No installed or remotely supplied paths.
internal static partial class DeviceAssetResolver
{
    internal const long MaxBytes = 8 << 20;
    internal const int MaxPixels = 4096;
    internal static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UniHub", "assets", "devices");

    internal static string ModelKey(string model) =>
        Regex.Replace(model.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');

    internal static string Slot(Device d) => d.Category == DeviceCategory.Display && d.Find<DisplayDdc>() != null
        ? "monitor" : d.Id;

    // Only resolved finishes have evidence. A user may deliberately share a slot image across matched models.
    internal static IEnumerable<string> Candidates(Device d, string? colorway)
    {
        if (!Colorways.ValidKey(colorway)) yield break;
        bool declared = !d.AvailableColorways.IsDefaultOrEmpty && d.AvailableColorways.Any(c => c.Key == colorway);
        bool resolved = d.Colorway == colorway && d.ColorwaySource is ColorwaySources.Pack or ColorwaySources.User or ColorwaySources.Hardware;
        if (!declared && !resolved && d.DetectedColorway != colorway) yield break;
        var model = ModelKey(d.Model);
        if (model.Length == 0) yield break;
        yield return model + "-" + colorway;
        var slot = Slot(d);
        if (slot != model) yield return slot + "-" + colorway;
    }

    internal static IEnumerable<string> DisplayKeys(Device d) =>
        Candidates(d, d.Colorway).Prepend(DeviceImageRules.Key(d));

    internal static IEnumerable<string> Available(Device d, string? colorway, string root) =>
        Candidates(d, colorway).Where(key => Locate(root, key) != null);

    internal static bool Offers(Device d, string colorway, string? root = null) => Available(d, colorway, root ?? Root).Any();

    // Poll only the visible device, alongside the existing snapshot pull.
    internal static string Revision(Device d, string? directory = null)
    {
        try
        {
            var root = directory ?? Root;
            if (!Directory.Exists(root)) return "";
            var finishes = d.AvailableColorways.IsDefault ? [] : d.AvailableColorways;
            var keys = finishes.Select(o => o.Key).Append(d.Colorway).Distinct()
                .SelectMany(c => Candidates(d, c)).SelectMany(key => new[] { Locate(root, key), Locate(root, key, ".json") })
                .Prepend(Locate(root, DeviceImageRules.Key(d)));
            return string.Join("|", keys.OfType<string>().Select(path => $"{path}:{File.GetLastWriteTimeUtc(path).Ticks}"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }

    // Plain files only, directly inside the root, with no reparse point on the file or the folders above it.
    internal static string? Locate(string root, string key, string extension = ".png")
    {
        try
        {
            if (!Regex.IsMatch(key, @"\A[a-z0-9][a-z0-9_-]{0,159}\z") || extension is not (".png" or ".json")) return null;
            var name = key + extension;
            var top = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
            var full = Path.GetFullPath(Path.Combine(top, name));
            if (!string.Equals(Path.GetDirectoryName(full), top, StringComparison.OrdinalIgnoreCase)) return null;
            var file = new FileInfo(full);
            if (!file.Exists || (file.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0) return null;
            var folder = file.Directory;
            for (; folder != null; folder = folder.Parent)
                if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
            return full;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    // PNG signature plus a sane IHDR size; anything else is ignored before it reaches the decoder.
    internal static (int Width, int Height)? Png(ReadOnlySpan<byte> b)
    {
        ReadOnlySpan<byte> signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (b.Length < 33 || !b[..8].SequenceEqual(signature) || !b.Slice(8, 8).SequenceEqual("\0\0\0\rIHDR"u8) || b[25] != 6) return null;
        int w = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(b[16..]);
        int h = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(b[20..]);
        return w is > 0 and <= MaxPixels && h is > 0 and <= MaxPixels ? (w, h) : null;
    }

    // Optional sidecar {key}.json: { "screen": [x0, y0, x1, y1] } in 0..1 image coordinates (a display's glass).
    internal static (double X, double Y, double Width, double Height)? Glass(string root, string key)
    {
        try
        {
            if (Locate(root, key, ".json") is not { } path || new FileInfo(path).Length > 4096) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (!doc.RootElement.TryGetProperty("screen", out var s) || s.ValueKind != JsonValueKind.Array || s.GetArrayLength() != 4) return null;
            var v = s.EnumerateArray().Select(x => Math.Clamp(x.GetDouble(), 0, 1)).ToArray();
            return v[2] - v[0] > .1 && v[3] - v[1] > .1 ? (v[0], v[1], v[2] - v[0], v[3] - v[1]) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}

// Shared by the local action host and the renderer. No picker, decoder or shell dependencies.
public static class DeviceImageRules
{
    public const int MaxInput = 24 << 20;
    public const int MaxOutput = 12 << 20; // 1600 square RGBA can exceed the legacy 8 MiB limit.
    public const int Edge = 1600;
    public const string Receipt = ":Axis.DeviceImage";

    public static byte[] Stamp(ReadOnlySpan<byte> png, bool transparent) =>
        [.. System.Security.Cryptography.SHA256.HashData(png), transparent ? (byte)1 : (byte)0];

    public static bool ReadStamp(ReadOnlySpan<byte> png, Stream receipt)
    {
        Span<byte> stamp = stackalloc byte[33];
        if (receipt.Length != stamp.Length) throw new InvalidDataException();
        receipt.ReadExactly(stamp);
        if (!stamp.SequenceEqual(Stamp(png, stamp[32] == 1))) throw new InvalidDataException();
        return stamp[32] == 1;
    }

    // Legacy keys always contain a hyphen. Reserve a disjoint namespace even for a model called "custom".
    public static string Key(Device device) => "custom_" + Convert.ToHexStringLower(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(device.Id)).AsSpan(0, 16));

    public static bool Accepts(string extension, long length, ReadOnlySpan<byte> header) =>
        length is > 0 and <= MaxInput && header.Length <= length && extension.ToLowerInvariant() switch
        {
            ".png" => length >= 33 && header is [137, 80, 78, 71, 13, 10, 26, 10, ..],
            ".jpg" or ".jpeg" => length >= 4 && header is [255, 216, 255, ..],
            _ => false
        };

    // Some decoders tolerate truncated scans. Require the format's end marker too.
    public static bool Complete(bool png, ReadOnlySpan<byte> tail) => png
        ? tail is [.., 0, 0, 0, 0, 73, 69, 78, 68, 174, 66, 96, 130]
        : tail is [.., 255, 217];

    public static (uint Width, uint Height) Fit(uint width, uint height, int bytesPerPixel)
    {
        ulong pixels = (ulong)width * height;
        if (width > 16384 || height > 16384 || pixels is 0 or > 32_000_000 ||
            bytesPerPixel is < 4 or > 16 || pixels * (uint)bytesPerPixel > 192UL << 20)
            throw new InvalidDataException();
        double scale = Math.Min(1, (double)Edge / Math.Max(width, height));
        return ((uint)Math.Max(1, Math.Round(width * scale)), (uint)Math.Max(1, Math.Round(height * scale)));
    }

    public static bool Transparent(ReadOnlySpan<byte> rgba)
    {
        if (rgba.IsEmpty || rgba.Length % 4 != 0) throw new InvalidDataException();
        for (int i = 3; i < rgba.Length; i += 4)
            if (rgba[i] != 255) return true;
        return false;
    }
}

// Retain only the most recent sanitized PNG, never a user-supplied path.
public sealed class DeviceImageUndo
{
    string? token;
    (string Key, byte[] Png, bool Transparent) copy;

    public string Remember(string key, byte[] png, bool transparent)
    {
        copy = (key, png, transparent);
        return token = Guid.NewGuid().ToString("N");
    }

    public (string Key, byte[] Png, bool Transparent)? Lookup(string candidate) =>
        token != null && candidate == token ? copy : null;

    public void Clear()
    {
        token = null;
        copy = default;
    }
}
