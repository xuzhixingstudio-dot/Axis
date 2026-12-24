using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;

namespace UniHub.UI;

// Decoding half of the resolver. Every failure path returns null so the caller keeps its vector instrument.
internal static partial class DeviceAssetResolver
{
    static readonly Dictionary<string, (DateTime Stamp, long Length, DeviceAsset? Asset)> Cache = new(StringComparer.OrdinalIgnoreCase);

    internal static DeviceAsset? Find(Device device)
    {
        foreach (var key in DisplayKeys(device))
        {
            try { if (Load(Root, key) is { } asset) return asset; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    internal static void RefreshFiles() => Cache.Clear();

    internal static void Reject(DeviceAsset asset)
    {
        if (Cache.TryGetValue(asset.Path, out var entry) && ReferenceEquals(entry.Asset, asset)) Cache[asset.Path] = entry with { Asset = null };
    }

    // Cached per file and revalidated by timestamp and length, so a replaced PNG shows on the next render.
    static DeviceAsset? Load(string root, string key)
    {
        if (Locate(root, key) is not { } path) return null;
        var info = new FileInfo(path);
        var stamp = info.LastWriteTimeUtc;
        var length = info.Length;
        if (Cache.TryGetValue(path, out var hit) && hit.Stamp == stamp && hit.Length == length) return hit.Asset;
        DeviceAsset? asset = null;
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            bool custom = key.StartsWith("custom_", StringComparison.Ordinal) && !key.Contains('-');
            if (file.Length > 0 && file.Length <= (custom ? DeviceImageRules.MaxOutput : MaxBytes))
            {
                var bytes = new byte[file.Length];
                file.ReadExactly(bytes);
                if (Png(bytes) is { } size)
                {
                    if (custom && Math.Max(size.Width, size.Height) > DeviceImageRules.Edge) return null;
                    bool framed = false;
                    if (custom)
                    {
                        using var receipt = File.OpenRead(path + DeviceImageRules.Receipt);
                        framed = !DeviceImageRules.ReadStamp(bytes, receipt);
                    }
                    var glass = custom ? null : Glass(root, key);
                    asset = new DeviceAsset(path, bytes, size.Width, size.Height,
                        glass is { } g ? new Rect(g.X, g.Y, g.Width, g.Height) : null, framed);
                }
            }
        }
        catch (Exception) { asset = null; }
        Cache[path] = (stamp, length, asset);
        return asset;
    }
}

// A decoded asset plus two small blurred silhouettes: contact and spread.
internal sealed class DeviceAsset(string path, byte[] bytes, int width, int height, Rect? screen, bool framed)
{
    public string Path { get; } = path;
    public int Width { get; } = width;
    public int Height { get; } = height;
    // A synchronous SetSource can block the UI thread on a managed stream.
    public Task<BitmapImage> Image { get; } = Decode(bytes);

    static async Task<BitmapImage> Decode(byte[] png)
    {
        using var stream = new MemoryStream(png, false).AsRandomAccessStream();
        var image = new BitmapImage();
        await image.SetSourceAsync(stream);
        return image;
    }
    public bool IsPhoto { get; } = framed;
    public Rect? Screen { get; } = screen;
    Task<(Silhouette Near, Silhouette Wide)?>? silhouette;
    public Task<(Silhouette Near, Silhouette Wide)?> SilhouetteAsync() => silhouette ??= Build();

    async Task<(Silhouette Near, Silhouette Wide)?> Build()
    {
        try
        {
            using var stream = new MemoryStream(bytes, false).AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(stream);
            double scale = Math.Min(1, 180d / Math.Max(Width, Height));
            uint w = (uint)Math.Max(1, Math.Round(Width * scale)), h = (uint)Math.Max(1, Math.Round(Height * scale));
            var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight,
                new BitmapTransform { ScaledWidth = w, ScaledHeight = h, InterpolationMode = BitmapInterpolationMode.Fant },
                ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
            var pixels = data.DetachPixelData();
            return await Task.Run(() => (Silhouette.From(pixels, (int)w, (int)h, 90), Silhouette.From(pixels, (int)w, (int)h, 22)));
        }
        catch (Exception) { return null; }
    }
}

internal sealed class Silhouette
{
    public int Width { get; private init; }
    public int Height { get; private init; }
    // Padding on each side as a fraction of the product width / height.
    public double PadX { get; private init; }
    public double PadY { get; private init; }
    float[] map = [];

    /// <param name="softness">Blur radius as a fraction of the longer side: one over this.</param>
    public static Silhouette From(byte[] bgra, int w, int h, int softness)
    {
        int pad = (int)Math.Ceiling(Math.Max(w, h) * (softness < 40 ? .2 : .08));
        int W = w + 2 * pad, H = h + 2 * pad;
        var alpha = new float[W * H];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                alpha[(y + pad) * W + x + pad] = bgra[(y * w + x) * 4 + 3] / 255f;
        int r = Math.Max(1, Math.Max(w, h) / softness);
        return new Silhouette
        {
            Width = W, Height = H, PadX = pad / (double)w, PadY = pad / (double)h,
            map = Blur(alpha, W, H, r)
        };
    }

    // Three box passes approximate a Gaussian.
    static float[] Blur(float[] source, int w, int h, int r)
    {
        var a = (float[])source.Clone();
        var b = new float[a.Length];
        for (int pass = 0; pass < 3; pass++)
        {
            Box(a, b, w, h, r, true);
            Box(b, a, w, h, r, false);
        }
        return a;
    }

    static void Box(float[] src, float[] dst, int w, int h, int r, bool horizontal)
    {
        int lines = horizontal ? h : w, length = horizontal ? w : h;
        float norm = 1f / (2 * r + 1);
        for (int line = 0; line < lines; line++)
        {
            int At(int i) => horizontal ? line * w + Math.Clamp(i, 0, length - 1) : Math.Clamp(i, 0, length - 1) * w + line;
            float sum = 0;
            for (int i = -r; i <= r; i++) sum += src[At(i)];
            for (int i = 0; i < length; i++)
            {
                dst[At(i)] = sum * norm;
                sum += src[At(i + r + 1)] - src[At(i - r)];
            }
        }
    }

    public WriteableBitmap Shadow(double opacity)
    {
        var bitmap = new WriteableBitmap(Width, Height);
        var bytes = new byte[Width * Height * 4];
        for (int i = 0; i < map.Length; i++)
            bytes[i * 4 + 3] = (byte)Math.Round(255 * Math.Clamp(map[i] * opacity, 0, 1));
        using (var stream = bitmap.PixelBuffer.AsStream()) stream.Write(bytes);
        bitmap.Invalidate();
        return bitmap;
    }
}

internal static partial class Kit
{
    // Only the alpha silhouette casts a shadow. Leave transparent pixels on the original card surface.
    // With no asset, or if decoding fails later, the vector instrument takes the same place.
    public static Element Product(DeviceAsset? asset, double width, double height, Func<Element> vector, bool island = false, double lift = .045)
    {
        if (asset == null) return vector();
        bool dark = P.Dark;
        var stage = new Grid { Width = width, Height = height, IsHitTestVisible = false };
        double s = Math.Min(width / asset.Width, height / asset.Height);
        double iw = asset.Width * s, ih = asset.Height * s;
        var art = new Grid { Width = iw, Height = ih, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var (soft, shadow) = (new Image { Stretch = Stretch.Fill }, new Image { Stretch = Stretch.Fill });
        var photo = new Image { Stretch = Stretch.Uniform, Width = iw, Height = ih };
        void Fallback()
        {
            if (!stage.Children.Contains(art)) return;
            DeviceAssetResolver.Reject(asset);
            stage.Children.Clear();
            var fallback = vector();
            fallback.HorizontalAlignment = HorizontalAlignment.Center;
            fallback.VerticalAlignment = VerticalAlignment.Center;
            stage.Children.Add(fallback);
        }
        photo.ImageFailed += (_, _) => Fallback();
        art.Children.Add(soft);
        art.Children.Add(shadow);
        art.Children.Add(photo);
        stage.Children.Add(art);
        void Paint(Image layer, Silhouette m, double drop, double opacity)
        {
            double x = -iw * m.PadX, y = -ih * m.PadY, offset = ih * drop;
            layer.Margin = new(x, y + offset, x, y - offset);
            layer.Source = m.Shadow(opacity);
        }
        ShowAsync();
        async void ShowAsync()
        {
            try
            {
                var bitmap = await asset.Image;
                if (asset.IsPhoto)
                {
                    art.CornerRadius = new(Math.Min(12, Math.Min(iw, ih) / 8));
                    art.Background = new ImageBrush { ImageSource = bitmap, Stretch = Stretch.Uniform };
                    return;
                }
                photo.Source = bitmap;
            }
            catch (Exception) { Fallback(); return; }
            try
            {
                if (await asset.SilhouetteAsync() is not { } ready) return;
                // Keep the tight layer close to the outline on white. The wide layer grounds the product below it.
                bool gallery = island && !dark;
                Paint(shadow, ready.Near, lift * (gallery ? .15 : .45), dark ? .4 : gallery ? .27 : .2);
                Paint(soft, ready.Wide, lift, dark ? .22 : gallery ? .17 : .14);
            }
            catch (System.Runtime.InteropServices.COMException) { /* View closed during decode. */ }
        }
        return stage;
    }
}
