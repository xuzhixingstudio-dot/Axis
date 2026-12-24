using UniHub.Adapter.PlatformSensors;

namespace UniHub.Adapter.Telemetry.Tests;

public partial class Nct6687PawnIoTests
{
    private sealed class Ports : ILpcIo
    {
        public ushort Id = 0xD592, Address = 0x290;
        public bool Enabled = true, Busy, FailRead, Mismatch, FailRestore, SecondSlot, RejectManual;
        public int Opens, Closes, Finds, Exits;
        public byte Page = 0xFF;
        public byte[] Bytes = new byte[4096];
        public List<(int Register, byte Value)> Writes = [];
        public List<int> Reads = [];
        private int slot;
        private byte index;

        public Ports()
        {
            Bytes[0x100] = 58;
            Bytes[0x140] = 4;
            Bytes[0x142] = 9;
            Bytes[0x160] = 100;
            Bytes[0x161] = 122;
            Bytes[0xA00] = 0x10;
            Bytes[0xCF8] = 0x60;
        }

        public readonly string Suffix = ".UniHub.Tests." + Guid.NewGuid();
        public Nct6687PawnIoReader Reader => new(() => { Opens++; return this; }, Suffix);
        public void SelectSlot(int value) => slot = value;
        public void FindBars() => Finds++;
        public byte ReadByte(byte register) => register switch
        {
            7 => 0x0B, 0x30 => Enabled ? (byte)1 : (byte)0, _ => throw new InvalidOperationException()
        };
        public ushort ReadWord(byte register) => register switch
        {
            0x20 => SecondSlot && slot == 0 ? ushort.MaxValue : Id,
            0x60 => Address, _ => throw new InvalidOperationException()
        };
        public void SelectMonitor() => Assert.Equal(1, Finds - Closes);
        public byte ReadPort(ushort port)
        {
            if (port == 0x294) return Busy ? (byte)0x10 : Page;
            Assert.Equal(0x296, port);
            int reg = Page * 256 + index;
            Reads.Add(reg);
            if (FailRead) throw new IOException();
            if (Mismatch && reg == 0xA28 && Bytes[0xA01] == 0x40) return 1;
            return Bytes[reg];
        }
        public void WritePort(ushort port, byte value)
        {
            switch (port)
            {
                case 0x2E or 0x4E:
                    Assert.Equal(slot == 0 ? 0x2E : 0x4E, port);
                    if (value == 0xAA) Exits++;
                    else Assert.Equal(0x87, value);
                    break;
                case 0x294: Page = value; break;
                case 0x295: index = value; break;
                case 0x296:
                    int reg = Page * 256 + index;
                    if (FailRestore && reg == 0xA00 && value == 0x10) throw new IOException();
                    Writes.Add((reg, value));
                    Bytes[reg] = value;
                    if (reg == 0xA01) Bytes[0xCF8] = value == 0x80 ? (byte)8 :
                        RejectManual && (Bytes[0xA00] & 1) != 0 ? (byte)0x70 : (byte)0x60;
                    break;
                default: throw new InvalidOperationException();
            }
        }
        public void Dispose() => Closes++;
    }

    [Fact]
    public void BoardGateIsSpecificToReference()
    {
        const string msi = "Micro-Star International Co., Ltd.";
        const string product = "MEG X870E GODLIKE (MS-7E48)";
        Assert.True(Nct6687PawnIoReader.Matches(msi, product));
        Assert.False(Nct6687PawnIoReader.Matches("Other", product));
        Assert.False(Nct6687PawnIoReader.Matches(msi, "MEG X870E GODLIKE MAX"));
    }

    [Theory]
    [InlineData(0xD440, 0x290, true)]
    [InlineData(0xD580, 0x290, true)]
    [InlineData(0xD592, 0x290, false)]
    [InlineData(0xD592, 0x291, true)]
    [InlineData(0xD592, 0xCF8, true)]
    [InlineData(0xD592, 0, true)]
    public void RejectsInvalidChipOrBaseBeforeEc(int id, int address, bool enabled)
    {
        var p = new Ports { Id = (ushort)id, Address = (ushort)address, Enabled = enabled };
        Assert.Throws<IOException>(() => p.Reader.Read());
        Assert.Empty(p.Reads);
        Assert.Empty(p.Writes);
        Assert.Equal(id == 0xD592 ? 1 : 0, p.Finds);
        Assert.Equal(1, p.Exits);
        Assert.Equal(1, p.Closes);
    }

    [Theory]
    [InlineData(@"Global\Access_ISA")]
    [InlineData(@"Global\Access_ISABUS.HTP.Method")]
    public void ContendedMutexPreventsEvenModuleCreation(string name)
    {
        var ports = new Ports();
        using var mutex = new Mutex(false, name + ports.Suffix);
        Assert.True(mutex.WaitOne(1000));
        try
        {
            Exception? error = null;
            var thread = new Thread(() => error = Record.Exception(() => ports.Reader.Read()));
            thread.Start();
            Assert.True(thread.Join(2000));
            Assert.IsType<IOException>(error);
            Assert.Equal(0, ports.Opens);
        }
        finally { mutex.ReleaseMutex(); }
    }

    [Fact]
    public void NoForcedAccessAndPageReleasedOnFailure()
    {
        var p = new Ports { Busy = true };
        Sensor[] prior = [new("CPU", "Temperature", 44)];
        Assert.Same(prior, Probe.WithBoard(prior, p.Reader.Read));
        Assert.Empty(p.Reads);
        p.Busy = false;
        p.FailRead = true;
        Assert.Throws<IOException>(() => p.Reader.Read());
        Assert.Equal(0xFF, p.Page);
        Assert.Equal(2, p.Closes);
        Assert.Empty(p.Writes);
    }

    [Fact]
    public void CaptureReadsMonitorPageOnlyAndPreservesUnitsAndPhysicalFanNumbers()
    {
        var p = new Ports { Id = 0xD59F, SecondSlot = true };
        void Word(int reg, int value) { p.Bytes[reg] = (byte)(value >> 8); p.Bytes[reg + 1] = (byte)value; }
        Word(0x102, 0x2080); Word(0x104, 0x3600); Word(0x106, 0x2900); Word(0x10C, 0x1F80);
        Word(0x120, 1000 << 4); Word(0x122, 1000 << 4); Word(0x130, 3300 << 4);
        Word(0x124, 1100 << 4); Word(0x128, 1250 << 4);
        Word(0x15E, 1234); Word(0x15C, 65535); Word(0x152, 800); Word(0x148, 987);
        var merged = Probe.WithBoard([new("CPU Fan", "Fan", 99, "board"), new("VRM MOS", "Temperature", 12, "board")],
            p.Reader.Read);
        Assert.Equal(2, p.Exits);
        Assert.Equal(Enumerable.Range(0x100, 96), p.Reads);
        Assert.Empty(p.Writes);
        Assert.Equal(0xFF, p.Page);
        var slot = Codec.Decode(new(Elevated: true, PawnIoRunning: true, Sensors: merged));
        var m = Assert.IsType<Shared.Telemetry>(slot.Value).Metrics.ToDictionary(x => x.Key);
        Assert.Equal("PawnIO · 0xD59F", m["board.chip"].Status);
        Assert.Null(Probe.Published("NCT6687", "ChipId", 0xD592, "/lpc/nct6687dr/0"));
        Assert.Equal(58, m["board.cpu"].Value);
        Assert.Equal(32.5m, m["board.system"].Value);
        Assert.Equal(54, m["vrm"].Value);
        Assert.Equal(41, m["pch"].Value);
        Assert.Equal(31.5m, m["T_SENSOR"].Value);
        Assert.Equal(12, m["voltage.12v"].Value);
        Assert.Equal(5, m["voltage.5v"].Value);
        Assert.Equal(3.3m, m["voltage.3.3v"].Value);
        Assert.Equal(1.1m, m["vsoc"].Value);
        Assert.Equal(1.25m, m["vcore"].Value);
        Assert.Equal(1024, m["fan.1"].Value);
        Assert.Equal(2304, m["pump.1"].Value);
        Assert.Equal(1234, m["fan.2"].Value);
        Assert.False(m.ContainsKey("fan.3"));
        Assert.Equal("0 RPM · 停转或未接线", m["fan.4"].Status);
        Assert.Equal(800, m["fan.8"].Value);
        Assert.Equal(987, m["tach.4"].Value);
        Assert.False(m.ContainsKey("W_FLOW"));
        var flow = Codec.Decode(new(Elevated: true, PawnIoRunning: true, Sensors: [new("W_FLOW", "Fan", 987, "board")]));
        Assert.Equal("RPM", Assert.Single(Assert.IsType<Shared.Telemetry>(flow.Value).Metrics).Unit);
    }
}
