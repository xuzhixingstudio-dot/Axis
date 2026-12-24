using System.Text.Json;

namespace UniHub.Tier2.Tests;

internal static class Samples
{
    public static byte[] Load(string adapter, string file) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "UniHub.Adapter." + adapter, "fixtures", file));
}

public sealed class ManifestTests
{
    [Theory]
    [InlineData("MagneticKeyboard")]
    [InlineData("OpenRgbBridge")]
    [InlineData("LiveScreenGuard")]
    public void ManifestLocksTierTwoWrites(string adapter)
    {
        string id = "UniHub.Adapter." + adapter;
        using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, id, "manifest.json")));
        var root = document.RootElement;
        Assert.Equal(id, root.GetProperty("id").GetString());
        Assert.Equal(2, root.GetProperty("tier").GetInt32());
        Assert.Equal("Read", root.GetProperty("access").GetString());
        Assert.True(root.GetProperty("writeLocked").GetBoolean());
    }
}
