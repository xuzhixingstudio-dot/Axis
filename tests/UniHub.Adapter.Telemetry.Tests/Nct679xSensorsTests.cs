using UniHub.Adapter.PlatformSensors;

namespace UniHub.Adapter.Telemetry.Tests;

public class Nct679xSensorsTests
{
    private static readonly BoardIdentity Board = new("ASRock", "B650M-C");
    private static readonly BoardApprovalPolicy Approval = BoardApprovalPolicy.Evaluate(Board);

    [Fact]
    public void ApprovedNuvotonReplacesOnlyDuplicatePublishedSensors()
    {
        Sensor[] published = [new("System", "Temperature", 37, "board"), new("Tctl", "Temperature", 43)];
        var ports = new Ports { Id = 0xD802 };
        var result = Probe.ReadBoard(new(Elevated: true, PawnIoRunning: true, Sensors: published),
            Board, () => ports, ports.Suffix, out var diagnostic);
        Assert.Null(diagnostic);
        Assert.Equal(31, Assert.Single(result.Sensors!, s => s.Name == "System").Value);
        Assert.Contains(result.Sensors!, s => s.Name == "NCT6799D" && s.Kind == "ChipId");
        Assert.Contains(published[1], result.Sensors!);
        Assert.Equal(1, ports.Closes);
    }

    [Fact]
    public void RecognizedChipWithNoUsableDataNeverTriggersAnotherProbe()
    {
        var ports = new Ports { NoReadings = true };
        Sensor[] published = [new("System", "Temperature", 37, "board")];
        var result = Probe.ReadBoard(new(Elevated: true, PawnIoRunning: true, Sensors: published),
            Board, () => ports, ports.Suffix, out _);
        Assert.Contains(0x490, ports.Reads);
        Assert.Equal(1, ports.Closes);
        Assert.Same(published, result.Sensors);
    }

    [Theory]
    [InlineData(0xFFFF)]
    [InlineData(0x8688)]
    public void UnmatchedNuvotonNeverFallsThroughToIte(int id)
    {
        var ports = new Ports { Id = (ushort)id };
        Sensor[] published = [new("Tctl", "Temperature", 43)];
        var result = Probe.ReadBoard(new(Elevated: true, PawnIoRunning: true, Sensors: published),
            Board, () => ports, ports.Suffix, out _);
        Assert.Equal(1, ports.Closes);
        Assert.Same(published, result.Sensors);
        var metrics = Assert.IsType<UniHub.Shared.Telemetry>(Codec.Decode(result).Value).Metrics;
        Assert.Equal(43, Assert.Single(metrics).Value);
        Assert.Equal("tctl", Assert.Single(metrics).Key);
    }

    [Theory]
    [InlineData(0xC800, "NCT6791D")]
    [InlineData(0xC910, "NCT6792D")]
    [InlineData(0xD120, "NCT6793D")]
    [InlineData(0xD350, "NCT6795D")]
    [InlineData(0xD420, "NCT6796D")]
    [InlineData(0xD421, "NCT6796D")]
    [InlineData(0xD427, "NCT6796D")]
    [InlineData(0xD450, "NCT6797D")]
    [InlineData(0xD428, "NCT6798D")]
    [InlineData(0xD42B, "NCT6798D")]
    [InlineData(0xD800, "NCT6799D")]
    [InlineData(0xD802, "NCT6799D")]
    [InlineData(0xD430, null)]
    [InlineData(0xD592, null)]
    [InlineData(0xFFFF, null)]
    public void ChipAndRevision(int id, string? expected) =>
        Assert.Equal(expected, Nct679xCodec.Identify((byte)(id >> 8), (byte)id));

    // Synthetic samples only. Missing addresses must not become stopped fans or stale temperatures.
    private static Dictionary<int, byte> Values() => new()
    {
        [0x490] = 31, [0x491] = 48, [0x492] = 30, [0x493] = 32, [0x494] = 35, [0x495] = 34,
        [0x701] = 0x85, [0x703] = 0x10, [0x704] = 0, [0x717] = 0xF3, [0x718] = 0x30,
        [0x720] = 48, [0x721] = 0xC0,
        [0x480] = 150, [0x483] = 206, [0x487] = 205, [0x488] = 190, [0x05D] = 1,
        [0x484] = 227, [0x48C] = 208,
        [0x4C0] = 0x09, [0x4C1] = 0xC4, [0x4C2] = 2, [0x4C3] = 1, [0x4C4] = 0, [0x4C5] = 0,
        [0x4C6] = 4, [0x4C7] = 3, [0x4C8] = 5, [0x4C9] = 4, [0x4CA] = 6, [0x4CB] = 5,
        [0x4CC] = 1, [0x4CD] = 2, [0x4CE] = 7, [0x4CF] = 6
    };

    [Theory]
    [InlineData(0)]
    [InlineData(0xD8)]
    [InlineData(125)]
    [InlineData(127)]
    [InlineData(128)]
    [InlineData(255)]
    public void DisconnectedInputsAreOmitted(int raw)
    {
        var values = Values();
        foreach (int reg in new[] { 0x490, 0x491, 0x492, 0x493, 0x494, 0x495, 0x720 })
            values[reg] = (byte)raw;
        var sensors = Nct679xCodec.Decode(0xD428, values);
        Assert.DoesNotContain(sensors, s => s.Kind == "Temperature");
        Assert.Contains(sensors, s => s.Name == "Vcore");
    }

    [Theory]
    [InlineData(0x701, 0x14)]
    [InlineData(0x703, 0)]
    [InlineData(0x704, 0x80)]
    [InlineData(0x704, 2)]
    [InlineData(0x717, 0x80)]
    [InlineData(0x717, 0x81)]
    [InlineData(0x721, 0xFF)]
    public void PeciErrorOrDisabledAgentDoesNotLeakLastReading(int reg, int value)
    {
        var values = Values();
        values[reg] = (byte)value;
        Assert.DoesNotContain(Nct679xCodec.Decode(0xD421, values), s => s.Name == "PECI 0");
    }

    [Fact]
    public void PhysicalFanNumbersSurviveInvalidOrIncompletePairs()
    {
        var values = Values();
        values[0x4C2] = values[0x4C3] = 255;
        values.Remove(0x4C9);
        var metrics = Nct679xCodec.Decode(0xD800, values).Where(s => s.Kind == "Fan")
            .Select(s => Nct679xCodec.BoardMetric(s)!).ToDictionary(m => m.Key);
        Assert.Equal(["fan.1", "fan.3", "fan.4", "fan.6", "fan.7"], metrics.Keys);
        Assert.Equal(0, metrics["fan.3"].Value);
        Assert.Equal(1798, metrics["fan.7"].Value);
        Assert.All(metrics.Values, m => Assert.Equal("RPM", m.Unit));
        Assert.Empty(Nct679xCodec.Decode(0xD592, values));
        Assert.Empty(Nct679xCodec.Decode(0xD420, values.ToDictionary(p => p.Key, _ => (byte)0)));
        Assert.Empty(Nct679xCodec.Decode(0xD420, values.ToDictionary(p => p.Key, _ => byte.MaxValue)));
    }

    [Fact]
    public void OnlyVerifiedExternalDividersAndPlausibleRails()
    {
        var values = Values();
        var bare = Nct679xCodec.Decode(0xD421, values);
        Assert.DoesNotContain(bare, s => s.Name is "+12V" or "+5V");
        Assert.DoesNotContain(Nct679xCodec.Decode(0xD421, values, new(0, 6.6m), new(0, 3)),
            s => s.Name is "+12V" or "+5V");
        values[0x480] = 254;
        values[0x483] = 110;
        values[0x484] = 12;
        values[0x48C] = 255;
        values[0x487] = 250;
        values[0x05D] = 0;
        var invalid = Nct679xCodec.Decode(0xD421, values, new(0, 6.6m), new(2, 3));
        Assert.DoesNotContain(invalid, s => s.Kind == "Voltage");
        Assert.Contains(invalid, s => s.Name == "System");
    }

    [Theory]
    [InlineData(0x83, false)]
    [InlineData(0x06, true)]
    public void CaptureIsReadOnlyAndPreservesFullSelector(int original, bool secondSlot)
    {
        var ports = new Ports { Bank = (byte)original, SecondSlot = secondSlot };
        var sensors = Probe.WithBoard([], ports.Reader.Read);
        Assert.Equal(original, ports.Bank);
        Assert.Equal(1, ports.Closes);
        Assert.Equal(secondSlot ? 2 : 1, ports.Exits);
        Assert.Equal([0x4C0, 0x4C1, 0x4C2, 0x4C3, 0x4C4, 0x4C5, 0x4C6, 0x4C7, 0x4C8, 0x4C9,
            0x4CA, 0x4CB, 0x4CE, 0x4CF], ports.Reads.Where(r => r is >= 0x4B0 and < 0x500));
        Assert.Equal([2500m, 513m, 0m, 1027m, 1284m, 1541m, 1798m],
            sensors.Where(s => s.Kind == "Fan").Select(s => s.Value));
        Assert.Equal([31m, 48m, 30m, 32m, 35m, 34m, 48.75m],
            sensors.Where(s => s.Kind == "Temperature").Select(s => s.Value));
        var slot = Codec.Decode(new(Elevated: true, PawnIoRunning: true, Sensors: sensors));
        Assert.Equal(Access.Read, slot.Access);
        var common = Assert.IsType<Shared.Telemetry>(slot.Value).Metrics.ToDictionary(m => m.Key);
        Assert.Equal(31, common["board.system"].Value);
        Assert.Equal(48, common["board.cpu"].Value);
        Assert.Equal(1.2m, common["vcore"].Value);
        Assert.Equal(3.296m, common["voltage.3.3v"].Value);
        Assert.Equal(11.9856m, common["voltage.12v"].Value);
        Assert.Equal(4.992m, common["voltage.5v"].Value);
        Assert.Equal(1798, common["fan.7"].Value);
        Assert.Equal("PawnIO · 0xD421", common["board.chip"].Status);
        Assert.Equal(3.28m, common["voltage.3vsb"].Value);
        Assert.Equal(3.04m, common["voltage.vbat"].Value);
        Assert.Equal(48.75m, common["board.peci.0"].Value);
        Assert.Equal(4, common.Keys.Count(k => k.StartsWith("board.auxtin.")));
    }

    [Fact]
    public void EarlyChipDoesNotSampleUndocumentedSeventhFan()
    {
        var ports = new Ports { Id = 0xC800 };
        Assert.Equal(6, ports.Reader.Read().Count(s => s.Kind == "Fan"));
        Assert.DoesNotContain(ports.Reads, r => r is 0x4CE or 0x4CF);
    }

    private sealed class DisabledInputs : INct679xRegisters
    {
        public byte Read(int register) => register switch
        {
            0x05D or 0x480 or 0x483 or 0x487 or >= 0x490 and <= 0x495 or
                >= 0x4C0 and <= 0x4CB or 0x4CE or 0x4CF or 0x701 => 0,
            _ => throw new InvalidOperationException($"Unexpected register {register:X3}")
        };
    }

    [Fact]
    public void UncalibratedBoardSkipsExternalRailsDisabledBatteryAndDisabledPeci()
    {
        var reader = new Nct679xPawnIoReader(Approval, () => throw new InvalidOperationException(), "");
        var registers = new DisabledInputs();
        Assert.Empty(reader.Snapshot(registers, 0xD592));
        Assert.Equal(25, reader.Snapshot(registers, 0xD421).Count);
    }

    [Theory]
    [InlineData(0x5CA2, 3)]
    [InlineData(0xFFA3, 3)]
    [InlineData(0x5CA3, 0)]
    [InlineData(0x5CA3, 9)]
    public void WrongVendorOrStandbyDoesNotSample(int vendor, int configuration)
    {
        var p = new Ports { Vendor = (ushort)vendor, Configuration = (byte)configuration };
        Assert.Throws<IOException>(() => p.Reader.Read());
        Assert.Equal(0x82, p.Bank);
        Assert.All(p.Reads, r => Assert.True(r is 0x4F or 0x40));
    }

    [Fact]
    public void FailedRestorationIsReportedAndSampleIsDiscarded()
    {
        var p = new Ports { IgnoreRestore = true };
        var error = Assert.Throws<IOException>(() => p.Reader.Read());
        Assert.Equal("Monitor bank not restored", error.Message);
        Assert.Equal(0x82, p.Selectors[^1]);
        Assert.Equal(1, p.Closes);
    }

    [Theory]
    [InlineData(0xD592, 0x290, 0, 1)]
    [InlineData(0xD421, 0x291, 0, 1)]
    [InlineData(0xD421, 0xCF8, 0, 1)]
    [InlineData(0xD421, 0x290, 16, 1)]
    [InlineData(0xD421, 0x290, 0, 0)]
    public void BlockedBeforeMonitorIo(int id, int address, int locked, int active)
    {
        var p = new Ports { Id = (ushort)id, Address = (ushort)address, Locked = (byte)locked, Active = (byte)active };
        Assert.Throws<IOException>(() => p.Reader.Read());
        Assert.Empty(p.Selectors);
        Assert.Empty(p.Reads);
        Assert.Equal(1, p.Exits);
        Assert.Equal(1, p.Closes);
    }

    [Theory]
    [InlineData(0x4C5)]
    [InlineData(0x720)]
    [InlineData(0x04F)]
    [InlineData(-1)]
    public void IoFailureRestoresBankAndReleasesBothLocks(int failure)
    {
        var p = new Ports { FailAt = failure };
        Sensor[] prior = [new("Tctl", "Temperature", 43)];
        Assert.Same(prior, Probe.WithBoard(prior, p.Reader.Read));
        Assert.Equal(0x82, p.Bank);
        Assert.Equal(1, p.Closes);
        p.FailAt = null;
        Exception? error = null;
        var next = new Thread(() => error = Record.Exception(() => p.Reader.Read()));
        next.Start();
        Assert.True(next.Join(2000));
        Assert.Null(error);
        Assert.Equal(2, p.Closes);
    }

    [Theory]
    [InlineData(@"Global\Access_ISA")]
    [InlineData(@"Global\Access_ISABUS.HTP.Method")]
    public void ContentionPreventsModuleOpen(string name)
    {
        var p = new Ports();
        using var held = new Mutex(false, name + p.Suffix);
        Assert.True(held.WaitOne(1000));
        try
        {
            Exception? error = null;
            var thread = new Thread(() => error = Record.Exception(() => p.Reader.Read()));
            thread.Start();
            Assert.True(thread.Join(2000));
            Assert.IsType<IOException>(error);
            Assert.Equal(0, p.Opens);
        }
        finally { held.ReleaseMutex(); }
    }

    private sealed class Ports : ILpcIo
    {
        internal readonly string Suffix = ".UniHub.Tests." + Guid.NewGuid();
        internal readonly List<int> Reads = [];
        internal readonly List<byte> Selectors = [];
        internal ushort Id = 0xD421, Address = 0x290, Vendor = 0x5CA3;
        internal byte Bank = 0x82, Locked, Active = 1, Configuration = 3;
        internal bool SecondSlot, IgnoreRestore, NoReadings;
        internal int Opens, Closes, Exits;
        internal int? FailAt;
        private readonly Dictionary<int, byte> values = Values();
        private int slot;
        private byte index;

        // Synthetic +12 V VIN0 56k/10k and +5 V VIN2 20k/10k board.
        internal Nct679xPawnIoReader Reader => new(Approval, () => { Opens++; return this; }, Suffix, new(0, 6.6m), new(2, 3));
        public void SelectSlot(int value) => slot = value;
        public void FindBars() { }
        public void SelectMonitor() { }
        public byte ReadByte(byte register) => register switch
        {
            7 => 0x0B, 0x28 => Locked, 0x30 => Active, _ => throw new InvalidOperationException()
        };
        public ushort ReadWord(byte register) => register switch
        {
            0x20 => SecondSlot && slot == 0 ? ushort.MaxValue : Id,
            0x60 => Address, _ => throw new InvalidOperationException()
        };
        public void WritePort(ushort port, byte value)
        {
            if (port == (slot == 0 ? 0x2E : 0x4E))
            {
                if (value == 0xAA) Exits++;
                else Assert.Equal(0x87, value);
                return;
            }
            if (port == 0x295) { index = value; return; }
            Assert.Equal(0x296, port);
            Assert.Equal(0x4E, index); // any data write to a sensor, PWM or policy register fails
            Selectors.Add(value);
            if (IgnoreRestore && value == 0x82) return;
            Bank = value;
            if (FailAt == -1 && value == 0x84) throw new IOException("Select failed after output");
        }
        public byte ReadPort(ushort port)
        {
            Assert.Equal(0x296, port);
            if (index == 0x4E) return Bank;
            int reg = (Bank & 15) * 256 + index;
            Reads.Add(reg);
            if (reg == FailAt) throw new IOException("Read failed");
            if (reg == 0x4F) return (byte)(Bank == 0x80 ? Vendor >> 8 : Vendor);
            if (reg == 0x40) return Configuration;
            Assert.True(reg is 0x05D or >= 0x480 and <= 0x48E or >= 0x490 and <= 0x495 or
                >= 0x4C0 and <= 0x4CB or 0x4CE or 0x4CF or 0x701 or 0x703 or 0x704 or 0x717 or 0x718 or 0x720 or 0x721);
            return NoReadings ? (byte)0 : values.GetValueOrDefault(reg);
        }
        public void Dispose() => Closes++;
    }
}
