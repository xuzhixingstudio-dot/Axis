using System.Text.Json;
using UniHub.Adapter.PointerHid;
using Endpoint = UniHub.Adapter.PointerHid.Endpoint;
using Led = UniHub.Adapter.PointerHid.DongleIndicator;

namespace UniHub.Adapter.Peripherals.Tests;

public sealed class ViperLiveUnlockTests : IDisposable
{
    private static readonly Endpoint Vendor = new(0x1532, 0xE6, 4, 0xFF13, 1, 62, 62, 62);
    private static readonly DongleIndicators Original = new(Led.ConnectionQuality, Led.Battery, Led.PollingRate);
    private static readonly DongleIndicators Changed = Original with { Third = Led.Off };
    private readonly string directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
    private readonly JsonDocument capture = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(
        AppContext.BaseDirectory, "fixtures", "viper-v4-live-unlocked.json")));
    private JsonElement Reports => capture.RootElement.GetProperty("reports");
    private int next = 11; // Radio queries 0..10 are skipped after the receiver reports link-down.
    private int linkReads, firmwareReads;
    private byte[]? local;
    private bool simulateNewReceiver;
    private readonly JsonElement link = JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(Path.Combine(
        AppContext.BaseDirectory, "fixtures", "viper-reference-synapse.json"))).GetProperty("receiverRecheck")
        .GetProperty("reports").EnumerateArray().Single(r => r.GetProperty("request").GetString()![16..18] == "B8");

    // Replay the exact Windows buffers. No HID handles or live writes in the test suite.
    private Driver Replay(Action<int, byte[]>? alter = null) => new(() =>
        ([ProbeTests.Receiver, Vendor], new ViperSession(request =>
        {
            if (request[8] == 0xB8)
            {
                linkReads++;
                Assert.Equal(Convert.FromHexString(link.GetProperty("request").GetString()!), request);
                local = Convert.FromHexString(link.GetProperty("response").GetString()!);
                if (simulateNewReceiver) local[1] = 4;
                return true;
            }
            if (request[8] == 0x93)
            {
                firmwareReads++;
                Assert.Equal(Convert.FromHexString(Reports[19].GetProperty("request").GetString()!), request);
                local = Convert.FromHexString(Reports[19].GetProperty("responses")[0].GetString()!);
                if (simulateNewReceiver)
                {
                    local[10] = 4;
                    local[89] = Codec.Xor(local);
                }
                return true;
            }
            Assert.Equal(Convert.FromHexString(Reports[next].GetProperty("request").GetString()!), request);
            return true;
        }, reply =>
        {
            if (local != null)
            {
                local.CopyTo(reply, 0);
                local = null;
                return true;
            }
            Convert.FromHexString(Reports[next].GetProperty("responses")[0].GetString()!).CopyTo(reply, 0);
            alter?.Invoke(next, reply);
            next++;
            return true;
        }, ms => Assert.Equal(60, ms), () => { }, true) { ReceiverPath = "receiver-a" }), directory);

    [Fact]
    public void SleepingPollOnlyReadsLinkAndPreservesLocalData()
    {
        using var driver = Replay();
        driver.Pull(true);
        driver.Pull(true);
        Assert.Equal(2, linkReads);
        Assert.Equal(1, firmwareReads);
        Assert.Equal(12, next);
        Assert.Equal(new Version(1, 2, 1, 0), driver.Receiver!.Firmware);
        Assert.False(driver.Receiver.Connected);
        Assert.Equal(Original, driver.Indicators);
        Assert.True(driver.Presence.ReceiverOnline);
        Assert.Equal(WirelessState.Sleeping, driver.Presence.Wireless);
        Assert.Null(driver.ReadSynapse());
        Assert.Empty(driver.Readings);
    }

    [Fact]
    public void LinkTimeoutStopsRadioQueriesAndUsesActualReceiverFirmware()
    {
        simulateNewReceiver = true;
        using var driver = Replay();
        driver.Pull(true);
        Assert.Equal(1, linkReads);
        Assert.Equal(1, firmwareReads);
        Assert.Equal(12, next);
        Assert.Empty(driver.Readings);
        Assert.Equal(new Version(1, 4, 1, 0), driver.Receiver!.Firmware);
        Assert.Equal(Original, driver.Receiver.Indicators);
        Assert.Equal(Access.Read, driver.DpiAccess);
    }

    [Fact]
    public void LocalIndicatorsRoundTripWithoutGrantingRadioAccess()
    {
        using var driver = Replay();
        var device = UniHub.Host.PeripheralReads.Mouse(driver);
        Assert.Equal(Access.ReadWrite, device.Capabilities[CapabilityId.ReceiverIndicators].Access);
        Assert.Equal(Original, driver.Indicators);
        Assert.Empty(driver.Readings);
        Assert.Null(driver.Battery);
        Assert.Null(driver.CurrentDpi);
        Assert.Null(driver.Stages);
        Assert.Null(driver.Current);
        Assert.Null(driver.SleepSeconds);
        Assert.Null(driver.LowBatteryPercent);
        Assert.Equal(Outcome.Applied, driver.WriteIndicators(Changed));
        Assert.Equal(Changed, driver.Indicators);
        Assert.Equal(Outcome.Applied, driver.WriteIndicators(Original));
        Assert.Equal(Original, driver.Indicators);
        Assert.Equal(WirelessState.Sleeping, driver.Presence.Wireless);
        Assert.Equal(Outcome.Locked, driver.WriteDpiXY(850, 850));
        Assert.Equal(Outcome.Locked, driver.Write(new(1000)));
        Assert.Equal(Outcome.Locked, driver.WriteSleep(120));
        Assert.Equal(Outcome.Locked, driver.WriteThreshold(10));
        Assert.Equal(18, next);
        Assert.Empty(Directory.EnumerateFiles(directory));
        driver.Release();
        Assert.Null(driver.Indicators);
        Assert.Equal(Outcome.Locked, driver.WriteIndicators(Changed));
    }

    [Theory]
    [InlineData(11)] // initial GET
    [InlineData(12)] // preflight GET
    public void OtherTransactionsNeverAuthorizeReceiverWrites(int index)
    {
        using var driver = Replay((i, reply) => { if (i == index) reply[2] ^= 1; });
        driver.Pull(includeIndicators: true);
        Assert.Equal(Outcome.Locked, driver.WriteIndicators(Changed));
        Assert.Equal(index + 1, next);
        Assert.Equal(Access.Read, driver.IndicatorAccess);
    }

    [Theory]
    [InlineData(13)] // stale SET echo despite a correct GET
    [InlineData(14)] // stale GET despite a correct SET echo
    public void MismatchRequiresExplicitRecheckEvenWhenRadioIsDown(int index)
    {
        using var driver = Replay((i, reply) =>
        {
            if (i != index) return;
            reply[11] = (byte)Led.PollingRate;
            reply[89] = Codec.Xor(reply);
        });
        driver.Pull(includeIndicators: true);
        Assert.Equal(Outcome.ReadbackMismatch, driver.WriteIndicators(Changed));
        Assert.Equal(Health.Degraded, driver.IndicatorHealth);
        Assert.Equal(Outcome.Locked, driver.WriteIndicators(Original));
        Assert.Equal(15, next);
        // Replay the two independent matching GETs for the displayed state.
        next = index == 13 ? 14 : 17;
        Assert.True(driver.Recheck(ViperSetting.Indicators));
        Assert.Equal(Access.ReadWrite, driver.IndicatorAccess);
        Assert.Equal(Access.Read, driver.DpiAccess);
        Assert.Empty(Directory.EnumerateFiles(directory));
    }

    [Fact]
    public void TimingsAndCountersPreserveCorrelatedTimeouts()
    {
        var delays = new HashSet<int>();
        foreach (var item in Reports.EnumerateArray())
        {
            var request = Convert.FromHexString(item.GetProperty("request").GetString()!);
            var response = Convert.FromHexString(Assert.Single(item.GetProperty("responses").EnumerateArray()).GetString()!);
            Assert.True(Codec.ValidFrame(request));
            Assert.Equal(0, request[1]);
            Assert.Equal(request[6], response[6]);
            Assert.Equal(request[3..89].Aggregate(0, (xor, b) => xor ^ b), request[89]);
            int command = request[7] * 256 + request[8];
            Assert.True(request[8] >= 0x80 || command == 0x0715);
            Assert.Equal((byte)(command is 0x0795 or 0x0715 or 0x0093 ? 2 : 4),
                RazerHidCodec.Status(request, response));
            if (command == 0x0780 && request[2] == 31)
                delays.Add(item.GetProperty("delayMs").GetInt32());
        }
        Assert.Equal([20, 40, 60, 80], delays.Order());
    }

    public void Dispose()
    {
        capture.Dispose();
        if (Directory.Exists(directory)) Directory.Delete(directory);
    }
}
