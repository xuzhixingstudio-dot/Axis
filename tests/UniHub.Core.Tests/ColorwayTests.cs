using System.Collections.Immutable;
using UniHub.Core.Protocols;
using UniHub.UI;

namespace UniHub.Core.Tests;

[Collection("UI language")]
public sealed class ColorwayTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("UniHub-colorways-");
    private static readonly HardwareFingerprint Pointer = new(0x1532, 0x00E6, 3, 0x000C, 1, 91);
    private static readonly HardwareFingerprint Keyboard = new(0x0B05, 0x1C7D, 1, 0xFF00, 1, 65);
    private string Saved => Path.Combine(root.FullName, "state", "device-colorways.json");
    private ColorwayStore Store => new(Path.Combine(root.FullName, "state"));

    public void Dispose() => root.Delete(recursive: true);

    private static string Packs()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir!.FullName, "UniHub.sln"))) dir = dir.Parent;
        return Path.Combine(dir.FullName, "protocols", "packs");
    }

    private DevicePackLoader Loader => new(Packs(), Path.Combine(root.FullName, "packs"));
    private DeviceAppearance Appearance() => new(Loader, Store,
        d => d.Id switch { "pointer" => Pointer, "he" => Keyboard, _ => null });

    private static Device Device(string id) => new(id, "test", DeviceCategory.Pointer, "", "Test",
        ImmutableDictionary<CapabilityId, Slot>.Empty);
    private static HubSnapshot Snapshot(params Device[] devices) => new(devices.ToImmutableDictionary(d => d.Id),
        [], [], null, null, false, false, []);

    [Fact]
    public void BuiltInPacksDeclareTheReferenceFinishes()
    {
        var matcher = new ProtocolMatcher(Loader.Load());
        (HardwareFingerprint Device, string Default, string[] Keys)[] expected =
        [
            (Pointer, "white", ["white", "black"]),
            (Pointer with { Pid = 0x00E5 }, "white", ["white", "black"]),
            (Keyboard, "red", ["red", "black", "white"]),
            (new(0x054C, 0x0FA8, 5, 0xFF04, 1, 64), "black", ["black", "white"]),
            (new(0x10DE, 0x2B87, Nvml: true), "black", ["black"]),
            (new(DisplayEdid: "SNY0838"), "black", ["black"]),
            (new(0x0DB0, 0x0076, 0, 0xFF00, 1, 761, ReportId: 80), "black-gold", ["black-gold"])
        ];
        foreach (var (device, standard, keys) in expected)
        {
            var set = matcher.Colorways(device);
            Assert.Equal(standard, set!.Default);
            Assert.Equal(keys, set.Options.Select(o => o.Key));
        }
        Assert.Equal(new ColorwayOption("red", "熔岩红", 0xC8282B) { LabelEn = "Lava red" },
            matcher.Colorways(Keyboard)!.Options[0]);
        Assert.Null(matcher.Colorways(Pointer with { Pid = 0xABCD }));
    }

    [Fact]
    public void PackThenHardwareThenUserAndRestoreAutomatic()
    {
        var appearance = Appearance();
        var asleep = appearance.Decorate(Snapshot(Device("pointer"), Device("he"), Device("other")));
        Assert.Equal(("white", ColorwaySources.Pack), (asleep.Devices["pointer"].Colorway, asleep.Devices["pointer"].ColorwaySource));
        Assert.Equal("red", asleep.Devices["he"].Colorway);
        Assert.Equal((null, null), (asleep.Devices["other"].Colorway, asleep.Devices["other"].ColorwaySource));

        var awake = appearance.Decorate(Snapshot(Device("pointer").WithDetectedColorway("black")));
        var mouse = awake.Devices["pointer"];
        Assert.Equal(("black", ColorwaySources.Hardware), (mouse.Colorway, mouse.ColorwaySource));

        Assert.Equal(Outcome.Applied, appearance.Choose(mouse, "white"));
        mouse = appearance.Decorate(awake).Devices["pointer"];
        Assert.Equal(("white", ColorwaySources.User), (mouse.Colorway, mouse.ColorwaySource));
        Assert.Equal("white", Appearance().Decorate(awake).Devices["pointer"].Colorway); // after a restart

        // Decorating an already decorated snapshot still remembers what the hardware said.
        Assert.Equal(Outcome.Applied, appearance.Choose(mouse, null));
        mouse = appearance.Decorate(Snapshot(mouse)).Devices["pointer"];
        Assert.Equal(("black", ColorwaySources.Hardware), (mouse.Colorway, mouse.ColorwaySource));
    }

    [Fact]
    public void UndeclaredChoicesAndDetectionsNeverWin()
    {
        var appearance = Appearance();
        var device = appearance.Decorate(Snapshot(Device("he").WithDetectedColorway("pink"))).Devices["he"];
        Assert.Equal(("red", ColorwaySources.Pack), (device.Colorway, device.ColorwaySource));
        Assert.Equal(Outcome.Invalid, appearance.Choose(device, "pink"));
        Assert.Equal(Outcome.Invalid, appearance.Choose(device, "../red"));
        Assert.False(File.Exists(Saved));
        Assert.Null(Device("x").WithDetectedColorway("../x").Colorway);
        Assert.Equal("blue", Colorways.Resolve(Device("x").WithDetectedColorway("blue"), null, null).Colorway);
    }

    [Fact]
    public void UserPackCanAddAFinishAndReloadAppliesIt()
    {
        var appearance = Appearance();
        var snapshot = Snapshot(Device("pointer"));
        Assert.Equal("white", appearance.Decorate(snapshot).Devices["pointer"].Colorway);
        Directory.CreateDirectory(Path.Combine(root.FullName, "packs"));
        void Pack(string colors) => File.WriteAllText(Path.Combine(root.FullName, "packs", "local.json"), $$"""
            {"version":1,"id":"local-pointer","license":"MIT","verifiedOnHardware":false,
             "forbiddenOpcodes":["firmware","bootloader","flash","ota","bios","vbios"],
             "rules":[{"protocolFamily":"hid-feature-90","vid":"1532","pid":"00E6","interface":3,"usagePage":"000C",
               "usage":"0001","reportLength":91,"permission":"read","capabilities":["dpi"]{{colors}}}]}
            """);
        Pack("""
            ,"defaultColorway":"black","colorways":[{"key":"black","label":"黑","swatch":"#1F1F1F"}]
            """);
        Assert.Equal("white", appearance.Decorate(snapshot).Devices["pointer"].Colorway);
        appearance.Reload();
        var custom = appearance.Decorate(snapshot).Devices["pointer"];
        Assert.Equal("black", custom.Colorway);
        var legacy = Assert.Single(custom.AvailableColorways);
        Assert.Null(legacy.LabelEn);
        Pack("""
            ,"defaultColorway":"black","colorways":[{"key":"black","label":"黑","labelEn":"Midnight","swatch":"#1F1F1F"}]
            """);
        appearance.Reload();
        var finish = Assert.Single(appearance.Decorate(snapshot).Devices["pointer"].AvailableColorways);
        Assert.Equal(legacy with { LabelEn = "Midnight" }, finish);
        var previous = Loc.Current;
        try
        {
            Loc.Select(new(Language.En));
            Assert.Equal("Midnight", Loc.FinishLabel(finish));
            Assert.Equal("Black", Loc.FinishLabel(legacy));
            Loc.Select(new(Language.Zh));
            Assert.Equal("黑", Loc.FinishLabel(finish));
        }
        finally { Loc.Select(new(previous)); }
        Pack("");
        appearance.Reload();
        Assert.Equal("white", appearance.Decorate(snapshot).Devices["pointer"].Colorway);
    }

    [Theory]
    [InlineData("""
        ,"defaultColorway":"red"
        """)]
    [InlineData("""
        ,"colorways":[]
        """)]
    [InlineData("""
        ,"defaultColorway":"red","colorways":[{"key":"blue","label":"蓝","swatch":"#0000FF"}]
        """)]
    [InlineData("""
        ,"colorways":[{"key":"../x","label":"x","swatch":"#0000FF"}]
        """)]
    [InlineData("""
        ,"colorways":[{"key":"x","label":"x","swatch":"blue"}]
        """)]
    [InlineData("""
        ,"colorways":[{"key":"x","label":" ","swatch":"#0000FF"}]
        """)]
    [InlineData("""
        ,"colorways":[{"key":"x","label":"黑","labelEn":" Black","swatch":"#000000"}]
        """)]
    [InlineData("""
        ,"colorways":[{"key":"x","label":"黑","labelEn":"12345678901234567","swatch":"#000000"}]
        """)]
    [InlineData("""
        ,"colorways":[{"key":"x","label":"黑","labelEn":42,"swatch":"#000000"}]
        """)]
    [InlineData("""
        ,"colorways":[{"key":"x","label":"x","swatch":"#0000FF","file":"C:/x.png"}]
        """)]
    [InlineData("""
        ,"colorways":[{"key":"x","label":"x","swatch":"#0000FF"},{"key":"x","label":"y","swatch":"#0000FF"}]
        """)]
    public void MalformedDeclarationsRejectThePack(string colors)
    {
        Directory.CreateDirectory(Path.Combine(root.FullName, "packs"));
        File.WriteAllText(Path.Combine(root.FullName, "packs", "bad.json"), $$"""
            {"version":1,"id":"bad","license":"MIT","verifiedOnHardware":false,
             "forbiddenOpcodes":["firmware","bootloader","flash","ota","bios","vbios"],
             "rules":[{"protocolFamily":"hidpp2","vid":"046D","pid":"BEEF","permission":"read","capabilities":["dpi"]{{colors}}}]}
            """);
        var report = Loader.Load();
        Assert.Single(report.Diagnostics);
        Assert.DoesNotContain(report.Packs, p => p.Id == "bad");
    }

    [Fact]
    public void DamagedOrHostileFilesOnlyLoseTheirOwnChoices()
    {
        Assert.Empty(Store.Load());
        var choices = ImmutableDictionary<string, string>.Empty.Add("pointer", "black").Add(@"display/\\?\DISPLAY#SNY0838#1", "black");
        Assert.True(Store.TrySave(choices));
        Assert.Equal(choices.Order(Comparer<KeyValuePair<string, string>>.Create((a, b) => string.CompareOrdinal(a.Key, b.Key))),
            Store.Load().OrderBy(c => c.Key, StringComparer.Ordinal));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(Saved)!));
        Assert.False(Store.TrySave(choices.Add("he", "../red")));
        Assert.Equal(2, Store.Load().Count);
        File.WriteAllText(Saved, """{"version":1,"choices":{"pointer":"black","he":"../../x","headset":null}}""");
        Assert.Equal("pointer", Assert.Single(Store.Load()).Key);
        foreach (var text in new[] { "{", "{}", "[]", """{"version":2,"choices":{"pointer":"black"}}""", new string(' ', 70_000) })
        {
            File.WriteAllText(Saved, text);
            Assert.Empty(Store.Load());
        }
    }

    [Fact]
    public void LinkedFolderIsNeitherReadNorWritten()
    {
        var real = root.CreateSubdirectory("real");
        var link = Path.Combine(root.FullName, "link");
        try { Directory.CreateSymbolicLink(link, real.FullName); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; } // no link privilege
        var choices = ImmutableDictionary<string, string>.Empty.Add("pointer", "black");
        Assert.True(new ColorwayStore(real.FullName).TrySave(choices));
        Assert.Empty(new ColorwayStore(link).Load());
        Assert.False(new ColorwayStore(link).TrySave(choices.Clear()));
        Assert.Single(new ColorwayStore(real.FullName).Load());
    }

    [Fact]
    public async Task SandboxSwitchesFinishWithoutTouchingCapabilities()
    {
        using var hub = new MockHubClient();
        var before = (await hub.PullAsync()).Devices["he"];
        Assert.Equal(("red", ColorwaySources.Hardware), (before.Colorway, before.ColorwaySource));
        var after = (await hub.ExecuteAsync(new SetColorway("he", "black"))).State.Devices["he"];
        Assert.Equal(("black", ColorwaySources.User), (after.Colorway, after.ColorwaySource));
        Assert.Same(before.Capabilities, after.Capabilities);
        Assert.Equal(Outcome.Invalid, (await hub.ExecuteAsync(new SetColorway("he", "gold"))).Outcome);
        Assert.Equal(Outcome.NotFound, (await hub.ExecuteAsync(new SetColorway("none", "red"))).Outcome);
        Assert.Equal("red", (await hub.ExecuteAsync(new SetColorway("he", null))).State.Devices["he"].Colorway);
    }
}
