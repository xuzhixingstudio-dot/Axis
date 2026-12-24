using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using UniHub.Core.Protocols;
using UniHub.Host;
using UniHub.Shared;

namespace UniHub.Ipc.Tests;

public sealed class FriendlyDeviceDiscoveryTests
{
    private const string Parent = @"USB\VID_046D&PID_C547\ZetaEight";
    private static readonly HubSnapshot Empty = new(ImmutableDictionary<string, Device>.Empty, [], [],
        null, null, false, false, []);
    private static string Packs([CallerFilePath] string source = "") =>
        Path.GetFullPath("../../protocols/packs", Path.GetDirectoryName(source)!);
    private static ProtocolDiagnostics Discover(params InventoryEntry[] entries) =>
        new(new(Packs(), Path.Join(Packs(), "absent")), () => entries);

    private static InventoryEntry Receiver(string? name = null, string parent = Parent, ushort length = 20) =>
        new(new(0x046D, 0xC547, 2, 0xFF00, 1) { InputLength = length, OutputLength = length }, parent, name);

    private static InventoryEntry[] Composite(string parent = Parent) =>
    [
        new(new(0x046D, 0xC547, 0, 1, 2), parent),
        new(new(0x046D, 0xC547, 1, 1, 6), parent),
        Receiver("USB Receiver", parent, 7),
        Receiver("Logitech G Receiver", parent, 20)
    ];

    [Fact]
    public void FourCollectionsRetainTheirEvidenceOnOneCard()
    {
        var entries = Composite();
        var card = Assert.Single(Discover(entries).ReadCards());
        Assert.Matches("^[0-9A-F]{32}$", card.PhysicalGroupKey);
        Assert.All(entries, e => Assert.Equal(card.PhysicalGroupKey, e.PhysicalGroupKey));
        Assert.Equal("Logitech G Receiver", card.FriendlyName);
        Assert.Equal([0, 1, 2, 2], card.Find<HidSummary>()!.Collections.Select(c => c.Interface));
    }

    [Fact]
    public void TwoIdenticalReceiversAreSeparateAndStableAfterReordering()
    {
        var entries = Composite().Concat(Composite(Parent + "B")).ToArray();
        var first = Discover(entries).ReadCards();
        var second = Discover(entries.Reverse().ToArray()).ReadCards();
        Assert.Equal(2, first.Select(d => d.Id).Distinct().Count());
        Assert.Equal(2, first.Select(d => d.PhysicalGroupKey).Distinct().Count());
        Assert.Equal(first.Select(d => d.Id).Order(), second.Select(d => d.Id).Order());
        Assert.All(second, card => Assert.Equal(4, card.Find<HidSummary>()!.Collections.Length));
    }

    [Fact]
    public void ParentCaseAndCollectionLossDoNotChangeIdentity()
    {
        var single = Assert.Single(Discover(Receiver(parent: Parent.ToLowerInvariant())).ReadCards());
        Assert.Equal(Assert.Single(Discover(Composite()).ReadCards()).Id, single.Id);
    }

    [Fact]
    public void MissingParentDoesNotClaimAnotherReceiversIdentity()
    {
        var cards = Discover(Receiver(), Receiver(parent: ""), Receiver(parent: " ", length: 7)).ReadCards();
        Assert.Equal(2, cards.Length);
        var unknown = Assert.Single(cards, d => d.PhysicalGroupKey == null);
        Assert.Equal("protocol/046D:C547", unknown.Id);
        Assert.Equal(2, unknown.Find<HidSummary>()!.Collections.Length);
        Assert.Single(cards, d => d.PhysicalGroupKey != null);
    }

    [Fact]
    public void OverviewAndReloadCountPhysicalDevicesOnceIncludingUnknownDevices()
    {
        var entries = Composite().Append(new(new(0xABCD, 123, 0), "other"))
            .Append(new(new(0xABCD, 123, 1), "other")).ToArray();
        var diagnostics = Discover(entries);
        Assert.Single(diagnostics.ReadCards());
        foreach (bool reload in new[] { false, true })
        {
            var overview = diagnostics.Inspect(Empty, reload);
            Assert.Equal((0, 1, 1), (overview.Exact, overview.Family, overview.Unknown));
            Assert.Equal(1, overview.Packs.Sum(p => p.Matches));
        }
    }

    [Fact]
    public void ExportHasOneMatchedCollectionPerReceiverAndNoLocalIdentity()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var diagnostics = new ProtocolDiagnostics(new(Packs(), folder.FullName), () => Composite(), folder.FullName);
            var card = Assert.Single(diagnostics.ReadCards());
            diagnostics.Inspect(Empty, false);
            string json = File.ReadAllText(diagnostics.Export());
            using var document = JsonDocument.Parse(json);
            var row = Assert.Single(document.RootElement.EnumerateArray());
            Assert.Equal("FF00", row.GetProperty("usagePage").GetString());
            Assert.Equal("Family", row.GetProperty("matchStatus").GetString());
            Assert.DoesNotContain(card.PhysicalGroupKey!, json);
            Assert.DoesNotContain(card.FriendlyName!, json);
            Assert.DoesNotContain("ZetaEight", json);
        }
        finally { folder.Delete(true); }
    }

    [Theory]
    [InlineData("  Logitech   G502 X  ", "Logitech G502 X")]
    [InlineData("罗技 无线接收器", "罗技 无线接收器")]
    [InlineData("Keychron Q1 Pro", "Keychron Q1 Pro")]
    public void CleanProductBecomesTitle(string product, string expected)
    {
        var card = Assert.Single(Discover(Receiver(product)).ReadCards());
        Assert.Equal(expected, card.FriendlyName);
        Assert.Equal(expected, card.Model);
    }

    [Theory]
    [InlineData(@"C:\Users\private-user\Receiver")]
    [InlineData(@"\\?\hid#vid_046d&pid_c547#private")]
    [InlineData("/Users/private-user/receiver")]
    [InlineData("Receiver S/N:SECRET42")]
    [InlineData("Receiver SN ABC123")]
    [InlineData("Receiver SNZ42")]
    [InlineData("Receiver S.N. ABC")]
    [InlineData("Receiver 192.168.1.20")]
    [InlineData("Receiver serial number ABC")]
    [InlineData("Receiver 序列号 ABC")]
    [InlineData("Receiver 123456789")]
    [InlineData("Receiver AA-BB-CC-DD-EE-FF")]
    [InlineData("Receiver zeTaEight")]
    [InlineData("046D:C547")]
    [InlineData("Mouse\u202e123")]
    [InlineData("Mouse\0Private")]
    public void SuspectMetadataNeverReachesSnapshot(string product)
    {
        var entry = Receiver(product);
        Assert.Null(entry.Product);
        var card = Assert.Single(Discover(entry).ReadCards());
        Assert.DoesNotContain("ZetaEight", JsonSerializer.Serialize(card));
        Assert.DoesNotContain(product, card.FriendlyName!);
    }

    [Fact]
    public void FamilyNameAndVidPidStayOutOfTitleAndNoDpiIsInvented()
    {
        var card = Assert.Single(Discover(Receiver("USB Receiver")).ReadCards());
#if HIDPP_PROBE
        Assert.Equal("Logitech Receiver", card.FriendlyName);
#endif
        Assert.DoesNotContain("046D", card.Model);
        Assert.DoesNotContain("hidpp2", card.Model);
        Assert.Contains("046D:C547", card.Details);
        Assert.False(card.CanReadNow);
        Assert.False(card.CanControlNow);
        Assert.Null(card.Find<Dpi>());
        Assert.IsType<HidSummary>(Assert.Single(card.Capabilities).Value.Value);
    }

    [Fact]
    public void ViaKeyboardAlsoRequiresRealBinding()
    {
        var card = Assert.Single(Discover(new InventoryEntry(new(0x1234, 1, 0, 0xFF60, 0x61)
            { InputLength = 33, OutputLength = 33 }, "keyboard")).ReadCards());
        Assert.Equal("VIA 键盘", card.FriendlyName);
        Assert.False(card.CanReadNow);
        Assert.False(card.CanControlNow);
    }

#if HIDPP_PROBE
    [Fact]
    public void ComplementaryReportLengthsOnDifferentCollectionsCannotCreateACard()
    {
        var first = new HardwareFingerprint(0x046D, 0xC547, 2, 0xFF00, 1) { InputLength = 7, OutputLength = 20 };
        var second = first with { Interface = 3, InputLength = 20, OutputLength = 7 };
        Assert.Empty(Discover(new(first, Parent), new(second, Parent)).ReadCards());
    }
#endif

    [Fact]
    public void DedicatedAdapterAndBlockedBootloaderNeverGetDiscoveryCards()
    {
        var diagnostics = Discover(new(new(0x1532, 0x00E6, 3, 0x000C, 1, 91), "dedicated"),
            new(new(0x0451, 0xACE1, 0, 0xFF60, 0x61, 33), "blocked"));
        Assert.Empty(diagnostics.ReadCards());
    }

    [Fact]
    public async Task UnclaimedReceiverRejectsDpiWithoutDispatchingToHardware()
    {
        var diagnostics = Discover(Composite());
        var card = Assert.Single(diagnostics.ReadCards());
        using var rig = new LiveControlRig(additional: [card]);
        using var hub = new UnifiedLiveHubClient(rig.Client, false, protocols: diagnostics);
        var state = await hub.PullAsync();
        Assert.False(state.Devices[card.Id].CanReadNow);
        var reply = await hub.ExecuteAsync(new Write(card.Id, new SetDpi([800], 0)));
        Assert.Equal(Outcome.Locked, reply.Outcome);
        Assert.Empty(rig.Calls);
        Assert.Empty(rig.Packets);
    }

    // This adapter links the same INVENTORY_HID source as Host. Inspect its compiled native
    // surface without invoking any Windows entry point on the test machine.
    private static Type Scanner => typeof(Adapter.LiveScreenGuard.DeskProbe).Assembly
        .GetType("UniHub.Host.Inventory.WindowsHid", throwOnError: true)!;

    [Fact]
    public void MetadataScannerHasNoHidReportOrSerialApi()
    {
        var methods = Scanner.GetMethods(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static)
            .Where(m => m.GetCustomAttribute<DllImportAttribute>() != null).Select(m => m.Name).Order().ToArray();
        string[] allowed = ["CM_Get_Device_IDW", "CM_Get_Parent", "CM_Get_DevNode_PropertyW", "CreateFileW",
            "SetupDiGetClassDevsW", "SetupDiEnumDeviceInterfaces", "SetupDiGetDeviceInterfaceDetailW",
            "SetupDiDestroyDeviceInfoList", "HidD_GetHidGuid", "HidD_GetPreparsedData", "HidD_FreePreparsedData", "HidP_GetCaps"];
        Assert.Equal(allowed.Order(), methods);
    }

    [Fact]
    public void OnlyMatchingUsbParentQualifiesNotTheInterfaceOrHub()
    {
        var isParent = Scanner.GetMethod("PhysicalParent", BindingFlags.NonPublic | BindingFlags.Static)!
            .CreateDelegate<Func<string, ushort, ushort, bool>>();
        Assert.True(isParent(Parent.ToLowerInvariant(), 0x046D, 0xC547));
        Assert.False(isParent(@"USB\VID_046D&PID_C547&MI_02\child", 0x046D, 0xC547));
        Assert.False(isParent(@"HID\VID_046D&PID_C547\child", 0x046D, 0xC547));
        Assert.False(isParent(@"USB\VID_046D&PID_C548\other", 0x046D, 0xC547));
    }

    [Fact]
    public async Task ExistingReadOnlyAndWritableBindingsRemainUsable()
    {
        using var rig = new LiveControlRig(additional: Discover(Composite()).ReadCards());
        var state = await rig.Pull();
        Assert.True(state.Devices["gpu"].CanReadNow);
        Assert.False(state.Devices["gpu"].CanControlNow);
        Assert.True(state.Devices["audio"].CanReadNow);
        Assert.True(state.Devices["audio"].CanControlNow);
    }

    [Theory]
    [InlineData(null, "未配置")]
    [InlineData("8.8.8.8", "配置无效")]
    public async Task UnconfiguredTelevisionIsOnlyASetupEntry(string? address, string status)
    {
        var tv = Television.Create(address, Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json"));
        using var rig = new LiveControlRig(bindings: [tv]);
        using var hub = new UnifiedLiveHubClient(rig.Client, false);
        var device = (await hub.PullAsync()).Devices["tv"];
        Assert.False(device.Connected);
        Assert.False(device.CanReadNow);
        Assert.False(device.CanControlNow);
        Assert.Equal("添加网络电视", device.FriendlyName);
        var screen = device.Find<DisplayNetworkControl>()!;
        Assert.StartsWith(status, screen.Status);
        Assert.Null(screen.Ip);
        Assert.False(screen.NeedsPairing);
        Assert.Equal(Outcome.Locked, tv.Apply(new ControlScreen(ScreenAction.Pair)));
        Assert.Empty(rig.Packets);
    }

    [Fact]
    public async Task EnteringPrivateAddressAllowsOnlyExplicitPairing()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var tv = Television.Create(null, Path.Combine(folder.FullName, "tv.json"));
            using var rig = new LiveControlRig(bindings: [tv]);
            using var hub = new UnifiedLiveHubClient(rig.Client, false);
            await hub.PullAsync();
            var reply = await hub.ExecuteAsync(new ConfigureScreen("192.168.1.10", 3001, null));
            Assert.True(reply.Success);
            var device = reply.State.Devices["tv"];
            Assert.True(device.Find<DisplayNetworkControl>()!.NeedsPairing);
            Assert.Equal(Access.ReadWrite, device.Capabilities[CapabilityId.DisplayNetworkControl].Access);
            Assert.Equal(Outcome.Locked, tv.Apply(new ControlScreen(ScreenAction.Standby)));
            Assert.Empty(rig.Packets);
        }
        finally { folder.Delete(true); }
    }
}
