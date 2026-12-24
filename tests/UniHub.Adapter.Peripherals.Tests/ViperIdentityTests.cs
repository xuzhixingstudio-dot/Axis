using System.Text;
using UniHub.Adapter.PointerHid;

namespace UniHub.Adapter.Peripherals.Tests;

public sealed class ViperIdentityTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
    private readonly List<byte[]> requests = [];
    private string identity = "RZ01-05630200-R3U1";
    private bool asleep;
    private bool refuse;

    public void Dispose() { if (Directory.Exists(directory)) Directory.Delete(directory, true); }

    [Theory]
    [InlineData("RZ01-05630100", "black")]
    [InlineData("RZ01-05630200-R3G1", "white")]
    [InlineData("RZ01-05630300-R3U1", null)] // esports green, no declared finish
    [InlineData("RZ01-05120200-R3G1", null)] // another product
    [InlineData("XRZ01-05630200", null)]
    [InlineData("RZ01-056302001", null)]
    [InlineData("PM0000H000000000000000", null)] // the format real units report carries no finish
    [InlineData("", null)]
    [InlineData(null, null)]
    public void OnlyThePublishedProductNumberSelectsAFinish(string? text, string? expected) =>
        Assert.Equal(expected, ViperIdentity.Colorway(text));

    [Fact]
    public void QueryIsTheStandardReadOnlyGet()
    {
        var request = ViperV4.Identity();
        Assert.Equal("1F000000160082", Convert.ToHexString(request[2..9]));
        Assert.True(request.AsSpan(9, 80).IndexOfAnyExcept((byte)0) < 0);
        Assert.True(Codec.ValidFrame(request));
    }

    // Answers the wireless V4 family with a one-stage table so the mouse counts as awake.
    private bool Receive(byte[] reply)
    {
        var request = requests[^1];
        request.CopyTo(reply, 0);
        bool id = request[7] == 0 && request[8] == 0x82;
        reply[1] = asleep ? (byte)4 : id && refuse ? (byte)5 : (byte)2;
        if (reply[1] == 2)
        {
            string? args = (request[7], request[8]) switch
            {
                (4, 0x86) => "01010101064006400000", (7, 0x83) => "012C", (7, 0x81) => "4D", (7, 0x80) => "0080",
                (7, 0x84) => "0000", (0, 0xC0) => "0108", (0, 0x81) => "0103", (4, 0x85) => "0006400640", (7, 0x95) => "010203",
                _ => null
            };
            if (args != null) Convert.FromHexString(args).CopyTo(reply, 9);
            if (request[7] == 0 && request[8] == 0xC0) reply[6] = 2;
            if (id) Encoding.ASCII.GetBytes(identity.PadRight(22, '\0')).CopyTo(reply, 9);
        }
        reply[89] = Codec.Xor(reply);
        return true;
    }

    private Driver Create() => new(() => ([ProbeTests.Receiver], new ViperSession(request =>
    {
        requests.Add(request.ToArray());
        return true;
    }, Receive, _ => { }, () => { }, true)), directory);

    private int Asked => requests.Count(r => r[7] == 0 && r[8] == 0x82);

    [Fact]
    public void AwakeMouseIsAskedOnceAndTheTextNeverReachesTheSnapshot()
    {
        using var driver = Create();
        asleep = true;
        var device = UniHub.Host.PeripheralReads.Mouse(driver);
        Assert.Equal(0, Asked); // sleeping: no extra radio request, no delay
        Assert.Null(device.Colorway);

        asleep = false;
        device = UniHub.Host.PeripheralReads.Mouse(driver);
        Assert.Equal(("white", ColorwaySources.Hardware), (device.Colorway, device.ColorwaySource));
        Assert.DoesNotContain("0563", string.Join(' ', device.Details.Append(device.Label).Append(device.Model)));

        asleep = true;
        device = UniHub.Host.PeripheralReads.Mouse(driver);
        Assert.Equal("white", device.Colorway); // remembered through radio sleep
        Assert.Equal(1, Asked);
        Assert.All(requests, r => Assert.True(r[8] >= 0x80));
    }

    [Fact]
    public void RefusedOrOpaqueIdentityNeitherRetriesNorLocksSettings()
    {
        refuse = true;
        using var driver = Create();
        for (int i = 0; i < 3; i++) Assert.Null(UniHub.Host.PeripheralReads.Mouse(driver).Colorway);
        Assert.Equal(1, Asked);
        Assert.Equal(Access.ReadWrite, driver.DpiAccess);
        Assert.Equal(Access.ReadWrite, driver.SleepAccess);
    }
}
