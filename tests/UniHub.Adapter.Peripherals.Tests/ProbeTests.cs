using P = UniHub.Adapter.PointerHid;
using H = UniHub.Adapter.HeadsetHid;
using G = UniHub.Adapter.GamepadHid;
using System.Text.Json;

namespace UniHub.Adapter.Peripherals.Tests;

public sealed class ProbeTests
{
    internal static readonly P.Endpoint Receiver = new(0x1532, 0xE6, 3, 12, 1, 0, 0, 91);
    private static readonly P.Endpoint Vendor = new(0x1532, 0xE6, 4, 0xFF13, 1, 62, 62, 62);
    internal static readonly H.Endpoint Control = new(0x054C, 0x0FA8, 5, 0xFF04, 1, 64, 64, 0);
    internal static readonly G.Endpoint Pad = new(0x054C, 0x0DF2, 3, 1, 5, 64, 63, 0);

    [Theory]
    [InlineData(0x0451, 0xACE1)]
    [InlineData(0x3679, 0x0001)]
    [InlineData(0x18D1, 0xD002)]
    [InlineData(0x1781, 0x0E3A)]
    [InlineData(0x5E2A, 0x71B4)]
    public void ForbiddenBeforeOpen(ushort vid, ushort pid)
    {
        string parent = $@"USB\VID_{vid:x4}&PID_{pid:x4}\REDACTED";
        Assert.True(P.WindowsHid.Forbidden(parent));
        Assert.True(H.WindowsHid.Forbidden(parent));
        Assert.True(G.WindowsHid.Forbidden(parent));
        Assert.False(P.Probe.Matches(Receiver with { Vid = vid, Pid = pid }));
        Assert.False(H.Probe.Matches(Control with { Vid = vid, Pid = pid }));
        Assert.False(G.Probe.Matches(Pad with { Vid = vid, Pid = pid }));
    }

    [Theory]
    [InlineData(@"ROOT\ViGEmBus\0000")]
    [InlineData(@"ROOT\uuycinput\0000")]
    public void RejectVirtualAncestors(string id)
    {
        Assert.True(P.WindowsHid.Forbidden(id));
        Assert.True(H.WindowsHid.Forbidden(id));
        Assert.True(G.WindowsHid.Forbidden(id));
        Assert.False(G.WindowsHid.Candidate(@"HID#VID_054C&PID_0DF2#" + id, out _, out _, out _));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(6)]
    public void AudioAndOtherInterfacesAreExcludedEvenWithCorrectCaps(int mi)
    {
        Assert.False(H.WindowsHid.Candidate($@"\\?\hid#vid_054c&pid_0fa8&mi_{mi:x2}&col01#",
            out _, out _, out _));
        Assert.False(H.Probe.Matches(Control with { Interface = mi }));
    }

    [Fact]
    public void NeverMatchIdentityOrInterfaceInInstanceSuffix()
    {
        Assert.False(H.WindowsHid.Candidate("HID#VID_054C&PID_0FA8#slot&MI_05#", out _, out _, out _));
        Assert.False(G.WindowsHid.Candidate("HID#OTHER#VID_054C&PID_0DF2#", out _, out _, out _));
    }

    [Theory]
    [InlineData("HID#VID_054C&PID_0FA8&MI_05&MI_03#")]
    [InlineData("HID#VID_054C&PID_0FA8&MI_00&MI_05#")]
    [InlineData("HID#VID_1532&PID_00E6&MI_04&MI_03#")]
    [InlineData("HID#VID_1532&PID_00E6&MI_04&COL0X#")]
    [InlineData("HID#VID_1532&PID_00E6&MI_04&VID_054C&PID_0FA8&MI_05#")]
    public void AmbiguousOrMalformedCollectionsAreRejectedBeforeOpen(string path)
    {
        Assert.False(P.WindowsHid.Candidate(path, out _, out _, out _));
        Assert.False(H.WindowsHid.Candidate(path, out _, out _, out _));
    }

    [Theory]
    [InlineData("viper-v4-pro-probe", 2)]
    [InlineData("inzone-h9-ii-probe", 1)]
    [InlineData("dualsense-edge-sample", 0)]
    public void ReplaySanitizedCapabilities(string fixture, int expected)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", fixture + ".json");
        using var file = JsonDocument.Parse(File.ReadAllText(path));
        var root = file.RootElement;
        Assert.Equal("Read", root.GetProperty("access").GetString());
        Assert.Equal("omitted", root.GetProperty("serialNumbers").GetString());
        Assert.Equal(0, root.GetProperty("reportsExchanged").GetInt32());
        if (fixture != "dualsense-edge-sample")
        {
            Assert.Equal(0, root.GetProperty("desiredAccess").GetInt32());
            Assert.True(root.GetProperty("lengthsIncludeReportId").GetBoolean());
        }
        int selected = 0;
        foreach (var e in root.GetProperty("endpoints").EnumerateArray())
        {
            var ids = e.GetProperty("id").GetString()!.Split(':');
            ushort vid = Convert.ToUInt16(ids[0], 16);
            ushort pid = Convert.ToUInt16(ids[1], 16);
            int mi = Convert.ToInt32(e.GetProperty("interface").GetString()![3..], 16);
            ushort page = Convert.ToUInt16(e.GetProperty("page").GetString(), 16);
            ushort usage = Convert.ToUInt16(e.GetProperty("usage").GetString(), 16);
            int input = e.GetProperty("inputBytes").GetInt32();
            int output = e.GetProperty("outputBytes").GetInt32();
            int feature = e.GetProperty("featureBytes").GetInt32();
            bool matches = fixture switch
            {
                "viper-v4-pro-probe" => P.Probe.Matches(new(vid, pid, mi, page, usage, input, output, feature)),
                "inzone-h9-ii-probe" => H.Probe.Matches(new(vid, pid, mi, page, usage, input, output, feature)),
                _ => G.Probe.Matches(new(vid, pid, mi, page, usage, input, output, feature))
            };
            Assert.Equal(e.GetProperty("selected").GetBoolean(), matches);
            if (matches) selected++;
        }
        Assert.Equal(expected, selected);
    }

    [Fact]
    public void HeadsetSelectsOnlyControlCollection()
    {
        Assert.True(H.WindowsHid.Candidate(@"\\?\hid#vid_054c&pid_0fa8&mi_05&col03#", out _, out _, out _));
        Assert.True(H.Probe.Matches(Control));
        var reference = Control with { Page = 0xFF13, InputBytes = 62, OutputBytes = 62 };
        Assert.False(H.Probe.Matches(reference));
        Assert.True(H.Probe.ReferenceOnly(reference));
        Assert.False(H.Probe.Matches(Control with { OutputBytes = 62 }));
        Assert.False(H.Probe.Matches(Control with { Page = 0x000C }));
    }

    [Fact]
    public void ReceiverDoesNotImplyMouseAwakeOrSleeping()
    {
        Assert.True(P.WindowsHid.Candidate(@"HID#VID_1532&PID_00E6&MI_03#", out _, out _, out _));
        Assert.True(P.Probe.Matches(Vendor));
        Assert.False(P.Probe.Matches(Receiver with { FeatureBytes = 90 }));
        Assert.False(P.Probe.Matches(Receiver with { Interface = 4 }));
        Assert.Equal(new P.Presence(true, false, P.WirelessState.Unknown), P.Probe.Classify([Receiver]));
        Assert.Equal(new P.Presence(true, false, P.WirelessState.Sleeping),
            P.Probe.Classify([Receiver], P.WirelessState.Sleeping));
        Assert.Equal(new P.Presence(false, true, P.WirelessState.Unknown),
            P.Probe.Classify([Receiver with { Pid = 0xE5 }], P.WirelessState.Awake));
        Assert.False(P.Probe.Classify([]).ReceiverOnline);
    }

    [Theory]
    [InlineData(0x00E5)]
    [InlineData(0x00E6)]
    public void PointerRequiresEveryCapsFieldOnBothInterfaces(ushort pid)
    {
        foreach (var sample in new[] { Receiver, Vendor })
        {
            var endpoint = sample with { Pid = pid };
            Assert.True(P.WindowsHid.Candidate($@"\\?\hid#vid_1532&pid_{pid:x4}&mi_{endpoint.Interface:x2}#",
                out _, out _, out _));
            Assert.True(P.Probe.Matches(endpoint));
            Assert.False(P.Probe.Matches(endpoint with { Page = 1 }));
            Assert.False(P.Probe.Matches(endpoint with { Usage = 2 }));
            Assert.False(P.Probe.Matches(endpoint with { InputBytes = endpoint.InputBytes + 1 }));
            Assert.False(P.Probe.Matches(endpoint with { OutputBytes = endpoint.OutputBytes + 1 }));
            Assert.False(P.Probe.Matches(endpoint with { FeatureBytes = endpoint.FeatureBytes + 1 }));
        }
    }

    [Theory]
    [InlineData(0xFF04, 64)]
    [InlineData(0xFF13, 62)]
    public void HeadsetRequiresEveryCapsFieldIncludingAbsentFeature(ushort page, int bytes)
    {
        var endpoint = Control with { Page = page, InputBytes = bytes, OutputBytes = bytes };
        Func<H.Endpoint, bool> matches = page == 0xFF04 ? H.Probe.Matches : H.Probe.ReferenceOnly;
        Assert.True(matches(endpoint));
        Assert.False(matches(endpoint with { Interface = 3 }));
        Assert.False(matches(endpoint with { Page = 1 }));
        Assert.False(matches(endpoint with { Usage = 2 }));
        Assert.False(matches(endpoint with { InputBytes = bytes - 1 }));
        Assert.False(matches(endpoint with { OutputBytes = bytes - 1 }));
        Assert.False(matches(endpoint with { FeatureBytes = 1 }));
    }

    [Fact]
    public void GamepadNeedsEdgeIdentityAndGamepadUsage()
    {
        Assert.True(G.WindowsHid.Candidate(@"HID#VID_054C&PID_0DF2&MI_03#", out _, out _, out _));
        Assert.True(G.WindowsHid.Candidate(@"HID#{BT}_VID&0002054c_PID&0df2#", out _, out _, out _));
        Assert.True(G.Probe.Matches(Pad));
        Assert.True(G.Probe.Matches(Pad with { Interface = -1, InputBytes = 78 }));
        Assert.False(G.Probe.Matches(Pad with { Usage = 4 }));
        Assert.False(G.Probe.Matches(Pad with { Pid = 0x0CE6 }));
    }
}
