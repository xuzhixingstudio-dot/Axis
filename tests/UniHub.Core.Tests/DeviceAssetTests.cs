using UniHub.UI;

namespace UniHub.Core.Tests;

public sealed class DeviceAssetTests : IDisposable
{
    [Fact]
    public void BacklightIsIndependentOfPhotograph()
    {
        Assert.Equal(0, ProductPreview.Intensity(0xA9C9FF, 0));
        Assert.Equal(.37, ProductPreview.Intensity(0xA9C9FF, 37));
        Assert.Equal(1, ProductPreview.Intensity(0xA9C9FF, 100));
        Assert.Equal(0, ProductPreview.Intensity(null, 100));
        static string Source([System.Runtime.CompilerServices.CallerFilePath] string path = "") =>
            File.ReadAllText(Path.Combine(Path.GetDirectoryName(path)!, "../../src/UniHub.UI/DeviceAssetImage.cs"));
        var source = Source();
        Assert.DoesNotContain("halo", source, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("glow", source, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("art.Children.Add(shadow);", source);
        Assert.Contains("art.Children.Add(photo);", source);
    }

    readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("UniHub-assets-");
    public void Dispose() => directory.Delete(true);

    [Fact]
    public void LooksUpExactIdsOnlyAndPrefersUserDirectory()
    {
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "UniHub", "assets", "devices"), DeviceAssetResolver.Root);
        var file = Path.Combine(directory.FullName, "he.png");
        File.WriteAllBytes(file, []);
        Assert.Equal(file, DeviceAssetResolver.Locate(directory.FullName, "he"));
        foreach (var id in new[] { "", "missing", "../he", "./he", @"sub\..\he", "he.png", "he:stream", "he\n", file })
            Assert.Null(DeviceAssetResolver.Locate(directory.FullName, id));
    }

    [Fact]
    public async Task NoBundledPhotosOrUnmatchedSlotDefaults()
    {
        var repo = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(repo!.FullName, "UniHub.sln"))) repo = repo.Parent;
        var folder = Path.Combine(repo.FullName, "assets", "devices");
        Assert.Empty(Directory.GetFiles(folder, "*.png", SearchOption.AllDirectories));
        Assert.True(File.Exists(Path.Combine(folder, "README.md")));
        using var client = new MockHubClient();
        var mouse = (await client.PullAsync()).Devices.Values.First(d => d.Category == DeviceCategory.Pointer);
        Assert.Empty(DeviceAssetResolver.Available(mouse, mouse.Colorway, folder));
        File.WriteAllBytes(Path.Combine(directory.FullName, "pointer-white.png"), []);
        var unknown = mouse with { Id = "pointer", Model = "Other", Colorway = null, DetectedColorway = null,
            AvailableColorways = [], ColorwaySource = null };
        Assert.Empty(DeviceAssetResolver.Available(unknown, null, directory.FullName));
        Assert.Empty(DeviceAssetResolver.Available(unknown, "white", directory.FullName));
        Assert.Empty(DeviceAssetResolver.Candidates(mouse, "../white"));
        Assert.Empty(DeviceAssetResolver.Candidates(mouse, "pink"));
    }

    [Fact]
    public async Task LocalModelWinsThenMatchingSlotThenVector()
    {
        using var client = new MockHubClient();
        var d = (await client.PullAsync()).Devices.Values.First(d => d.Category == DeviceCategory.Pointer)
            with { Id = "pointer", Model = "Studio / Mouse 2" };
        Assert.Equal("studio-mouse-2", DeviceAssetResolver.ModelKey(d.Model));
        string[] Current() => [.. DeviceAssetResolver.Available(d, d.Colorway, directory.FullName)];
        Assert.Empty(Current());
        File.WriteAllBytes(Path.Combine(directory.FullName, "pointer.png"), []);
        File.WriteAllBytes(Path.Combine(directory.FullName, "pointer-black.png"), []);
        Assert.Empty(Current());
        var png = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAAC0lEQVR4nGNgAAIAAAUAAXpeqz8AAAAASUVORK5CYII=");
        Assert.Equal((1, 1), DeviceAssetResolver.Png(png));
        File.WriteAllBytes(Path.Combine(directory.FullName, "pointer-white.png"), png);
        Assert.Equal(["pointer-white"], Current());
        var model = Path.Combine(directory.FullName, "studio-mouse-2-white.png");
        File.WriteAllBytes(model, png);
        Assert.Equal(["studio-mouse-2-white", "pointer-white"], Current());
        File.Delete(model);
        Assert.Equal(["pointer-white"], Current());
        File.Delete(Path.Combine(directory.FullName, "pointer-white.png"));
        Assert.Empty(Current());
        Assert.Equal(["pointer-black"], DeviceAssetResolver.Available(d, "black", directory.FullName));
        var other = d with { Model = "Other", Id = "other" };
        Assert.Empty(DeviceAssetResolver.Available(other, d.Colorway, directory.FullName));
    }

    [Fact]
    public void EveryInstrumentHasAVectorPathIncludingFailedDecode()
    {
        static string Folder([System.Runtime.CompilerServices.CallerFilePath] string path = "") =>
            Path.Combine(Path.GetDirectoryName(path)!, "../../src/UniHub.UI");
        var source = File.ReadAllText(Path.Combine(Folder(), "Desktop.cs"));
        foreach (var name in new[] { "MouseArt", "KeyboardArt", "HeadsetArt", "MonitorArt", "GpuArt", "BoardArt", "AccessoryArt" })
            Assert.Contains(name, source);
        Assert.Contains("CoolerScreenArt", File.ReadAllText(Path.Combine(Folder(), "HardwareViews.cs")));
        var fallback = File.ReadAllText(Path.Combine(Folder(), "DeviceAssetImage.cs"));
        Assert.Contains("if (asset == null) return vector()", fallback);
        Assert.Contains("var fallback = vector()", fallback);
        Assert.Contains("ImageFailed", fallback);
    }

    [Fact]
    public void NonRgbaAndOversizedHeadersFallBack()
    {
        byte[] header = [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82,
            0, 0, 3, 132, 0, 0, 1, 179, 8, 6, 0, 0, 0, 0, 0, 0, 0];
        Assert.Equal((900, 435), DeviceAssetResolver.Png(header));
        Assert.Null(DeviceAssetResolver.Png(header[..20]));
        header[25] = 2;
        Assert.Null(DeviceAssetResolver.Png(header));
        header[25] = 6;
        header[17] = 1;
        Assert.Null(DeviceAssetResolver.Png(header));
    }

    [Fact]
    public void OnlyValidGlassCoordinatesEnableThePhotoOverlay()
    {
        var file = Path.Combine(directory.FullName, "monitor.json");
        foreach (var value in new[] { "{", "{}", """{"screen":[0.9,0,0.1,1]}""", """{"screen":[0,0,"bad",1]}""" })
        {
            File.WriteAllText(file, value);
            Assert.Null(DeviceAssetResolver.Glass(directory.FullName, "monitor"));
        }
        File.WriteAllText(file, """{"screen":[0.125,0.125,0.875,0.75]}""");
        Assert.Equal((0.125, 0.125, 0.75, 0.625), DeviceAssetResolver.Glass(directory.FullName, "monitor"));
    }
}
