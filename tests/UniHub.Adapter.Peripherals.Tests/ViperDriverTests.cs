using Endpoint = UniHub.Adapter.PointerHid.Endpoint;
using UniHub.Adapter.PointerHid;

namespace UniHub.Adapter.Peripherals.Tests;

public sealed class ViperDriverTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "unihub-viper-" + Guid.NewGuid().ToString("N"));
    private readonly List<int> commands = [];
    private readonly List<int> delays = [];
    private readonly Queue<byte> statuses = [];
    private int receives, releases;
    private string dpi = "00032003200000";
    private string rate = "0108";
    private bool disconnect;
    private Action? onSet;
    private Endpoint[] endpoints = [ProbeTests.Receiver];

    private ViperSession Open()
    {
        byte[] request = [];
        return new(frame =>
        {
            Assert.True(Codec.ValidFrame(frame));
            request = frame;
            int command = frame[7] * 256 + frame[8];
            commands.Add(command);
            if (command is 0x405 or 0x40) onSet?.Invoke();
            return true;
        }, reply =>
        {
            receives++;
            if (disconnect) return false;
            Assert.All(reply, b => Assert.Equal(0, b));
            request.CopyTo(reply, 0);
            reply[1] = statuses.TryDequeue(out var status) ? status : (byte)2;
            var hex = commands[^1] switch
            {
                0x81 => "0102", 0x780 => "0080", 0x784 => "0001", 0x485 => dpi,
                0x85 => "02", 0xC0 => rate, 0x405 or 0x40 => null,
                _ => throw new InvalidDataException()
            };
            if (hex is not null)
            {
                reply[6] = (byte)(hex.Length / 2);
                Convert.FromHexString(hex).CopyTo(reply, 9);
            }
            reply[89] = Codec.Xor(reply);
            return true;
        }, delays.Add, () => releases++);
    }

    [Fact]
    public void HostProjectsSleepThenRealTelemetryAndIndependentPermissions()
    {
        using var mouse = Create();
        foreach (var _ in Enum.GetValues<Query>()) statuses.Enqueue(4);
        var asleep = Host.PeripheralReads.Mouse(mouse);
        Assert.Contains("休眠", asleep.Label);
        Assert.Empty(asleep.Capabilities);
        var awake = Host.PeripheralReads.Mouse(mouse);
        Assert.Equal(50, awake.Find<Battery>()!.Percent);
        Assert.Equal(800, Assert.Single(awake.Find<Dpi>()!.Stages));
        Assert.Equal(1000, awake.Find<PollingRate>()!.Hz);
        Assert.Equal("1.02", awake.Find<FirmwareHealth>()!.Version);
        Assert.Equal(Access.ReadWrite, awake.Capabilities[CapabilityId.Dpi].Access);
        Assert.Equal(Access.ReadWrite, awake.Capabilities[CapabilityId.PollingRate].Access);
        statuses.Enqueue(4);
        var mixed = Host.PeripheralReads.Mouse(mouse);
        Assert.All(mixed.Capabilities.Values, slot => Assert.Equal(Access.Read, slot.Access));
        Assert.DoesNotContain(commands, c => c is 0x405 or 0x40);
    }

    private Driver Create() => new(() => (endpoints, Open()), directory);

    [Fact]
    public void ManualSyncChecksTheLinkAgainBeforeTheNextTimerPoll()
    {
        var readbacks = new Dictionary<string, Func<Device, Patch, Device>>();
        var binding = Host.PeripheralReads.PointerBinding(readbacks, driver: Create());
        try
        {
            foreach (var _ in Enum.GetValues<Query>()) statuses.Enqueue(4);
            var asleep = binding.Read(null);
            Assert.Null(asleep.Find<Dpi>());
            var sync = new RefreshPointerPro();
            Assert.Equal(Outcome.Applied, binding.Apply(sync));
            var awake = readbacks[binding.Id](asleep, sync);
            Assert.Equal(800, Assert.Single(awake.Find<Dpi>()!.Stages));
            Assert.DoesNotContain(commands, c => c is 0x405 or 0x40);
        }
        finally { binding.Dispose(); }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(1)]
    [InlineData(4)]
    public void BusyRetriesOnlyTheReceiveOnce(byte final)
    {
        using var session = Open();
        statuses.Enqueue(1);
        statuses.Enqueue(final);
        var reading = session.Get(Query.GetPollRate2);
        Assert.Equal(final, reading.Status);
        Assert.Equal(final == 2 ? 1000 : (int?)null, reading.Value);
        Assert.Equal([0xC0], commands);
        Assert.Equal([60, 60], delays);
        Assert.Equal(2, receives);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(3)]
    [InlineData(0xFE)]
    public void ReceiverOnlineDoesNotProveWakeAndPollRestoresLiveValues(byte status)
    {
        using var driver = Create();
        Assert.Equal(Outcome.Locked, driver.Write(new(1000)));
        Assert.Equal(Outcome.Locked, driver.WriteDpiXY(100, 100));
        Assert.Empty(commands);
        foreach (var _ in Enum.GetValues<Query>()) statuses.Enqueue(status);
        driver.Pull();
        Assert.Equal(new Presence(true, false, WirelessState.Unknown), driver.Presence);
        Assert.Null(driver.Battery);
        Assert.Null(driver.CurrentDpi);
        Assert.Null(driver.Current);
        Assert.Equal(Access.Read, driver.Access);
        Assert.Equal(Access.Read, driver.DpiAccess);
        Assert.Equal(Outcome.Locked, driver.Write(new(1000)));
        Assert.Equal(Outcome.Locked, driver.WriteDpiXY(100, 100));
        Assert.Equal([0x81, 0x780, 0x784, 0x485, 0x85, 0xC0], commands);
        driver.Poll();
        Assert.Equal(WirelessState.Awake, driver.Presence.Wireless);
        Assert.Equal(new Battery(50, true), driver.Battery);
        Assert.Equal(new DpiStage(800, 800), driver.CurrentDpi);
        Assert.Equal(1000, driver.Current?.Hz);
        Assert.Equal(Access.ReadWrite, driver.Access);
        Assert.Equal(Access.ReadWrite, driver.DpiAccess);
        driver.Pause();
        driver.Poll();
        driver.Release();
        Assert.Equal(2, releases);
        Assert.Equal(12, commands.Count);
        Assert.Null(driver.Battery);
        Assert.Equal(Outcome.Locked, driver.Write(new(500)));
    }

    [Fact]
    public void LegacyGetAndInvalidDpiNeverAuthorizeV4Writes()
    {
        using var driver = Create();
        dpi = "00000000000000";
        rate = "0103";
        driver.Pull();
        Assert.Equal(500, driver.Readings[(int)Query.GetPollRate].Value);
        Assert.Equal(Outcome.Locked, driver.Write(new(500)));
        Assert.Equal(Outcome.Locked, driver.WriteDpiXY(800, 800));
        Assert.Equal(6, commands.Count);
    }

    [Fact]
    public void WiredPreflightAndBusySetRequireSeparateReadback()
    {
        endpoints = [ProbeTests.Receiver with { Pid = 0xE5 }];
        using var driver = Create();
        driver.Pull();
        Assert.True(driver.Presence.WiredOnline);
        Assert.Equal(Outcome.Invalid, driver.Write(new(250)));
        Assert.Equal(Outcome.Invalid, driver.WriteDpiXY(1200, 99));
        commands.Clear();
        onSet = () => { dpi = "00064003200000"; statuses.Enqueue(1); };
        Assert.Equal(Outcome.Applied, driver.WriteDpiXY(1600, 800));
        Assert.Equal(new DpiStage(1600, 800), driver.CurrentDpi);
        onSet = () => rate = "0101";
        Assert.Equal(Outcome.Applied, driver.Write(new(8000)));
        Assert.Equal(8000, driver.Current?.Hz);
        Assert.Equal([0x485, 0x405, 0x485, 0xC0, 0x40, 0xC0], commands);
        Assert.Equal(13, receives);
        Assert.False(driver.Locked);
        Assert.False(driver.DpiLocked);
        Assert.Empty(Directory.EnumerateFiles(directory));
    }

    [Fact]
    public void FreshTimeoutOrExternalChangeStopsBeforeSet()
    {
        using var driver = Create();
        driver.Pull();
        statuses.Enqueue(4);
        commands.Clear();
        Assert.Equal(Outcome.Locked, driver.Write(new(500)));
        Assert.Equal([0xC0], commands);
        Assert.Equal(Access.Read, driver.Access);
        driver.Poll();
        dpi = "00064006400000";
        commands.Clear();
        Assert.Equal(Outcome.Locked, driver.WriteDpiXY(1000, 1000));
        Assert.Equal([0x485], commands);
        Assert.False(Directory.Exists(directory));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MismatchPermanentlyLocksOnlyThatSettingAcrossReopen(bool isDpi)
    {
        using (var driver = Create())
        {
            driver.Pull();
            var result = isDpi ? driver.WriteDpiXY(800, 801) : driver.Write(new(500));
            Assert.Equal(Outcome.ReadbackMismatch, result);
            Assert.Equal(Access.Read, isDpi ? driver.DpiAccess : driver.Access);
            Assert.Equal(Health.Degraded, isDpi ? driver.DpiHealth : driver.PollingHealth);
            driver.Poll();
            Assert.Equal(isDpi, driver.DpiLocked);
            Assert.Equal(!isDpi, driver.Locked);
        }
        using var reopened = Create();
        reopened.Pull();
        Assert.Equal(Access.ReadWrite, isDpi ? reopened.Access : reopened.DpiAccess);
        Assert.Equal(Outcome.Locked, isDpi ? reopened.WriteDpiXY(800, 801) : reopened.Write(new(500)));
        Assert.Single(commands, c => c is 0x405 or 0x40);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MissingAckOrLostReadbackLatchesEvenIfTargetMatches(bool lostAck)
    {
        using var driver = Create();
        driver.Pull();
        commands.Clear();
        onSet = () =>
        {
            rate = "0101";
            if (lostAck) statuses.Enqueue(4);
            else disconnect = true;
        };
        Assert.Equal(Outcome.ReadbackMismatch, driver.Write(new(8000)));
        Assert.Equal([0xC0, 0x40, 0xC0], commands);
        Assert.Equal(Access.Read, driver.Access);
        Assert.True(driver.Locked);
    }

    [Fact]
    public void NeverExchangeOnMi04OrAmbiguousControlEndpoints()
    {
        using var driver = Create();
        endpoints = [new(0x1532, 0xE6, 4, 0xFF13, 1, 62, 62, 62)];
        driver.Pull();
        endpoints = [ProbeTests.Receiver, ProbeTests.Receiver];
        driver.Pull();
        Assert.Empty(commands);
        Assert.Equal(2, releases);
    }

    public void Dispose()
    {
        if (!Directory.Exists(directory)) return;
        foreach (string marker in Directory.EnumerateFiles(directory, "*.pending")) File.Delete(marker);
        Directory.Delete(directory);
    }
}
