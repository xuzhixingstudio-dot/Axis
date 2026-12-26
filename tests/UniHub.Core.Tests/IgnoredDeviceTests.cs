using UniHub.Core.Protocols;

namespace UniHub.Core.Tests;

public sealed class IgnoredDeviceTests : IDisposable
{
    private readonly DirectoryInfo root = TestDirectory.CreateRoot();
    private IgnoredDeviceStore Store => new(root.FullName);
    private string FilePath => Path.Combine(root.FullName, "ignored-devices.json");
    private static readonly IgnoredDevice First = new("ABCD:0001", "Mouse");
    private static readonly IgnoredDevice Second = new("1234:0002", "Keyboard");
    public void Dispose() => root.Delete(true);

    [Fact]
    public void OnlyAsciiVidPidWithANonzeroVendorIsAccepted()
    {
        Assert.True(IgnoredDevice.TryParseVidPid("aBcd:0000", out var vid, out var pid));
        Assert.Equal("ABCD:0000", IgnoredDevice.FormatVidPid(vid, pid));
        foreach (var id in new[] { null, "", "0000:1234", "１２３４:abcd", "1234:abcd ", " ABC:0001",
            "1234/0001", "1234:0001/serial", "1234:000G", "123:00001", "1234:000\0", "1234:0x01" })
            Assert.False(IgnoredDevice.TryParseVidPid(id, out _, out _));
    }

    [Theory]
    [InlineData("0DB0:E5C3", false)]
    [InlineData("2188:7112", false)]
    [InlineData("0451:ACE1", true)]
    [InlineData("3679:0001", true)]
    [InlineData("18D1:D002", true)]
    [InlineData("1781:0E3A", true)]
    [InlineData("5E2A:71B4", true)]
    public void ExactExclusionsCannotBeAddedRestoredOrInjected(string id, bool blocked)
    {
        Assert.True(IgnoredDevice.TryParseVidPid(id, out var vid, out var pid));
        Assert.Equal(blocked, HidExclusion.Blocked(vid, pid));
        Assert.Equal(!blocked, HidExclusion.NonControl(vid, pid));
        Assert.False(HidExclusion.Excluded(vid, (ushort)(pid + 1)));
        Assert.False(HidExclusion.Excluded(vid, (ushort)(pid - 1)));
        Assert.Throws<InvalidDataException>(() => Store.Update([new(id, "HID")], [], out _));
        Assert.Throws<InvalidDataException>(() => Store.Update([], [id], out _));
        Assert.False(File.Exists(FilePath));
        File.WriteAllText(FilePath, $$"""{"version":1,"devices":[{"id":"{{id}}","localName":"HID"}]}""");
        Assert.Throws<InvalidDataException>(() => Store.Load());
    }

    [Fact]
    public void MergeIsSortedAndOnlyReturnsNewIdsWithoutPersistingUnsafeNames()
    {
        var stale = Store;
        Assert.Empty(stale.Load());
        Assert.False(HidExclusion.Excluded(0x1377, 0x8048));
        Assert.False(HidExclusion.Excluded(0x0FD9, 0x009B));
        Store.Update([First], [], out _);
        var saved = stale.Update([First with { Id = "abcd:0001" }, Second with { LocalName = @"C:\secret" },
            new("1377:8048", "  Studio   Audio "), new("0FD9:009B", "Serial 123456")], [], out var added);
        Assert.Equal(["1234:0002", "1377:8048", "0FD9:009B"], added.ToArray());
        Assert.Equal(["0FD9:009B", "1234:0002", "1377:8048", "ABCD:0001"], saved.Select(d => d.Id));
        Assert.Equal(["HID", "HID", "Studio Audio", "Mouse"], saved.Select(d => d.LocalName));
        Assert.Equal(saved.ToArray(), Store.Load().ToArray());
        Assert.DoesNotContain("secret", File.ReadAllText(FilePath));
        Assert.Equal(First, Assert.Single(Store.Update([], added, out _)));
        Assert.Empty(root.GetFiles("*.tmp"));
        Assert.False(File.Exists(Path.Join(root.FullName, "state.json")));
    }

    [Theory]
    [InlineData("ignored-devices.json")]
    [InlineData("ignored-devices.lock")]
    public void BusyListOrGuardDoesNotLoseOldEntries(string name)
    {
        Store.Update([First], [], out _);
        var original = File.ReadAllBytes(FilePath);
        using (File.Open(Path.Join(root.FullName, name), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            if (name.EndsWith(".json", StringComparison.Ordinal)) Assert.ThrowsAny<IOException>(() => Store.Load());
            Assert.ThrowsAny<IOException>(() => Store.Update([Second], [], out _));
            Assert.ThrowsAny<IOException>(() => Store.Update([], [First.Id], out _));
        }
        Assert.Equal(original, File.ReadAllBytes(FilePath));
        Assert.Equal([Second, First], Store.Update([Second], [], out _).ToArray());
    }

    [Fact]
    public void NeverOverwriteBadStructureUnknownVersionsOrOversizeData()
    {
        Store.Update([First], [], out _);
        var good = File.ReadAllText(FilePath);
        foreach (var original in new[] { good[..^1], good.Replace("\"version\":1", "\"version\":2"),
            good.Replace("ABCD:0001", "malformed"), good.Replace("Mouse", "ViGEm"), good.Replace("Mouse", "uuycinput"),
            good + new string(' ', IgnoredDeviceStore.MaxBytes), "{}", "null", """{"version":1,"devices":[null]}""",
            """{"version":1,"devices":[],"version":1}""", """{"version":1,"devices":[],"extra":12}""",
            """{"version":1,"devices":[{"id":"ABCD:0001","localName":null}]}""" })
        {
            File.WriteAllText(FilePath, original);
            Assert.Throws<InvalidDataException>(() => Store.Load());
            Assert.Throws<InvalidDataException>(() => Store.Update([Second], [], out _));
            Assert.Throws<InvalidDataException>(() => Store.Update([], [First.Id], out _));
            Assert.Equal(original, File.ReadAllText(FilePath));
        }
        Assert.Empty(root.GetFiles("*.tmp"));
    }

    [Fact]
    public void LimitsAreEnforcedBeforeReplacement()
    {
        Store.Update([First], [], out _);
        var old = File.ReadAllBytes(FilePath);
        var batch = Enumerable.Range(1, 256).Select(i => new IgnoredDevice($"{i:X4}:0001", "HID"));
        Assert.Throws<InvalidDataException>(() => Store.Update(batch, [], out _));
        Assert.Throws<InvalidDataException>(() => Store.Update(batch.Take(200).Select(d =>
            d with { LocalName = new string('鼠', 80) }), [], out _));
        Assert.Equal(old, File.ReadAllBytes(FilePath));
        Assert.Equal(256, Store.Update(batch.Take(255), [], out _).Length);
    }

    [Theory]
    [InlineData("folder")]
    [InlineData("ignored-devices.lock")]
    [InlineData("ignored-devices.json")]
    public void RejectsLinkedFilesAndDirectories(string name)
    {
        Assert.Throws<ArgumentException>(() => new IgnoredDeviceStore("relative"));
        Assert.Throws<ArgumentException>(() => new IgnoredDeviceStore(Path.Join(root.FullName, "..", "other")));
        var link = Path.Join(root.FullName, name);
        var target = root.CreateSubdirectory("target");
        TestDirectory.CreateLink(link, target.FullName);
        try
        {
            var store = name == "folder" ? new IgnoredDeviceStore(link) : Store;
            if (name != "ignored-devices.lock") Assert.Throws<UnauthorizedAccessException>(() => store.Load());
            Assert.Throws<UnauthorizedAccessException>(() => store.Update([First], [], out _));
            Assert.Empty(target.GetFileSystemInfos());
        }
        finally { Directory.Delete(link); }
    }
}
