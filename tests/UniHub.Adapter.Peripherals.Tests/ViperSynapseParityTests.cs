using UniHub.Adapter.PointerHid;
using Led = UniHub.Adapter.PointerHid.DongleIndicator;

namespace UniHub.Adapter.Peripherals.Tests;

public sealed partial class ViperSynapseParityTests
{
    // USBPcap prefixes from #2760 omit the Windows ID. Check the XOR independently of the codec.
    private static byte[] Frame(string prefix)
    {
        var frame = new byte[91];
        Convert.FromHexString(prefix).CopyTo(frame, 1);
        for (int i = 3; i < 89; i++) frame[89] ^= frame[i];
        return frame;
    }

    private static void AssertWire(byte[] actual, string prefix)
    {
        var expected = Frame(prefix);
        expected[2] = actual[2]; // transaction counters vary by connection
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void WiredStageSweepAndIndependentAxesUseTheSameTableFormat()
    {
        DpiTable wired = new(3, [new(400, 400), new(1234, 1234), new(12345, 12345), new(50000, 50000)]);
        AssertWire(Codec.EncodeDpi(wired),
            "001B0000001F0406010404000190019000000104D204D200000230393039000003C350C3500000");
        AssertWire(ViperV4.Stages(), "000100000050048601");
        var reply = Frame("021C000000500486010404010190019000000204D204D200000330393039000004C350C3500000");
        Assert.True(ViperV4.Same(wired, Codec.DecodeDpi(reply)));

        DpiTable five = new(4, [new(100, 101), new(800, 801), new(801, 800), new(12345, 23456), new(49999, 50000)]);
        var set = Codec.EncodeDpi(five);
        Assert.Equal(38, set[6]);
        Assert.Equal("04C34FC3500000", Convert.ToHexString(set[40..47]));
        Assert.True(ViperV4.Same(five, Codec.DecodeDpi(set)));
        AssertWire(Codec.EncodeDpi(new(0, [new(1600, 1601)])), "00020000000A040601010100064006410000");
        Assert.Throws<ArgumentOutOfRangeException>(() => Codec.EncodeDpi(five with { Stages = five.Stages.Add(new(500, 501)) }));
        Assert.Throws<InvalidDataException>(() => Codec.DecodeDpi(Frame("020100000050048601010100064006410000")));
    }

    [Theory]
    [InlineData(125, "40")]
    [InlineData(500, "10")]
    [InlineData(1000, "08")]
    [InlineData(2000, "04")]
    [InlineData(4000, "02")]
    [InlineData(8000, "01")]
    public void UsbAndRadioUseTheStoredTwoByteRate(int hz, string code)
    {
        AssertWire(Codec.EncodePolling(hz), "000000000002004001" + code);
        AssertWire(ViperV4.Read(Query.GetPollRate2, true), "00020000000200C00100");
        Assert.Equal(hz, Codec.DecodePolling(Frame("02020000000200C001" + code)));
        Assert.Throws<InvalidDataException>(() => Codec.DecodePolling(Frame("02020000000200C000" + code)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Codec.EncodePolling(250));
    }

    [Theory]
    [InlineData(60, "003C")]
    [InlineData(300, "012C")]
    [InlineData(600, "0258")]
    [InlineData(900, "0384")]
    public void SleepUsesBigEndianSecondsWithoutAStoreByte(int seconds, string word)
    {
        AssertWire(ViperV4.Sleep(), "0003000000020783");
        AssertWire(Codec.EncodeSleep(seconds), "0007000000020703" + word);
        Assert.Equal(seconds, Codec.DecodeSleep(Frame("0208000000020783" + word)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Codec.EncodeSleep(901));
        Assert.Throws<InvalidDataException>(() => Codec.DecodeSleep(Frame("0208000000020783003D")));
    }

    [Theory]
    [InlineData(5, "0D")]
    [InlineData(25, "40")]
    [InlineData(30, "4D")]
    [InlineData(50, "80")]
    [InlineData(100, "FF")]
    public void ThresholdUsesHalfUpRoundingBeyondTheLegacyClamp(int percent, string code)
    {
        AssertWire(ViperV4.Threshold(), "0004000000010781");
        AssertWire(Codec.EncodeThreshold(percent), "0009000000010701" + code);
        Assert.Equal(percent, Codec.DecodeThreshold(Frame("020A000000010781" + code)));
    }

    [Fact]
    public void ThresholdRejectsInvalidAndUnsettledFrames()
    {
        foreach (int value in new[] { 4, 101 }) Assert.Throws<ArgumentOutOfRangeException>(() => Codec.EncodeThreshold(value));
        for (int i = 5; i <= 100; i++) Assert.Equal(i, Codec.DecodeThreshold(Codec.EncodeThreshold(i)));
        foreach (var prefix in new[] { "02040000000107810C", "010400000001078140", "040400000001078140",
            "020400000002078140", "020400000001070140" })
            Assert.Throws<InvalidDataException>(() => Codec.DecodeThreshold(Frame(prefix)));
    }

    [Fact]
    public void DongleIndicatorOrderAndDocumentedReadbackAreOfflineOnly()
    {
        AssertWire(Codec.GetIndicators(), "001F000000030795000000");
        AssertWire(Codec.EncodeIndicators(new(Led.Off, Led.Battery, Led.PollingRate)), "001C000000030715000103");
        AssertWire(Codec.EncodeIndicators(new(Led.DpiStage, Led.Off, Led.Battery)), "0002000000030715040001");
        DongleIndicators defaults = new(Led.ConnectionQuality, Led.Battery, Led.PollingRate);
        AssertWire(Codec.EncodeIndicators(defaults), "0007000000030715020103");
        // Synthetic 07/95 (the archive records 07/15 and its ACK, not a successful 07/95).
        var reply = Frame("021F000000030795020103");
        Assert.Equal(defaults, Codec.DecodeIndicators(reply));
        reply[89] ^= 1;
        Assert.Throws<InvalidDataException>(() => Codec.DecodeIndicators(reply));
        Assert.Throws<ArgumentOutOfRangeException>(() => Codec.EncodeIndicators(defaults with { Second = (Led)5 }));
        foreach (var prefix in new[] { "021F000000030795020105", "021F0000000207950201",
            "021F000000030715020103", "041F000000030795020103" })
            Assert.Throws<InvalidDataException>(() => Codec.DecodeIndicators(Frame(prefix)));
    }

    [Fact]
    public void ReferenceSingleBatteryTimeoutDoesNotReportZeroPercent()
    {
        var reply = Frame("041F0000000207800000");
        Assert.Equal(0x85, reply[89]);
        var result = RazerHidQuery.Decode(Query.GetBatteryLevel, 31, reply);
        Assert.Equal((byte)4, result.Status);
        Assert.Null(result.Value);
    }

    [Fact]
    public void EvidenceKeepsUnsupportedFeaturesOutOfLiveWrites()
    {
        foreach (var feature in Enum.GetValues<ViperFeature>()) Assert.True(Enum.IsDefined(ViperSupport.Evidence(feature)));
        Assert.Equal(ProtocolVerificationState.NeedsCapture, ViperSupport.Evidence(ViperFeature.FrameSync));
        Assert.Equal(ProtocolVerificationState.NeedsCapture, ViperSupport.Evidence(ViperFeature.LowPowerRate));
        Assert.Equal(ProtocolVerificationState.NotAdvertised, ViperSupport.Evidence(ViperFeature.Polling250));
        Assert.Equal(ProtocolVerificationState.NotAdvertised, ViperSupport.Evidence(ViperFeature.ProfileSwitch));
        Assert.Equal(ProtocolVerificationState.ReferenceRoundTrip, ViperSupport.Evidence(ViperFeature.Indicators));
    }

    [Fact]
    public void ReceiverCaptureIsGetOnlyAndNeverExportsIdentity()
    {
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(Path.Combine(
            AppContext.BaseDirectory, "fixtures", "viper-reference-synapse.json")));
        foreach (var pass in new[] { doc.RootElement, doc.RootElement.GetProperty("receiverRecheck") })
        {
            Assert.Equal(0, pass.GetProperty("settingsWrites").GetInt32());
            foreach (var pair in pass.GetProperty("reports").EnumerateArray())
            {
                var request = Convert.FromHexString(pair.GetProperty("request").GetString()!);
                Assert.True(Codec.ValidFrame(request) && request[8] >= 128);
                if (request[8] == 0x92) Assert.False(pair.TryGetProperty("response", out _));
                if (!pair.TryGetProperty("response", out var hex)) continue;
                var reply = Convert.FromHexString(hex.GetString()!);
                Assert.Equal(pair.GetProperty("status").GetByte(), RazerHidCodec.Status(request, reply));
                if (request[8] == 0x93) Assert.Equal(new Version(1, 2, 1, 0), SynapseCodec.Firmware(reply[9..13]));
                if (request[8] == 0xB8) Assert.Equal(0, reply[9]);
                if (request[8] == 0x95) Assert.Equal(new DongleIndicators(Led.ConnectionQuality, Led.Battery, Led.PollingRate),
                    Codec.DecodeIndicators(reply));
                if (request[8] == 0x86) Assert.Equal(4, reply[1]);
            }
        }
    }

    [Theory]
    [InlineData(-44, "D4")]
    [InlineData(-1, "FF")]
    [InlineData(0, "00")]
    [InlineData(44, "2C")]
    public void SignedRotation(int degrees, string hex)
    {
        var value = new MouseRotation(true, degrees);
        var set = SynapseCodec.EncodeRotation(value);
        AssertWire(set, "001F000000030B140101" + hex);
        Assert.Equal(value, SynapseCodec.DecodeRotation(set[9..12]));
        Assert.Null(SynapseCodec.DecodeRotation([1, 1, 45]));
        Assert.Null(SynapseCodec.DecodeRotation([2, 1, 0]));
        Assert.Throws<ArgumentOutOfRangeException>(() => SynapseCodec.EncodeRotation(new(true, -45)));
    }

    [Fact]
    public void TrackingUsesZeroBasedIndependentHeights()
    {
        for (int lift = 2; lift <= 26; lift++)
        for (int land = 1; land < lift; land++)
        {
            var target = new Tracking(true, true, 3, lift, land);
            var rows = SynapseCodec.EncodeTracking(target);
            AssertWire(rows[0], "001F000000030B03000401");
            AssertWire(rows[1], "001F000000040B0B00040402");
            AssertWire(rows[2], $"001F0000000A0B050004{lift - 1:X2}{land - 1:X2}");
            Assert.Equal(target, SynapseCodec.DecodeTracking(rows[0][9..12], rows[1][9..13], rows[2][9..19]));
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => SynapseCodec.EncodeTracking(new(true, true, 3, 1, 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => SynapseCodec.EncodeTracking(new(true, true, 3, 27, 25)));
        Assert.Null(SynapseCodec.DecodeTracking([0, 4, 1], [0, 4, 4, 0], [0, 4, 2, 1, 0, 0, 0, 1, 0, 0]));
    }

    [Fact]
    public void SensitivityPagesMustBeCompleteOrderedAndFinite()
    {
        var points = SynapseCodec.Interpolate([new(0, 1), new(20, 1), new(50, 3), new(100, 3)]);
        Assert.Equal(1, points[1]);
        Assert.Equal(3, points[^1]);
        var linear = SynapseCodec.Interpolate([new(0, 1), new(50, 1.5), new(100, 2)]);
        Assert.Equal((float)(1 + 5d / 999), linear[0]);
        Assert.Equal((float)(1 + 995d / 999), linear[^1]);
        var rows = SynapseCodec.EncodeSensitivity(new(true, SensitivityMode.Custom, points));
        Assert.Equal(34, rows.Length);
        AssertWire(rows[0], "001F000000020B100101");
        AssertWire(rows[1], "001F000000020B110103");
        Assert.Equal("0103FA00080000803F0000803F", Convert.ToHexString(rows[2][9..22]));
        AssertWire(rows[^1], "001F000000250B130103FAF8020000404000004040");
        float[] actual = new float[250];
        for (int i = 2; i < rows.Length; i++)
        {
            Assert.True(Codec.ValidFrame(rows[i]));
            Assert.True(SynapseCodec.ReadPage((i - 2) * 8, rows[i][9..46], actual));
        }
        Assert.Equal(points.ToArray(), actual);
        Assert.False(SynapseCodec.ReadPage(0, rows[3][9..46], actual));
        Assert.False(SynapseCodec.ReadPage(0, rows[2][9..45], actual));
        Assert.Throws<ArgumentOutOfRangeException>(() => SynapseCodec.Interpolate([new(0, 1), new(0, 2)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => SynapseCodec.EncodeSensitivity(new(true, SensitivityMode.Custom,
            points.SetItem(128, float.NaN))));
        foreach (var mode in new[] { SensitivityMode.Classic, SensitivityMode.Natural, SensitivityMode.Jump })
        {
            Assert.Equal((byte)mode, SynapseCodec.EncodeSensitivity(new(true, mode, []))[1][10]);
            Assert.Equal(250, SynapseCodec.Interpolate(SynapseCodec.Template(mode).AsSpan()).Length);
        }
    }

    [Fact]
    public void MappingOnlyAllowsKnownSingleActions()
    {
        foreach (var button in Enum.GetValues<ViperButton>())
        foreach (var layer in Enum.GetValues<ButtonLayer>())
        {
            var slot = new ButtonSlot(button, layer);
            foreach (var binding in new ButtonBinding[] { new(BindingKind.Mouse, 2), new(BindingKind.Key, 9),
                new(BindingKind.DpiCycleUp), new(BindingKind.DpiClutch, 100, 50000), new(BindingKind.Media, 0xCD),
                new(BindingKind.DpiDown), new(BindingKind.Disabled) })
            {
                var row = ButtonCodec.Encode(slot, binding);
                Assert.True(Codec.ValidFrame(row));
                Assert.Equal(binding, ButtonCodec.Decode(slot, row[9..19]));
            }
        }
        ButtonSlot forward = new(ViperButton.Forward, ButtonLayer.Standard);
        AssertWire(ButtonCodec.Encode(forward, new(BindingKind.Key, 9)), "001F0000000A020C01050002020009000000");
        AssertWire(ButtonCodec.Encode(forward, new(BindingKind.HyperShift)), "001F0000000A020C0105000C01010000000000");
        Assert.Null(ButtonCodec.Decode(forward, Convert.FromHexString("01050003020009000000")));
        Assert.Null(ButtonCodec.Decode(new(ViperButton.Left, ButtonLayer.HyperShift), Convert.FromHexString("01010000000100000000")));
        Assert.Throws<ArgumentOutOfRangeException>(() => ButtonCodec.Encode(forward, new(BindingKind.Key, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => ButtonCodec.Encode(forward, new((BindingKind)99)));
    }

    [Fact]
    public void LocalMatcherScalesWithoutClipping()
    {
        Assert.Equal(1600, SensitivityMatcher.Match(800, 10, 5));
        Assert.Equal(401, SensitivityMatcher.Match(801, 1, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => SensitivityMatcher.Match(800, 1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => SensitivityMatcher.Match(50000, 2, 1));
    }

    private sealed class Mouse
    {
        internal readonly List<byte[]> Sent = [];
        internal bool Asleep, BadAck, DropWrite;
        internal Action<byte[]>? ChangeButtonReply;
        internal byte Angle;
        internal int Writes => Sent.Count(x => x[8] < 128);
        private readonly Dictionary<(int, int), byte[]> memory = [];

        internal Driver Create(bool wired = false) => new(() => ([ProbeTests.Receiver with { Pid = (ushort)(wired ? 0xE5 : 0xE6) }],
            new ViperSession(r => { Sent.Add(r); return true; }, Respond, _ => { }, () => { }, true)), Path.GetTempPath());

        private bool Respond(byte[] reply)
        {
            var request = Sent[^1];
            request.CopyTo(reply, 0);
            int op = request[7] * 256 + request[8];
            if (Asleep && op is not (0x93 or 0x92 or 0xB8 or 0x795)) { reply[1] = 4; return true; }
            reply[1] = 2;
            int index = op switch { 0xB13 or 0xB93 => request[12], 0x20C or 0x28C => 2 * request[10] + request[11], _ => 0 };
            if (request[8] < 128)
            {
                if (!DropWrite)
                {
                    if (op == 0xB14) Angle = request[11];
                    memory[(op + 128, index)] = request[9..(9 + request[6])];
                }
                if (BadAck) reply[2]++;
                return true;
            }
            byte[] data = op switch
            {
                0x81 => [1, 1], 0x82 => [], 0x87 => [1, 1, 1, 0], 0x93 => [1, 2, 1, 0], 0x92 => [65, 66],
                0xB8 => [(byte)(Asleep ? 0 : 1)], 0x796 => [4], 0x795 => [2, 1, 3],
                0x780 => [0, 128], 0x784 => [0, 1], 0x485 => [0, 3, 32, 3, 32],
                0x486 => [1, 1, 1, 1, 3, 32, 3, 32], 0xC0 => [1, 8], 0x783 => [0, 60], 0x781 => [77],
                0x58A or 0x580 => [1], 0x581 => [1, 1],
                0xB94 => [1, 1, Angle], 0xB83 => [0, 4, 1], 0xB8B => [0, 4, 1, 0], 0xB85 => [0, 4, 12, 11],
                0xB90 or 0xB91 => [1, 0], 0xB93 => [],
                0x28C => [1, request[10], request[11], 1, 1, request[10]],
                _ => throw new InvalidDataException($"Unexpected {op:X}")
            };
            if (op != 0xB94 && memory.TryGetValue((op, index), out var stored)) data = stored;
            if (op == 0x581) reply[6] = 2;
            data.CopyTo(reply, 9);
            if (op == 0x28C) ChangeButtonReply?.Invoke(reply);
            reply[89] = Codec.Xor(reply);
            return true;
        }
    }

    [Fact]
    public void ReceiverIsIndependentAndSleepCannotAuthorizeSettings()
    {
        var mouse = new Mouse { Asleep = true };
        using var driver = mouse.Create();
        driver.Pull();
        var info = driver.ReadReceiver()!;
        Assert.True(info.SerialAvailable);
        Assert.False(info.Connected);
        Assert.Null(info.Quality);
        Assert.Equal(new Version(1, 2, 1, 0), info.Firmware);
        Assert.Null(driver.ReadSynapse());
        Assert.Equal(Outcome.Locked, driver.WriteRotation(new(true, 10)));
        Assert.Equal(Outcome.Locked, driver.WritePolling(ViperLink.Wireless, 8000));
        Assert.Equal(0, mouse.Writes);
        mouse.Asleep = false;
        driver.Pull();
        Assert.Equal(ConnectionQuality.Green, driver.ReadReceiver()!.Quality);
        Assert.Equal(ViperLink.Wireless, driver.ActiveLink);
        Assert.Equal(Outcome.Locked, driver.WritePolling(ViperLink.Wired, 8000));
        using var wired = mouse.Create(true);
        wired.Pull();
        Assert.Null(wired.ReadReceiver());
        Assert.Equal(ViperLink.Wired, wired.ActiveLink);
        Assert.Equal(Outcome.Locked, wired.WritePolling(ViperLink.Wireless, 8000));
        mouse.Asleep = true;
        Assert.False(driver.ReadReceiver()!.Connected);
        Assert.Null(driver.ActiveLink);
        Assert.Equal(Outcome.Locked, driver.WritePolling(ViperLink.Wireless, 1000));
        Assert.Equal(0, mouse.Writes);
    }

    [Fact]
    public void AdvancedWritesRequireFreshBaselineAndStopOnFirstFailedRow()
    {
        var mouse = new Mouse();
        using var driver = mouse.Create();
        driver.Pull();
        var snapshot = driver.ReadSynapse()!;
        Assert.Equal(1, snapshot.Profiles!.Maximum);
        Assert.Equal((byte)1, snapshot.Profiles.Active);
        Assert.Equal(Outcome.Locked, driver.WriteButton(new(ViperButton.Left, ButtonLayer.Standard), new(BindingKind.Disabled)));
        mouse.Angle = 5;
        Assert.Equal(Outcome.Locked, driver.WriteRotation(new(true, 6)));
        Assert.Equal(0, mouse.Writes);
        driver.ReadSynapse();
        Assert.Equal(Outcome.Applied, driver.WriteRotation(new(true, -5)));
        Assert.Equal(Outcome.Locked, driver.WriteRotation(new(true, -4)));
        Assert.Equal(-5, driver.ReadSynapse()!.Rotation!.Value.Degrees);
        mouse.BadAck = true;
        Assert.Equal(Outcome.ReadbackMismatch, driver.WriteTracking(new(true, true, 2, 26, 25)));
        Assert.Equal(2, mouse.Writes);
        mouse.BadAck = false;
        driver.ReadSynapse();
        mouse.DropWrite = true;
        Assert.Equal(Outcome.ReadbackMismatch, driver.WriteRotation(new(true, 8)));
        Assert.Equal(3, mouse.Writes);
        Assert.Equal(-5, driver.LastEdit!.Rotation!.Value.Degrees);
        driver.Release();
        Assert.Null(driver.LastEdit);
        Assert.Null(driver.ReadSynapse());
    }

    [Fact]
    public void SingleSlotAfterPollTouchesOnlyTargetAndRetainsPrimaryClick()
    {
        var mouse = new Mouse();
        using var driver = mouse.Create();
        driver.Pull();
        var shown = driver.ReadSynapse()!;
        driver.Poll();
        mouse.Sent.Clear();
        var slot = new ButtonSlot(ViperButton.Forward, ButtonLayer.Standard);
        Assert.Equal(Outcome.Applied, driver.WriteButton(shown, slot, new(BindingKind.Key, 9)));
        Assert.Equal(new ButtonBinding(BindingKind.Key, 9), driver.LastEdit!.Buttons[slot]);
        Assert.Equal(shown.Buttons.Count, driver.LastEdit.Buttons.Count);
        var buttons = mouse.Sent.Where(r => r[7] == 2).ToArray();
        Assert.Equal(new byte[] { 0x8C, 0x0C, 0x8C, 0x8C }, buttons.Select(r => r[8]));
        Assert.All(buttons, r => Assert.Equal((byte)slot.Button, r[10]));
        Assert.Equal(Outcome.Locked, driver.WriteButton(shown, slot, new(BindingKind.Key, 10)));
        Assert.Equal(Outcome.Locked, driver.WriteButton(shown, new(ViperButton.Left, ButtonLayer.Standard), new(BindingKind.Disabled)));
        Assert.Equal(1, mouse.Writes);
        mouse.Sent.Clear();
        Assert.Equal(Outcome.Applied, driver.WriteRotation(shown, new(true, 5)));
        Assert.Equal(Outcome.Applied, driver.WriteTracking(shown, new(true, true, 2, 26, 25)));
        Assert.Equal(Outcome.Applied, driver.WriteSensitivity(shown, new(true, SensitivityMode.Natural, [])));
        Assert.DoesNotContain(mouse.Sent, r => r[7] == 2);
    }

    [Fact]
    public void AdvancedRoundTripsUseIndependentGets()
    {
        var mouse = new Mouse();
        using var driver = mouse.Create();
        driver.Pull();
        driver.ReadSynapse();
        var tracking = new Tracking(true, true, 2, 26, 25);
        Assert.Equal(Outcome.Applied, driver.WriteTracking(tracking));
        Assert.Equal(tracking, driver.ReadSynapse()!.Tracking);
        var slot = new ButtonSlot(ViperButton.Forward, ButtonLayer.HyperShift);
        var key = new ButtonBinding(BindingKind.Key, 9);
        Assert.Equal(Outcome.Applied, driver.WriteButton(slot, key));
        Assert.Equal(key, driver.ReadSynapse()!.Buttons[slot]);
        var samples = SynapseCodec.Interpolate([new(0, 1), new(20, 1.2), new(100, 1.5)]);
        Assert.Equal(Outcome.Applied, driver.WriteSensitivity(new(true, SensitivityMode.Custom, samples)));
        Assert.Equal(samples.ToArray(), driver.ReadSynapse()!.Sensitivity!.Samples.ToArray());
        Assert.Equal(38, mouse.Writes);
    }

    [Fact]
    public void ForegroundPolicyDebouncesAndDoesNotOwnAnExternalRate()
    {
        var engine = new SmartPolling(new(500, 4000), new(1000, 8000), TimeSpan.FromSeconds(1));
        int hz = 1000;
        List<int> changes = [];
        PollingTransition? Tick(int second) => engine.Tick(TimeSpan.FromSeconds(second), ViperLink.Wireless,
            () => hz, (_, value) => { changes.Add(value); hz = value; return Outcome.Applied; });
        engine.ForegroundChanged(true, TimeSpan.Zero);
        Assert.Null(Tick(0));
        engine.ForegroundChanged(false, TimeSpan.Zero);
        Assert.Null(Tick(1));
        engine.ForegroundChanged(true, TimeSpan.FromSeconds(2));
        Assert.Equal(8000, Tick(3)?.ActualHz);
        Assert.Null(Tick(4));
        engine.ForegroundChanged(false, TimeSpan.FromSeconds(5));
        Assert.Equal(1000, Tick(6)?.ActualHz);
        hz = 2000;
        engine.ForegroundChanged(true, TimeSpan.FromSeconds(7));
        Assert.Equal(Outcome.Locked, Tick(8)?.Outcome);
        Assert.Equal([8000, 1000], changes);
        Assert.False(engine.RestorePending);
    }

    [Fact]
    public void RefusedGameSwitchDoesNotAdoptAnotherApplicationsChange()
    {
        var engine = new SmartPolling(new(500, 4000), new(1000, 8000), TimeSpan.Zero);
        var now = TimeSpan.Zero;
        int rate = 1000;
        engine.ForegroundChanged(true, now);
        Assert.Equal(Outcome.Locked, engine.Tick(now, ViperLink.Wireless, () => rate,
            (_, _) => { rate = 8000; return Outcome.Locked; })?.Outcome);
        Assert.False(engine.RestorePending);
        engine.ForegroundChanged(true, now);
        Assert.Null(engine.Due);
        engine.ForegroundChanged(false, now);
        Assert.Null(engine.Tick(now, ViperLink.Wireless, () => rate, (_, _) => throw new InvalidOperationException()));
    }

    [Fact]
    public void FailedAckRetainsRecoveryWithoutBlindSecondWrite()
    {
        var engine = new SmartPolling(new(500, 4000), new(1000, 8000), TimeSpan.Zero);
        int hz = 500, writes = 0;
        var now = TimeSpan.Zero;
        engine.ForegroundChanged(true, now);
        PollingTransition? Tick(ViperLink link) => engine.Tick(now, link, () => hz,
            (_, target) => { hz = target; return ++writes == 1 ? Outcome.ReadbackMismatch : Outcome.Applied; });
        Assert.Equal(Outcome.ReadbackMismatch, Tick(ViperLink.Wired)?.Outcome);
        Assert.True(engine.RestorePending);
        Assert.Null(Tick(ViperLink.Wired));
        engine.Retry(now);
        Assert.Equal(Outcome.Disconnected, Tick(ViperLink.Wireless)?.Outcome);
        Assert.Equal(1, writes);
        engine.Retry(now);
        Assert.Equal(500, Tick(ViperLink.Wired)?.ActualHz);
        Assert.False(engine.RestorePending);
        Assert.Equal(2, writes);
    }
}
