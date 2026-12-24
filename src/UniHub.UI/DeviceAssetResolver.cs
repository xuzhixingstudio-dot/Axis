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

    internal static IEnumerable<string> Available(Device d, string? colorway, string root) =>
        Candidates(d, colorway).Where(key => Locate(root, key) != null);

    internal static bool Offers(Device d, string colorway) => Available(d, colorway, Root).Any();

    // Poll only the visible device, alongside the existing snapshot pull.
    internal static string Revision(Device d)
    {
        try
        {
            if (!Directory.Exists(Root)) return "";
            var finishes = d.AvailableColorways.IsDefault ? [] : d.AvailableColorways;
            var keys = finishes.Select(o => o.Key).Append(d.Colorway).Distinct()
                .SelectMany(c => Candidates(d, c)).SelectMany(key => new[] { Locate(Root, key), Locate(Root, key, ".json") });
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
