using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace UniHub.Adapter.OpenRgbBridge;

internal sealed class Piix : IEneBus, IDisposable
{
    private const uint Device = 41394u << 16;
    private readonly SafeFileHandle handle;

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[] input, int size,
        [Out] long[] output, int length, out int returned, IntPtr overlapped);

    private Piix()
    {
        using var driver = DriverTrust.PawnIoTrust.Open();
        var module = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "SmbusPIIX4.bin"));
        if (Convert.ToHexString(SHA256.HashData(module)) != "91F9B4B1C39E3D399CE48477A89D8F6BD3E58A2241064A4DAEC3A1513DFF56E5")
            throw new IOException("Unexpected SMBus module");
        handle = File.OpenHandle(@"\\.\PawnIO", FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        try
        {
            Io(0x821, module, 0);
            if (Call("ioctl_identity", 3) is not [0x3458494950, 0x0B00, 0x7E481462790B1022] ||
                Call("ioctl_piix4_port_sel", 1, -1)[0] != 0)
                throw new IOException("Unexpected FCH controller or port");
        }
        catch { handle.Dispose(); throw; }
    }

    private long[] Io(uint fn, byte[] data, int count)
    {
        var result = new long[count];
        if (!DeviceIoControl(handle, Device | fn << 2, data, data.Length, result, count * 8, out int n, 0))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        if (n != count * 8) throw new IOException($"Short PawnIO response {n}/{count * 8}");
        return result;
    }

    private long[] Call(string name, int count, params long[] args)
    {
        byte[] data = new byte[32 + args.Length * 8];
        Encoding.ASCII.GetBytes(name, data);
        Buffer.BlockCopy(args, 0, data, 32, data.Length - 32);
        return Io(0x841, data, count);
    }

    // One logical transaction includes address selection and verification. Never await under the mutex.
    internal static T Transaction<T>(Func<IEneBus, T> operation)
    {
        using var mutex = new Mutex(false, @"Global\Access_SMBUS.HTP.Method");
        try
        {
            if (!mutex.WaitOne(250)) throw new IOException("SMBus busy");
        }
        catch (AbandonedMutexException)
        {
            mutex.ReleaseMutex();
            throw new IOException("Abandoned SMBus transaction");
        }
        try
        {
            using var bus = new Piix();
            return operation(bus);
        }
        finally { mutex.ReleaseMutex(); }
    }

    internal static void Check(int address)
    {
        if (address is < 0x70 or > 0x77) throw new ArgumentOutOfRangeException(nameof(address));
    }

    private byte Read(int address, int command)
    {
        Check(address);
        return checked((byte)Call("ioctl_smbus_xfer", 1, address, 1, command, 2)[0]);
    }

    public bool Matches(int address)
    {
        try
        {
            for (int i = 0; i < 16; i++)
                if (Read(address, 0xA0 + i) != i) return false;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 433) { return false; }
        return !Bytes(address, 0x1030, 6).AsSpan().SequenceEqual("Micron"u8) &&
            Bytes(address, 0x1000, 16).AsSpan().SequenceEqual("AUDA0-E6K5-0101\0"u8) &&
            Bytes(address, 0x1C02, 1)[0] == EneFrame.Leds;
    }

    private void Select(int address, int register)
    {
        Check(address);
        Call("ioctl_smbus_xfer", 0, address, 0, 0, 3,
            System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(checked((ushort)register)));
    }

    private byte[] Bytes(int address, int start, int count)
    {
        var bytes = new byte[count];
        for (int i = 0; i < count; i++)
        {
            Select(address, start + i);
            bytes[i] = Read(address, 0x81);
        }
        return bytes;
    }

    public EneFrame ReadFrame(int address)
    {
        byte[] mode = Bytes(address, 0x8020, 4);
        return new(mode[0], mode[1], mode[2], mode[3], Convert.ToHexString(Bytes(address, 0x8160, EneFrame.Leds * 3)));
    }

    public void WriteFrame(int address, EneFrame frame)
    {
        bool changeSpeed = Bytes(address, 0x8022, 1)[0] != frame.Speed;
        foreach (var (register, value) in frame.Writes(changeSpeed))
        {
            Select(address, register);
            Call("ioctl_smbus_xfer", 0, address, 0, 1, 2, value);
        }
    }

    public void Dispose() => handle.Dispose();
}
