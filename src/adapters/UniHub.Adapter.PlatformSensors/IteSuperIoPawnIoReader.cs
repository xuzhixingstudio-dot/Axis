namespace UniHub.Adapter.PlatformSensors;

internal sealed class IteSuperIoPawnIoReader
{
    private readonly Func<ILpcIo> open;
    private readonly string suffix;
    private readonly IteSuperIoRail? plus12, plus5;

    internal IteSuperIoPawnIoReader(IteSuperIoRail? plus12 = null, IteSuperIoRail? plus5 = null)
        : this(() => new SignedLpcIo(), "", plus12, plus5) { }

    internal IteSuperIoPawnIoReader(Func<ILpcIo> open, string suffix,
        IteSuperIoRail? plus12 = null, IteSuperIoRail? plus5 = null)
    {
        this.open = open;
        this.suffix = suffix;
        this.plus12 = plus12;
        this.plus5 = plus5;
    }

    internal Sensor[] Read()
    {
        // SignedLpcIo checks WHCP trust and the pinned LHM module inside both locks.
        var (id, bytes) = Locked(Nct6687PawnIoReader.Isa + suffix, () =>
            Locked(Nct6687PawnIoReader.IsaBus + suffix, Capture));
        return IteSuperIoCodec.Decode(id, bytes, plus12, plus5);
    }

    private static T Locked<T>(string name, Func<T> action)
    {
        using var mutex = new Mutex(false, name);
        try
        {
            if (!mutex.WaitOne(100)) throw new IOException("ISA busy");
        }
        catch (AbandonedMutexException) { /* Ownership transferred. Re-probe from scratch. */ }
        try { return action(); }
        finally { mutex.ReleaseMutex(); }
    }

    // it87 superio_enter/exit and LHM DetectIT87. CR07 only addresses the logical
    // device, CR02=02 ends our own access session. No activation, unlock or BAR changes.
    // https://github.com/torvalds/linux/blob/master/drivers/hwmon/it87.c
    // https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/master/LibreHardwareMonitorLib/Hardware/Motherboard/Lpc/LpcIO.cs
    private (ushort, Dictionary<int, byte>) Capture()
    {
        using var io = open();
        for (int slot = 0; slot < 2; slot++)
        {
            io.SelectSlot(slot);
            ushort port = slot == 0 ? (ushort)0x2E : (ushort)0x4E;
            ushort data = (ushort)(port + 1);
            ushort id = io.ReadWord(0x20);
            // Secondary IT8792E can already be accessible. Re-entering can corrupt its ID.
            bool enter = id == 0xFFFF;
            ushort address;
            try
            {
                if (enter)
                {
                    io.WritePort(port, 0x87);
                    io.WritePort(port, 0x01);
                    io.WritePort(port, 0x55);
                    io.WritePort(port, slot == 0 ? (byte)0x55 : (byte)0xAA);
                    id = io.ReadWord(0x20);
                }
                if (IteSuperIoCodec.Identify(id) == null) continue;
                if (io.ReadWord(0x20) != id) throw new IOException("Unstable ITE ID");
                address = MonitorAddress(io, port, data);
            }
            finally
            {
                if (enter)
                {
                    io.WritePort(port, 0x02);
                    io.WritePort(data, 0x02);
                }
            }
            return (id, Snapshot(io, address, id));
        }
        throw new IOException("No ITE Super I/O");
    }

    private static ushort MonitorAddress(ILpcIo io, ushort port, ushort data)
    {
        void Select(byte ldn)
        {
            io.WritePort(port, 0x07);
            io.WritePort(data, ldn);
            if (io.ReadByte(0x07) != ldn) throw new IOException("ITE logical device mismatch");
        }

        byte original = io.ReadByte(0x07);
        try
        {
            // PawnIO discovers permitted BARs by enumerating LDNs. Restore the selector
            // even if discovery fails part way through, including on an always-open chip.
            io.FindBars();
            Select(0x04);
            if ((io.ReadByte(0x30) & 1) == 0) throw new IOException("Inactive ITE monitor");
            ushort address = io.ReadWord(0x60);
            Thread.Sleep(1);
            if (address < 0x100 || (address & 0xF007) != 0 || address == 0xCF8 ||
                io.ReadWord(0x60) != address || io.ReadByte(0x07) != 0x04)
                throw new IOException("Invalid ITE monitor address");
            return address;
        }
        finally { Select(original); }
    }

    private Dictionary<int, byte> Snapshot(ILpcIo io, ushort address, ushort id)
    {
        ushort index = (ushort)(address + 5), data = (ushort)(address + 6);
        byte Input(byte register)
        {
            io.WritePort(index, register); // Only the EC index port ever receives output.
            byte value = io.ReadPort(data);
            if (id != 0x8688 && io.ReadPort(index) != register)
                throw new IOException("ITE register mismatch");
            return value;
        }

        bool small = IteSuperIoCodec.ThreeChannels(id);
        void CheckBank()
        {
            // Never select a bank, even after resume. Discard samples outside bank zero.
            if (!small && (Input(0x06) & 0xE0) != 0) throw new IOException("ITE bank unavailable");
        }
        CheckBank();
        if (Input(0x58) is not (0x90 or 0x7F)) throw new IOException("Unexpected ITE monitor vendor");
        byte configuration = Input(0x00);
        if ((configuration & 0x81) != 1 || id != 0x8665 && (configuration & 0x10) == 0)
            throw new IOException("ITE monitor not sampling");

        Dictionary<int, byte> bytes = [];
        void Take(byte register) => bytes.Add(register, Input(register));

        // Linux it87_init_device. Only sample enabled tachometers. On these chips
        // fans 1-3 are fixed 16-bit, and bit 2 of 0C can enable the sixth counter.
        int fans = (Input(0x13) >> 4) & 7;
        if (!small)
        {
            byte mode = Input(0x0C);
            fans |= (mode & 0x30) >> 1;
            if (id == 0x8665 ? (Input(0x0B) & 8) != 0 : (mode & 4) != 0) fans |= 0x20;
        }
        for (int i = 0; i < 6; i++)
        {
            if ((fans & (1 << i)) == 0) continue;
            var (low, high) = IteSuperIoCodec.FanRegisters(id, i + 1);
            Take(low);
            Take(high);
        }

        // Inputs 4-6 can instead be voltage pins. IT8665E has dedicated inputs.
        for (byte reg = 0x29; reg <= 0x2B; reg++) Take(reg);
        if (!small)
        {
            int mux = id == 0x8665 ? 0x2A : Input(0x77);
            for (byte reg = 0x2C; reg <= 0x2E; reg++, mux >>= 2)
                if ((mux & 2) != 0) Take(reg);
        }
        if (plus12?.Vin != plus5?.Vin && (plus12 is { Valid: true } || plus5 is { Valid: true }))
        {
            byte enabled = Input(0x50);
            if (plus12 is { Valid: true } a && (enabled & (1 << a.Vin)) != 0) Take(a.Register);
            if (plus5 is { Valid: true } b && (enabled & (1 << b.Vin)) != 0) Take(b.Register);
        }
        CheckBank();
        return bytes;
    }
}
