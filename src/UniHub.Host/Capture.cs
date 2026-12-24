using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;

namespace UniHub.Host;

internal static class Capture
{
    // Capture the live WinUI tree without including overlays from other desktop applications.
    public static async Task SaveAsync(Window window, string path, int offset)
    {
        // Let the live thermal history populate before capturing the desk.
        var args = Environment.GetCommandLineArgs();
        await Task.Delay(args.Contains("--demo=true") && args.Contains("--page=desk") ? 12500 : 1200);
        var root = (Grid)window.Content;
        var scale = root.XamlRoot.RasterizationScale;
        var wide = args.Contains("--wide=true");
        if (wide)
        {
            // Resize the live tree across the breakpoint before capture. Stretching the compact bitmap hides layout bugs.
            var size = window.AppWindow.Size;
            window.AppWindow.Resize(new(size.Width + (int)Math.Round((2200 - root.ActualWidth) * scale),
                size.Height + (int)Math.Round((1200 - root.ActualHeight) * scale)));
            await Task.Delay(600);
            if (Math.Abs(root.ActualWidth - 2200) > 1 || Math.Abs(root.ActualHeight - 1200) > 1)
                throw new InvalidOperationException($"Unexpected wide viewport: {root.ActualWidth} × {root.ActualHeight}");
            var body = (FrameworkElement)root.Children.OfType<ScrollViewer>().Single().Content;
            var left = body.TransformToVisual(root).TransformPoint(new(0, 0)).X;
            var right = root.ActualWidth - left - body.ActualWidth;
            if (left < 0 || right < 0 || Math.Abs(left - right) > 2)
                throw new InvalidOperationException($"Wide page outside center column: margins {left}, {right}");
        }
        if (offset > 0)
        {
            root.Children.OfType<ScrollViewer>().Single().ChangeView(null, offset, null, true);
            await Task.Delay(350);
        }
        var bitmap = new RenderTargetBitmap();
        await bitmap.RenderAsync(root, (int)Math.Round((wide ? 2200 : 1440) / scale), (int)Math.Round((wide ? 1200 : 900) / scale));
        var pixels = await bitmap.GetPixelsAsync();
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite);
        using var stream = file.AsRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight,
            96, 96, pixels.ToArray());
        await encoder.FlushAsync();
    }
}
