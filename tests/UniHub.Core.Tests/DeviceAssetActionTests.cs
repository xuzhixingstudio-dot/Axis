using System.Collections.Immutable;
using UniHub.UI;

namespace UniHub.Core.Tests;

public sealed class DeviceAssetActionTests
{
    static readonly Device Mouse = new("pointer/1", "test", DeviceCategory.Pointer, "鼠标", "无线鼠标",
        ImmutableDictionary<CapabilityId, Slot>.Empty);
    static readonly byte[] Png = [137, 80, 78, 71, 13, 10, 26, 10];
    static readonly byte[] Jpeg = [255, 216, 255, 224];

    [Fact]
    public void ChineseModelNeedsNoFinishOrAsciiName()
    {
        Assert.Empty(DeviceAssetResolver.Candidates(Mouse, null));
        Assert.Matches("^custom_[0-9a-f]{32}$", Assert.Single(DeviceAssetResolver.DisplayKeys(Mouse)));
    }

    [Fact]
    public void KeyTracksIdentityAcrossModelChanges()
    {
        Assert.Equal(DeviceImageRules.Key(Mouse), DeviceImageRules.Key(Mouse with { Model = "Other", Colorway = "white" }));
        Assert.NotEqual(DeviceImageRules.Key(Mouse), DeviceImageRules.Key(Mouse with { Id = "pointer/2" }));
    }

    [Fact]
    public void NormalizationCollisionsAndPathsNeverBecomeFilenames()
    {
        var a = Mouse with { Id = "../../一", Model = "a b" };
        var b = Mouse with { Id = "../../二", Model = "a-b" };
        Assert.Equal(DeviceAssetResolver.ModelKey(a.Model), DeviceAssetResolver.ModelKey(b.Model));
        Assert.NotEqual(DeviceImageRules.Key(a), DeviceImageRules.Key(b));
        Assert.Matches("^custom_[0-9a-f]{32}$", DeviceImageRules.Key(a));
    }

    [Fact]
    public void CustomRefreshIsIndependentOfFinishAvailability()
    {
        var d = Mouse with { Model = "Desk Mouse", Id = "pointer", Colorway = "white",
            AvailableColorways = [new("white", "White", 0xffffff), new("black", "Black", 0)] };
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string root = folder.FullName;
            string key = DeviceImageRules.Key(d);
            var path = Path.Combine(root, key + ".png");
            Assert.Empty(DeviceAssetResolver.Revision(d, root));
            File.WriteAllBytes(path, Png);
            string revision = DeviceAssetResolver.Revision(d, root);
            Assert.Contains(key, revision);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-5));
            Assert.NotEqual(revision, DeviceAssetResolver.Revision(d, root));
            Assert.False(DeviceAssetResolver.Offers(d, "white", root));
            Assert.False(DeviceAssetResolver.Offers(d, "black", root));
            File.WriteAllBytes(Path.Combine(root, "desk-mouse-white.png"), Png);
            Assert.True(DeviceAssetResolver.Offers(d, "white", root));
            Assert.False(DeviceAssetResolver.Offers(d, "black", root));
            Assert.Equal([key, "desk-mouse-white", "pointer-white"], DeviceAssetResolver.DisplayKeys(d));
            File.Delete(path);
            Assert.DoesNotContain(key, DeviceAssetResolver.Revision(d, root));
            Assert.Equal("desk-mouse-white", Assert.Single(DeviceAssetResolver.Available(d, "white", root)));
        }
        finally { folder.Delete(true); }
    }

    [Theory]
    [InlineData(".PNG", true, true)]
    [InlineData(".jpg", false, true)]
    [InlineData(".JPEG", false, true)]
    [InlineData(".png", false, false)]
    [InlineData(".jpg", true, false)]
    [InlineData(".exe", true, false)]
    [InlineData(".png.jpg", true, false)]
    public void ExtensionMustMatchSignature(string extension, bool png, bool expected) =>
        Assert.Equal(expected, DeviceImageRules.Accepts(extension, 1024, png ? Png : Jpeg));

    [Fact]
    public void TruncatedFilesLackEndMarkers()
    {
        byte[] end = [0, 0, 0, 0, 73, 69, 78, 68, 174, 66, 96, 130];
        Assert.True(DeviceImageRules.Complete(true, end));
        Assert.False(DeviceImageRules.Complete(true, end[..11]));
        Assert.True(DeviceImageRules.Complete(false, [255, 217]));
        Assert.False(DeviceImageRules.Complete(false, [255, 216]));
    }

    [Fact]
    public void SizeAndTruncatedMagicFailBeforeDecode()
    {
        Assert.True(DeviceImageRules.Accepts(".png", DeviceImageRules.MaxInput, Png));
        Assert.False(DeviceImageRules.Accepts(".jpg", DeviceImageRules.MaxInput + 1, Jpeg));
        Assert.False(DeviceImageRules.Accepts(".png", 32, Png));
        Assert.False(DeviceImageRules.Accepts(".png", 512, Png[..7]));
        Assert.False(DeviceImageRules.Accepts(".jpg", 512, [255, 216, 0]));
    }

    [Theory]
    [InlineData(0, 20, 4)]
    [InlineData(20000, 1, 4)]
    [InlineData(8000, 4001, 4)]
    [InlineData(8000, 4000, 8)]
    [InlineData(uint.MaxValue, uint.MaxValue, 4)]
    public void RefusesExcessiveDecode(uint width, uint height, int stride) =>
        Assert.Throws<InvalidDataException>(() => DeviceImageRules.Fit(width, height, stride));

    [Theory]
    [InlineData(8000, 4000, 1600, 800)]
    [InlineData(3000, 4000, 1200, 1600)]
    [InlineData(16, 12, 16, 12)]
    [InlineData(1, 16000, 1, 1600)]
    public void FitNeverUpscalesOrDropsAnAxis(uint w, uint h, uint x, uint y) =>
        Assert.Equal((x, y), DeviceImageRules.Fit(w, h, 4));

    [Fact]
    public void TransparencyUsesAlphaNotDarkOrWhiteRgb()
    {
        Assert.False(DeviceImageRules.Transparent([0, 0, 0, 255, 255, 255, 255, 255]));
        Assert.True(DeviceImageRules.Transparent([255, 255, 255, 255, 0, 0, 0, 254]));
        Assert.True(DeviceImageRules.Transparent([255, 255, 255, 0]));
        Assert.Throws<InvalidDataException>(() => DeviceImageRules.Transparent([0, 0, 0]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReceiptBindsTheSavedPngAndPresentation(bool transparent)
    {
        var receipt = DeviceImageRules.Stamp(Png, transparent);
        Assert.Equal(transparent, DeviceImageRules.ReadStamp(Png, new MemoryStream(receipt)));
        Assert.Throws<InvalidDataException>(() => DeviceImageRules.ReadStamp(Jpeg, new MemoryStream(receipt)));
        Assert.Throws<InvalidDataException>(() => DeviceImageRules.ReadStamp(Png, new MemoryStream(receipt[..32])));
        receipt[32] = 2;
        Assert.Throws<InvalidDataException>(() => DeviceImageRules.ReadStamp(Png, new MemoryStream(receipt)));
    }

    [Fact]
    public void UndoIsOpaqueAndSessionScoped()
    {
        var session = new DeviceImageUndo();
        var token = session.Remember("device", Png, true);
        Assert.Null(new DeviceImageUndo().Lookup(token));
        Assert.Null(session.Lookup(token + "0"));
        Assert.Null(session.Lookup("device"));
        Assert.Equal(("device", Png, true), session.Lookup(token));
        session.Clear();
        Assert.Null(session.Lookup(token));
    }

    [Fact]
    public void SupersededTokensCannotOverwriteAnotherCopy()
    {
        var session = new DeviceImageUndo();
        var old = session.Remember("first", Png, false);
        var current = session.Remember("second", Png, true);
        Assert.Null(session.Lookup(old));
        Assert.Equal("second", session.Lookup(current)?.Key);
    }

    [Fact]
    public void CommandsAreLocalizedAndUseIslandPalette()
    {
        foreach (var entry in new[] { Loc.PickImage, Loc.RestoreImage, Loc.UndoImage, Loc.ImageInvalid, Loc.ImageFailed, Loc.ImageRestored })
        {
            Assert.Matches("[一-鿿]", entry.Zh);
            Assert.Matches("[a-zA-Z]", entry.En);
            Assert.DoesNotMatch("[一-鿿]", entry.En);
        }
        static string Read([System.Runtime.CompilerServices.CallerFilePath] string path = "") =>
            File.ReadAllText(Path.Combine(Path.GetDirectoryName(path)!, "../../src/UniHub.UI/MainWindow.Images.cs"));
        var source = Read();
        Assert.Contains("if (imageActions == null) return;", source);
        Assert.Contains("P.IslandInset, P.OnIslandInset", source);
        Assert.DoesNotMatch("\"#?[0-9a-fA-F]{6}\"", source);
    }
}
