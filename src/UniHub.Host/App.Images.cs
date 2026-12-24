using UniHub.Shared;
using UniHub.UI;
using Windows.Graphics.Imaging;
using Windows.Storage.Pickers;

namespace UniHub.Host;

public partial class App
{
    static partial void AddImages(Func<nint> owner, ref IDeviceAssetActions? actions) =>
        actions = new Images(owner);
}

internal sealed class Images(Func<nint> owner) : IDeviceAssetActions
{
    readonly DeviceImageUndo undo = new();
    readonly SemaphoreSlim gate = new(1, 1);

    static DeviceAssetImportResult Fail(string code) => new(false, null, false, code, null);

    async Task<DeviceAssetImportResult> Run(CancellationToken ct, Func<Task<DeviceAssetImportResult>> action)
    {
        if (!gate.Wait(0)) return Fail("busy");
        try
        {
            ct.ThrowIfCancellationRequested();
            return await action();
        }
        catch (OperationCanceledException) { return Fail("cancel"); }
        catch (InvalidDataException) { return Fail("invalid"); }
        catch (Exception) { return Fail("storage"); }
        finally { gate.Release(); }
    }

    public Task<DeviceAssetImportResult> PickAndImportAsync(Device device, CancellationToken cancellationToken) =>
        Run(cancellationToken, async () =>
        {
            var picker = new FileOpenPicker { FileTypeFilter = { ".png", ".jpg", ".jpeg" } };
            WinRT.Interop.InitializeWithWindow.Initialize(picker, owner());
            var file = await picker.PickSingleFileAsync().AsTask(cancellationToken);
            if (file == null) return Fail("cancel");
            string key = DeviceImageRules.Key(device);
            var path = file.Path;
            var image = await Task.Run(async () =>
            {
                var encoded = await Encode(path, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                ImagesStore.Write(key, encoded.Png, encoded.Transparent, replace: true);
                return encoded;
            }, cancellationToken);
            undo.Clear();
            return new(true, key, image.Transparent, null, null);
        });

    public Task<DeviceAssetImportResult> RestoreDefaultAsync(Device device, CancellationToken cancellationToken) =>
        Run(cancellationToken, () =>
        {
            string key = DeviceImageRules.Key(device);
            var image = ImagesStore.Recycle(key, owner());
            var token = undo.Remember(key, image.Png, image.Transparent);
            return Task.FromResult(new DeviceAssetImportResult(true, null, false, null, token));
        });

    public Task<DeviceAssetImportResult> UndoAsync(string undoToken, CancellationToken cancellationToken) =>
        Run(cancellationToken, () =>
        {
            if (undo.Lookup(undoToken) is not { } image) return Task.FromResult(Fail("expired"));
            ImagesStore.Write(image.Key, image.Png, image.Transparent, replace: false);
            undo.Clear();
            return Task.FromResult(new DeviceAssetImportResult(true, image.Key, image.Transparent, null, null));
        });

    static async Task<(byte[] Png, bool Transparent)> Encode(string path, CancellationToken ct)
    {
        ImagesStore.CheckPath(path);
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var extension = Path.GetExtension(path);
        byte[] magic = new byte[8];
        if (input.Length < magic.Length) throw new InvalidDataException();
        input.ReadExactly(magic);
        if (!DeviceImageRules.Accepts(extension, input.Length, magic)) throw new InvalidDataException();
        bool png = extension.Equals(".png", StringComparison.OrdinalIgnoreCase);
        byte[] tail = new byte[png ? 12 : 2];
        input.Seek(-tail.Length, SeekOrigin.End);
        input.ReadExactly(tail);
        if (!DeviceImageRules.Complete(png, tail)) throw new InvalidDataException();
        input.Position = 0;
        try
        {
            using var source = input.AsRandomAccessStream();
            var codec = png ? BitmapDecoder.PngDecoderId : BitmapDecoder.JpegDecoderId;
            var decoder = await BitmapDecoder.CreateAsync(codec, source).AsTask(ct);
            var (w, h) = DeviceImageRules.Fit(decoder.PixelWidth, decoder.PixelHeight,
                decoder.BitmapPixelFormat == BitmapPixelFormat.Rgba16 ? 8 : 4);
            // WIC scales the original axes before applying EXIF rotation / reflection.
            var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Rgba8, BitmapAlphaMode.Straight,
                new BitmapTransform { ScaledWidth = w, ScaledHeight = h, InterpolationMode = BitmapInterpolationMode.Fant },
                ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb).AsTask(ct);
            if (decoder.OrientedPixelWidth != decoder.PixelWidth) (w, h) = (h, w);
            var pixels = data.DetachPixelData();
            if (pixels.Length != w * h * 4) throw new InvalidDataException();
            bool transparent = DeviceImageRules.Transparent(pixels);
            using var output = new MemoryStream();
            using var stream = output.AsRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream).AsTask(ct);
            encoder.IsThumbnailGenerated = false;
            encoder.SetPixelData(BitmapPixelFormat.Rgba8, BitmapAlphaMode.Straight, w, h, 96, 96, pixels);
            await encoder.FlushAsync().AsTask(ct);
            if (output.Length is < 33 or > DeviceImageRules.MaxOutput || output.GetBuffer()[25] != 6)
                throw new InvalidDataException();
            return (output.ToArray(), transparent);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            throw new InvalidDataException(null, error);
        }
    }
}
