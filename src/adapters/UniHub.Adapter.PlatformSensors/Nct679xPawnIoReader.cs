namespace UniHub.Adapter.PlatformSensors;

internal interface INct679xRegisters
{
    byte Read(int register);
}

internal sealed class Nct679xPawnIoReader
{
    private readonly Func<ILpcIo> open;
    private readonly string suffix;
    private readonly Nct679xDivider? plus12, plus5;

    internal Nct679xPawnIoReader(Nct679xDivider? plus12 = null, Nct679xDivider? plus5 = null)
        : this(() => new SignedLpcIo(), "", plus12, plus5) { }

    internal Nct679xPawnIoReader(Func<ILpcIo> open, string suffix,
        Nct679xDivider? plus12 = null, Nct679xDivider? plus5 = null)
    {
        this.open = open;
        this.suffix = suffix;
        this.plus12 = plus12;
        this.plus5 = plus5;
    }

    internal Sensor[] Read() => ReadIfPresent() ?? throw new IOException("No matching Super I/O");

    // Null means no match. A recognized chip with no valid readings still owns the probe.
    internal Sensor[]? ReadIfPresent()
    {
        // SignedLpcIo enforces PawnIoTrust (WHCP) and the pinned LpcIO module.
        var (id, bytes) = Locked(Nct6687PawnIoReader.Isa + suffix, () =>
            Locked(Nct6687PawnIoReader.IsaBus + suffix, Capture));
        return id == 0 ? null : Nct679xCodec.Decode(id, bytes, plus12, plus5);
    }

    private static T Locked<T>(string name, Func<T> action)
    {
        using var mutex = new Mutex(false, name);
        try
        {
            if (!mutex.WaitOne(100)) throw new IOException("ISA busy");
        }
        catch (AbandonedMutexException) { /* The caller owns the mutex. Re-probe the device. */ }
        try { return action(); }
        finally { mutex.ReleaseMutex(); }
    }

    private (ushort, Dictionary<int, byte>) Capture()
    {
        using var io = open();
        for (int slot = 0; slot < 2; slot++)
        {
            io.SelectSlot(slot);
            ushort port = slot == 0 ? (ushort)0x2E : (ushort)0x4E;
            ushort id, address;
            try
            {
                io.WritePort(port, 0x87);
                io.WritePort(port, 0x87);
                id = io.ReadWord(0x20);
                if (id is 0 or 0xFFFF) continue;
                if (id == 0xD592) throw new IOException("Dedicated NCT6687 monitor");
                if (Nct679xCodec.Identify(id) == null) return (0, []);
                if (io.ReadWord(0x20) != id) throw new IOException("Unexpected Super I/O");
                // CR28.4 is firmware's HM I/O lock. Never unlock or activate a device.
                if ((io.ReadByte(0x28) & 0x10) != 0) throw new IOException("Monitor locked");
                io.FindBars();
                io.SelectMonitor();
                if (io.ReadByte(7) != 0x0B || (io.ReadByte(0x30) & 1) == 0)
                    throw new IOException("Inactive monitor");
                address = io.ReadWord(0x60);
                if (address < 0x100 || (address & 0xF007) != 0 || address == 0xCF8 ||
                    io.ReadWord(0x60) != address || io.ReadByte(7) != 0x0B)
                    throw new IOException("Invalid monitor address");
            }
            finally { io.WritePort(port, 0xAA); }

            using var registers = new BankedMonitor(io, address);
            registers.Verify();
            return (id, Snapshot(registers, id));
        }
        return (0, []);
    }

    internal Dictionary<int, byte> Snapshot(INct679xRegisters registers, ushort id)
    {
        Dictionary<int, byte> bytes = [];
        if (Nct679xCodec.Identify(id) == null) return bytes;
        void Take(int address) => bytes.Add(address, registers.Read(address));
        Take(0x05D);
        Take(0x480);
        Take(0x483);
        Take(0x487);
        if ((bytes[0x05D] & 1) != 0) Take(0x488);
        if (plus12?.Vin != plus5?.Vin)
        {
            if (plus12 is { Register: >= 0 } a) Take(a.Register);
            if (plus5 is { Register: >= 0 } b) Take(b.Register);
        }
        for (int reg = 0x490; reg <= 0x495; reg++) Take(reg);
        foreach (int high in Nct679xCodec.FanRegisters(id))
        {
            Take(high);
            Take(high + 1);
        }
        Take(0x701);
        if ((bytes[0x701] & 0x81) != 0x81) return bytes;
        Take(0x703);
        Take(0x704);
        Take(0x717);
        Take(0x718);
        Take(0x720);
        Take(0x721);
        return bytes;
    }

    // §8.3 index/data ports. The sole data-port output is the bank selector at 4Eh.
    private sealed class BankedMonitor : INct679xRegisters, IDisposable
    {
        private readonly ILpcIo io;
        private readonly ushort index, data;
        private readonly byte original;
        private byte bank;
        private bool changed;

        internal BankedMonitor(ILpcIo io, ushort address)
        {
            this.io = io;
            index = (ushort)(address + 5);
            data = (ushort)(address + 6);
            original = bank = Input(0x4E);
            if ((bank & 0x70) != 0 || Input(0x4E) != bank) throw new IOException("Invalid monitor bank");
        }

        private byte Input(byte register)
        {
            io.WritePort(index, register);
            return io.ReadPort(data);
        }

        private void Select(byte value, bool restore = false)
        {
            if (!restore && bank == value) return;
            changed = true;
            io.WritePort(index, 0x4E);
            io.WritePort(data, value);
            if (Input(0x4E) != value)
                throw new IOException(restore ? "Monitor bank not restored" : "Monitor bank mismatch");
            bank = value;
        }

        internal void Verify()
        {
            // §9.30–31 HBACS selects the high/low byte of the Nuvoton vendor ID.
            Select(0x80);
            if (Input(0x4F) != 0x5C) throw new IOException("Unexpected monitor vendor");
            Select(0);
            if (Input(0x4F) != 0xA3) throw new IOException("Unexpected monitor vendor");
            if ((Input(0x40) & 0x89) != 1) throw new IOException("Monitor not sampling");
        }

        public byte Read(int register)
        {
            Select((byte)((original & 0x80) | (register >> 8)));
            return Input((byte)register);
        }

        public void Dispose()
        {
            // Also restore after a failed select: the cached bank may no longer match hardware.
            if (changed) Select(original, restore: true);
        }
    }
}
