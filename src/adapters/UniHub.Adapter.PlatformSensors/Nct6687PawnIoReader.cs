using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using LibreHardwareMonitor.PawnIo;

namespace UniHub.Adapter.PlatformSensors;

internal interface ILpcIo : IDisposable
{
    void SelectSlot(int slot);
    void FindBars();
    byte ReadByte(byte register);
    ushort ReadWord(byte register);
    void SelectMonitor();
    byte ReadPort(ushort port);
    void WritePort(ushort port, byte value);
}

// LHM's internal LpcIo uses Execute(), which substitutes zeros for failed operations.
// Bind only its embedded LpcIO module and use the status-returning form of the same IOCTLs.
internal sealed class SignedLpcIo : ILpcIo
{
    private static readonly Lazy<Type> Module = new(() =>
    {
        var assembly = typeof(AmdFamily17).Assembly;
        using var file = File.OpenRead(assembly.Location);
        if (Convert.ToHexString(SHA256.HashData(file)) !=
            "984B539048880D37257A5EDEAB36378152C54943069F400D68A34565292D35DA")
            throw new IOException("Unexpected LHM assembly");
        return assembly.GetType("LibreHardwareMonitor.PawnIo.LpcIo", throwOnError: true)!;
    });

    internal static void VerifyLibrary() => _ = Module.Value;

    private readonly PawnIo pawn;

    internal SignedLpcIo()
    {
        using var driver = DriverTrust.PawnIoTrust.Open();
        var type = Module.Value;
        var field = type.GetField("_pawnIO", BindingFlags.NonPublic | BindingFlags.Instance);
        if (field?.GetValue(Activator.CreateInstance(type)) is not PawnIo { IsLoaded: true } loaded)
            throw new IOException("LpcIO unavailable");
        pawn = loaded;
    }

    private long Call(string operation, long[] args, uint count = 0)
    {
        long[] result = new long[count];
        if (!pawn.IsLoaded || pawn.ExecuteHr(operation, args, (uint)args.Length, result, count, out uint size) != 0 ||
            size != count) throw new IOException("LpcIO transaction failed");
        return count == 0 ? 0 : result[0];
    }

    public void SelectSlot(int slot) => Call("ioctl_select_slot", [slot]);
    public void FindBars() => Call("ioctl_find_bars", []);
    public byte ReadByte(byte register) => (byte)Call("ioctl_superio_inb", [register], 1);
    public ushort ReadWord(byte register) => (ushort)Call("ioctl_superio_inw", [register], 1);
    public void SelectMonitor() => Call("ioctl_superio_outb", [7, 0x0B]);
    public byte ReadPort(ushort port) => (byte)Call("ioctl_pio_inb", [port], 1);
    public void WritePort(ushort port, byte value) => Call("ioctl_pio_outb", [port, value]);
    public void Dispose() => pawn.Close();
}

internal sealed class Nct6687PawnIoReader
{
    internal const string Isa = @"Global\Access_ISA";
    internal const string IsaBus = @"Global\Access_ISABUS.HTP.Method";
    private readonly Func<ILpcIo> open;
    private readonly string suffix;

    internal Nct6687PawnIoReader() : this(() => new SignedLpcIo(), "") { }

    internal Nct6687PawnIoReader(Func<ILpcIo> open, string suffix)
    {
        this.open = open;
        this.suffix = suffix;
    }

    internal static bool Unavailable(Exception e) => e is IOException or UnauthorizedAccessException or
        WaitHandleCannotBeOpenedException or TypeInitializationException or TargetInvocationException or
        TypeLoadException or MemberAccessException or System.ComponentModel.Win32Exception;

    internal static bool Matches(string? vendor, string? product) =>
        string.Equals(vendor, "Micro-Star International Co., Ltd.", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(product, "MEG X870E GODLIKE (MS-7E48)", StringComparison.OrdinalIgnoreCase);

    internal Sensor[] Read() => Transaction(ec =>
    {
        var page = new byte[96];
        for (int i = 0; i < page.Length; i++)
            page[i] = ec.Read((ushort)(0x100 + i));
        var sensors = Nct6687ReadOnlyCodec.Decode(page, thermistorChannel: 6);
        return sensors.Length == 0 ? sensors : [.. sensors, new Sensor("NCT6687", "ChipId", ec.ChipId, "board")];
    });

    internal T Transaction<T>(Func<Ec, T> action)
    {
        using var isa = Acquire(Isa + suffix);
        using var bus = Acquire(IsaBus + suffix);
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
                if ((id & 0xFFF0) != 0xD590 || io.ReadWord(0x20) != id)
                    throw new IOException("Unexpected Super I/O");
                io.FindBars();
                io.SelectMonitor();
                if (io.ReadByte(7) != 0x0B || (io.ReadByte(0x30) & 1) == 0)
                    throw new IOException("Inactive monitor");
                address = io.ReadWord(0x60);
                Thread.Sleep(1);
                if (address < 0x100 || (address & 0xF007) != 0 || address == 0xCF8 ||
                    io.ReadWord(0x60) != address || io.ReadByte(7) != 0x0B)
                    throw new IOException("Invalid EC address");
            }
            finally { io.WritePort(port, 0xAA); }
            return action(new Ec(io, address, id));
        }
        throw new IOException("No Super I/O");
    }

    private sealed class Lease(Mutex mutex) : IDisposable
    {
        public void Dispose()
        {
            using (mutex) mutex.ReleaseMutex();
        }
    }

    private static Lease Acquire(string name)
    {
        var mutex = new Mutex(false, name);
        try
        {
            if (!mutex.WaitOne(100)) throw new IOException("ISA busy");
        }
        catch (AbandonedMutexException) { /* Ownership transferred. Probe from scratch. */ }
        catch { mutex.Dispose(); throw; }
        return new Lease(mutex);
    }

    internal sealed class Ec(ILpcIo io, ushort address, ushort id)
    {
        internal ushort ChipId => id;
        internal byte Read(ushort register) => Transfer(register, null);

        internal void WriteFanRegister(ushort register, byte value)
        {
            bool sysDuty = register is >= 0xBE0 and <= 0xC7C && (register & 1) == 0 &&
                (register - 0xBE0) % 0x18 <= 12;
            if (id != 0xD592 || !sysDuty && register is not (0xA00 or 0xA01 or 0xA28 or 0xA29) ||
                register == 0xA01 && value is not (0x80 or 0x40) || register == 0xA29 && value < 102)
                throw new IOException("Invalid fan transaction");
            Transfer(register, value);
        }

        private byte Transfer(ushort register, byte? value)
        {
            ushort page = (ushort)(address + 4);
            var start = Stopwatch.GetTimestamp();
            while (io.ReadPort(page) != 0xFF)
            {
                if (Stopwatch.GetElapsedTime(start).TotalMilliseconds >= 20)
                    throw new IOException("EC busy");
                Thread.Sleep(1);
            }
            io.WritePort(page, (byte)(register >> 8));
            try
            {
                io.WritePort((ushort)(address + 5), (byte)register);
                ushort data = (ushort)(address + 6);
                if (!value.HasValue) return io.ReadPort(data);
                io.WritePort(data, value.Value);
                return value.Value;
            }
            finally { io.WritePort(page, 0xFF); }
        }
    }
}
