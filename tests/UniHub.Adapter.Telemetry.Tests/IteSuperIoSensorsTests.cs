using UniHub.Adapter.PlatformSensors;

namespace UniHub.Adapter.Telemetry.Tests;

public class IteSuperIoSensorsTests
{
    private static readonly BoardIdentity Board = new("Gigabyte Technology Co., Ltd.", "X570 AORUS MASTER");
    private static readonly BoardApprovalPolicy Approval = BoardApprovalPolicy.Evaluate(Board);

    [Fact]
    public void ApprovedIteUsesIteEntrySequenceDirectly()
    {
        var ports = new Ports { Id = 0x8688 };
        var result = Probe.ReadBoard(new(Elevated: true, PawnIoRunning: true),
            Board, () => ports, ports.Suffix, out var diagnostic);
        Assert.Null(diagnostic);
        Assert.Equal([0x87, 0x01, 0x55, 0x55], ports.Keys);
        Assert.Equal(1, ports.Closes);
        Assert.Contains(result.Sensors!, s => s.Name == "IT8688E" && s.Kind == "ChipId");
    }

    // Synthetic EC reads. Deliberately non-adjacent byte pairs and sparse input numbers.
    [Theory]
    [InlineData(0x8686, "IT8686E", 6)]
    [InlineData(0x8688, "IT8688E", 6)]
    [InlineData(0x8689, "IT8689E", 6)]
    [InlineData(0x8696, "IT8696E", 6)]
    [InlineData(0x8665, "IT8665E", 6)]
    [InlineData(0x8733, "IT8792E", 3)]
    [InlineData(0x8792, "IT8792E", 3)]
    public void ReadOnlyPortContractAndChipSpecificLayout(int id, string chip, int count)
    {
        var p = new Ports { Id = (ushort)id };
        var sensors = p.Reader().Read();
        Assert.All(sensors, s => Assert.Equal("board", s.Hardware));
        var metrics = sensors.Select(s => IteSuperIoCodec.BoardMetric(s)!).ToDictionary(m => m.Key);
        Assert.Equal(2 * count + 1, metrics.Count);
        Assert.Equal($"{chip} Super I/O", metrics["board.chip"].Label);
        Assert.Equal($"PawnIO · 0x{id:X4}", metrics["board.chip"].Status);
        Assert.Equal(id, metrics["board.chip"].Value);
        for (int n = 1; n <= count; n++)
        {
            Assert.Equal(20 + n, metrics[$"board.ite.temp.{n}"].Value);
            Assert.Equal("°C", metrics[$"board.ite.temp.{n}"].Unit);
            Assert.Equal("RPM", metrics[$"fan.{n}"].Unit);
            Assert.Equal(675000m / (n * 256 + n), metrics[$"fan.{n}"].Value);
        }
        Assert.DoesNotContain(p.Reads, r => r is >= 0x20 and <= 0x28 or 0x50);
        if (count == 3)
            Assert.DoesNotContain(p.Reads, r => r is 0x06 or 0x0C or 0x77 or >= 0x80 or >= 0x2C and <= 0x2E);
        Assert.Equal(id == 0x8665, p.Reads.Contains(0x93));
        Assert.Equal(count == 6 && id != 0x8665, p.Reads.Contains(0x4C));
        Assert.Equal([0x87, 0x01, 0x55, 0x55], p.Keys);
        Assert.Equal([4, 9], p.Devices);
        Assert.Equal(1, p.Exits);
        Assert.Equal(1, p.Closes);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0xFFFF)]
    [InlineData(0xD592)]
    [InlineData(0xD428)]
    [InlineData(0x8883)]
    [InlineData(0x8687)]
    [InlineData(0x8695)]
    public void UnknownChipsCannotReachBarDiscovery(int id)
    {
        var p = new Ports { Id = (ushort)id };
        Assert.Empty(IteSuperIoCodec.Decode((ushort)id, p.Values));
        Assert.Throws<IOException>(() => p.Reader().Read());
        Assert.Equal(0, p.Discoveries);
        Assert.Empty(p.Reads);
        Assert.Equal(1, p.Closes);
    }

    [Theory]
    [InlineData(0x80, null)]
    [InlineData(0x7F, null)]
    [InlineData(0xFF, null)]
    [InlineData(0x00, null)]
    [InlineData(0xD8, null)]
    [InlineData(0xE2, null)]
    [InlineData(0xE3, -29)]
    [InlineData(0xF6, -10)]
    [InlineData(1, 1)]
    [InlineData(124, 124)]
    [InlineData(125, null)]
    public void SignedTemperatureAndDisconnectedProbes(int raw, int? expected)
    {
        var sensors = IteSuperIoCodec.Decode(0x8688, new Dictionary<int, byte> { [0x2D] = (byte)raw });
        if (expected == null) Assert.Empty(sensors);
        else
        {
            var metric = IteSuperIoCodec.BoardMetric(Assert.Single(sensors, s => s.Kind == "Temperature"));
            Assert.Equal("board.ite.temp.5", metric!.Key);
            Assert.Equal(expected.Value, metric.Value);
        }
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(1, null)]
    [InlineData(63, null)]
    [InlineData(64, 10546.875)]
    [InlineData(450, 1500d)]
    [InlineData(675, 1000d)]
    [InlineData(0xFFFF, 0d)]
    public void InvalidCountsAreDistinctFromStoppedFans(int count, double? rpm)
    {
        var raw = new Dictionary<int, byte> { [0x0E] = (byte)count, [0x19] = (byte)(count >> 8) };
        var sensors = IteSuperIoCodec.Decode(0x8689, raw);
        if (rpm == null) Assert.Empty(sensors);
        else
        {
            var metric = IteSuperIoCodec.BoardMetric(Assert.Single(sensors, s => s.Kind == "Fan"));
            Assert.Equal("fan.2", metric!.Key);
            Assert.Equal((decimal)rpm, metric.Value);
            Assert.Equal(rpm == 0 ? "0 RPM · 停转或未接线" : null, metric.Status);
        }
    }

    [Fact]
    public void MissingHalvesDoNotRenumberOtherChannels()
    {
        var raw = new Ports().Values;
        raw.Remove(0x0D);
        raw.Remove(0x1A);
        raw.Remove(0x81);
        raw.Remove(0x82);
        raw[0x2A] = 127;
        var metrics = IteSuperIoCodec.Decode(0x8688, raw).Select(s => IteSuperIoCodec.BoardMetric(s)!).ToArray();
        Assert.Equal(["fan.2", "fan.6"], metrics.Where(m => m.Unit == "RPM").Select(m => m.Key));
        Assert.Equal(["board.ite.temp.1", "board.ite.temp.3", "board.ite.temp.4", "board.ite.temp.5",
            "board.ite.temp.6"], metrics.Where(m => m.Unit == "°C").Select(m => m.Key));
    }

    [Theory]
    [InlineData("IT8688E", "ChipId", 0x8689, "board")]
    [InlineData("IT8688E", "ChipId", 34440.5, "board")]
    [InlineData("ITE Fan 1", "Fan", -1, "board")]
    [InlineData("ITE Fan 2", "Fan", 1000, "gpu")]
    [InlineData("ITE Fan 7", "Fan", 500, "board")]
    [InlineData("ITE Fan 01", "Fan", 1000, "board")]
    [InlineData("ITE Temp 0", "Temperature", 15, "board")]
    [InlineData("ITE Temp 4", "Temperature", 127, "board")]
    [InlineData("ITE Temp 3", "Fan", 33, "board")]
    public void NoMetricForUnrelatedOrMalformedSensors(string name, string kind, double value, string hardware) =>
        Assert.Null(IteSuperIoCodec.BoardMetric(new(name, kind, (decimal)value, hardware)));

    [Theory]
    [InlineData(0x8686, 0x10, 0x24, 0, "156")]
    [InlineData(0x8689, 0x20, 0x10, 0, "24")]
    [InlineData(0x8696, 0x40, 0, 8, "3")]
    [InlineData(0x8665, 0, 4, 0, "")]
    [InlineData(0x8665, 0, 0, 8, "6")]
    [InlineData(0x8733, 0x20, 0x34, 8, "2")]
    public void DisabledFansAreNeverSampled(int id, int main, int mode, int alternate, string expected)
    {
        var p = new Ports { Id = (ushort)id };
        p.Values[0x13] = (byte)main;
        p.Values[0x0C] = (byte)mode;
        p.Values[0x0B] = (byte)alternate;
        var sensors = p.Reader().Read();
        Assert.Equal(expected, string.Concat(sensors.Where(s => s.Kind == "Fan").Select(s => s.Name[^1])));
        Assert.Equal(expected.Length * 2, p.Reads.Count(r => r is >= 0x0D and <= 0x0F or >= 0x18 and <= 0x1A
            or >= 0x80 and <= 0x83 or 0x4C or 0x4D or 0x93 or 0x94));
    }

    [Theory]
    [InlineData(0x8689, 0x15, "123")]
    [InlineData(0x8696, 0x24, "1236")]
    [InlineData(0x8688, 0x0B, "12345")]
    [InlineData(0x8665, 0x00, "123456")]
    [InlineData(0x8792, 0x3F, "123")]
    public void VoltageMuxPinsCannotLeakAsTemperature(int id, int mux, string expected)
    {
        var p = new Ports { Id = (ushort)id };
        p.Values[0x77] = (byte)mux;
        var sensors = p.Reader().Read();
        Assert.Equal(expected, string.Concat(sensors.Where(s => s.Kind == "Temperature").Select(s => s.Name[^1])));
        Assert.Equal(expected.Length, p.Reads.Count(r => r is >= 0x29 and <= 0x2E));
    }

    [Fact]
    public void OnlyExplicitCalibratedEnabledInputsReachCommonRailMetrics()
    {
        var p = new Ports();
        Assert.DoesNotContain(IteSuperIoCodec.Decode(p.Id, p.Values), s => s.Kind == "Voltage");
        var sensors = p.Reader(new(1, 0.06m), new(3, 0.04m)).Read();
        var sample = new Sample(Elevated: true, PawnIoRunning: true, Sensors: sensors);
        var metrics = Assert.IsType<UniHub.Shared.Telemetry>(Codec.Decode(sample).Value).Metrics;
        Assert.Equal(12, Assert.Single(metrics, m => m.Key == "voltage.12v").Value);
        Assert.Equal(5, Assert.Single(metrics, m => m.Key == "voltage.5v").Value);
        Assert.Equal([0x21, 0x23], p.Reads.Where(r => r is >= 0x20 and <= 0x28));
    }

    [Theory]
    [InlineData(-1, 0.06, 200)]
    [InlineData(7, 0.06, 200)]
    [InlineData(1, 0, 200)]
    [InlineData(1, -1, 200)]
    [InlineData(2, 0.06, 200)]
    [InlineData(3, 0.06, 200)]
    [InlineData(1, 0.06, 0)]
    [InlineData(1, 0.06, 255)]
    [InlineData(1, 0.06, 100)]
    public void BadCalibrationDisabledVinAliasesAndInvalidAdcAreHidden(int vin, double scale, int adc)
    {
        var p = new Ports();
        p.Values[0x21] = (byte)adc;
        var sensors = p.Reader(new(vin, (decimal)scale), new(3, 0.04m)).Read();
        Assert.DoesNotContain(sensors, s => s.Name == "+12V");
        Assert.Equal(vin != 3, sensors.Any(s => s.Name == "+5V"));
        if (vin == 3) Assert.DoesNotContain(p.Reads, r => r is 0x50 or 0x23);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SecondarySlotOnlyExitsIfEnteredHere(bool alreadyOpen)
    {
        var p = new Ports { Slot = 1, AlreadyOpen = alreadyOpen, Id = 0x8733 };
        Assert.Contains(p.Reader().Read(), s => s.Name == "IT8792E");
        Assert.Equal(alreadyOpen ? 1 : 2, p.Exits);
        Assert.Equal(alreadyOpen ? new byte[] { 0x87, 1, 0x55, 0x55 }
            : [0x87, 1, 0x55, 0x55, 0x87, 1, 0x55, 0xAA], p.Keys);
        Assert.Equal([4, 9], p.Devices);
    }

    [Theory]
    [InlineData("unstable-id")]
    [InlineData("bar-failure")]
    [InlineData("wrong-device")]
    [InlineData("inactive")]
    [InlineData("unstable-address")]
    [InlineData("bad-restore")]
    public void DiscoveryFailuresNeverTouchTheMonitor(string fault)
    {
        var p = new Ports { Fault = fault };
        Assert.Throws<IOException>(() => p.Reader().Read());
        Assert.Empty(p.Reads);
        Assert.Equal(1, p.Exits);
        Assert.Equal(1, p.Closes);
        if (fault != "unstable-id") Assert.Equal(9, p.Devices[^1]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0xF8)]
    [InlineData(0x291)]
    [InlineData(0xCF8)]
    [InlineData(0x1290)]
    [InlineData(0xFFFF)]
    public void RejectUnsafeMonitorBase(int address)
    {
        var p = new Ports { Address = (ushort)address };
        Assert.Throws<IOException>(() => p.Reader().Read());
        Assert.Empty(p.Reads);
        Assert.Equal([4, 9], p.Devices);
    }

    [Theory]
    [InlineData(0x06, 0x20)]
    [InlineData(0x06, 0x40)]
    [InlineData(0x58, 0)]
    [InlineData(0x58, 255)]
    [InlineData(0x00, 1)]
    [InlineData(0x00, 0x10)]
    [InlineData(0x00, 0x91)]
    public void NoActivationBankChangeOrDataReadWhenMonitorIsUnavailable(int register, int value)
    {
        var p = new Ports();
        p.Values[register] = (byte)value;
        Assert.Throws<IOException>(() => p.Reader().Read());
        Assert.All(p.Reads, r => Assert.True(r is 0x06 or 0x58 or 0x00));
    }

    [Fact]
    public void IT8665CanSampleWithoutConfigurationBitFour()
    {
        var p = new Ports { Id = 0x8665 };
        p.Values[0] = 1;
        Assert.Contains(p.Reader().Read(), s => s.Name == "ITE Fan 6");
    }

    [Theory]
    [InlineData("index")]
    [InlineData("bank-changed")]
    [InlineData("io")]
    public void FailedTransactionRetainsPublishedDataAndReleasesBothLocks(string fault)
    {
        var p = new Ports { Fault = fault };
        Sensor[] prior = [new("Tctl", "Temperature", 43)];
        Assert.Same(prior, Probe.WithBoard(prior, p.Reader().Read));
        Assert.Equal(1, p.Closes);
        p.Fault = null;
        Exception? error = null;
        var thread = new Thread(() => error = Record.Exception(() => p.Reader().Read()));
        thread.Start();
        Assert.True(thread.Join(3000));
        Assert.Null(error);
        Assert.Equal(2, p.Closes);
    }

    [Theory]
    [InlineData(@"Global\Access_ISA")]
    [InlineData(@"Global\Access_ISABUS.HTP.Method")]
    public void ContentionOnEitherLockBlocksOpen(string name)
    {
        var p = new Ports();
        using var held = new Mutex(false, name + p.Suffix);
        Assert.True(held.WaitOne(1000));
        try
        {
            Exception? error = null;
            var thread = new Thread(() => error = Record.Exception(() => p.Reader().Read()));
            thread.Start();
            Assert.True(thread.Join(3000));
            Assert.IsType<IOException>(error);
            Assert.Equal(0, p.Opens);
        }
        finally { held.ReleaseMutex(); }
    }

    // Only address selectors, the entry sequence and its matching exit are accepted.
    // Any output to the EC data port (including a bank, PWM or configuration write) fails.
    private sealed class Ports : ILpcIo
    {
        internal readonly string Suffix = ".UniHub.Tests." + Guid.NewGuid();
        internal readonly List<byte> Reads = [], Keys = [], Devices = [];
        internal readonly Dictionary<int, byte> Values = new()
        {
            [0x00] = 0x11, [0x06] = 0, [0x58] = 0x90, [0x13] = 0x70, [0x0C] = 0x34, [0x0B] = 8,
            [0x0D] = 1, [0x18] = 1, [0x0E] = 2, [0x19] = 2, [0x0F] = 3, [0x1A] = 3,
            [0x80] = 4, [0x81] = 4, [0x82] = 5, [0x83] = 5, [0x4C] = 6, [0x4D] = 6,
            [0x93] = 6, [0x94] = 6, [0x77] = 0x3F,
            [0x29] = 21, [0x2A] = 22, [0x2B] = 23, [0x2C] = 24, [0x2D] = 25, [0x2E] = 26,
            [0x50] = 0x0A, [0x21] = 200, [0x23] = 125
        };
        internal ushort Id = 0x8689, Address = 0x290;
        internal int Opens, Closes, Exits, Discoveries, Slot;
        internal bool AlreadyOpen;
        internal string? Fault;
        private int slot, keyCount, idReads, addressReads;
        private byte selector, device = 9, index;

        internal IteSuperIoPawnIoReader Reader(IteSuperIoRail? a = null, IteSuperIoRail? b = null) =>
            new(Approval, () => { Opens++; return this; }, Suffix, a, b);

        public void SelectSlot(int value)
        {
            slot = value;
            keyCount = idReads = addressReads = 0;
        }
        public void SelectMonitor() => throw new InvalidOperationException("Nuvoton LDN");
        public void FindBars()
        {
            Assert.Equal(Slot, slot);
            Discoveries++;
            device = 0xFE;
            if (Fault == "bar-failure") throw new IOException();
        }
        public byte ReadByte(byte register) => register switch
        {
            7 => device,
            0x30 when device == 4 => (byte)(Fault == "inactive" ? 0 : 1),
            _ => throw new InvalidOperationException()
        };
        public ushort ReadWord(byte register) => register switch
        {
            0x20 when slot != Slot || (!AlreadyOpen && keyCount < 4) => 0xFFFF,
            0x20 => Fault == "unstable-id" && ++idReads > 1 ? (ushort)0x8665 : Id,
            0x60 when device == 4 => Fault == "unstable-address" && ++addressReads > 1 ? (ushort)0x298 : Address,
            _ => throw new InvalidOperationException()
        };

        public void WritePort(ushort port, byte value)
        {
            int config = slot == 0 ? 0x2E : 0x4E;
            if (port == config)
            {
                if (value is 7 or 2) selector = value;
                else
                {
                    Assert.True(value is 0x87 or 1 or 0x55 or 0xAA);
                    Keys.Add(value);
                    keyCount++;
                }
                return;
            }
            if (port == config + 1)
            {
                if (selector == 2)
                {
                    Assert.Equal(2, value);
                    Assert.Equal(4, keyCount);
                    Exits++;
                }
                else
                {
                    Assert.Equal(7, selector);
                    Assert.True(value is 4 or 9);
                    Devices.Add(value);
                    if (!(Fault == "wrong-device" && value == 4 || Fault == "bad-restore" && value == 9))
                        device = value;
                }
                selector = 0;
                return;
            }
            Assert.Equal(0x295, port);
            Assert.True(Values.ContainsKey(value), $"Unexpected EC index 0x{value:X2}");
            index = value;
        }

        public byte ReadPort(ushort port)
        {
            if (port == 0x295)
            {
                Assert.NotEqual(0x8688, Id);
                return Fault == "index" ? (byte)0xFF : index;
            }
            Assert.Equal(0x296, port);
            if (Fault == "bank-changed" && index == 6 && Reads.Contains(index)) return 0x20;
            if (Fault == "io" && index == 0x1A) throw new IOException();
            Reads.Add(index);
            return Values[index];
        }
        public void Dispose() => Closes++;
    }
}
