using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace UniHub.Adapter.PlatformSensors;

internal static class NvmeTempProbe
{
    // winioctl.h STORAGE_PROPERTY_ID: 48 + 4. 54 is StorageDevicePhysicalTopologyProperty.
    internal const uint StorageDeviceTemperatureProperty = 52;
    internal const uint IoctlStorageQueryProperty = 0x002D1400;
    private const int HeaderSize = 24;
    private const int InfoSize = 16;
    internal readonly record struct Reading(int Celsius, int? Warning, int? Critical);

    internal static Drive Read(Drive fallback, Func<byte[]?> query)
    {
        try
        {
            if (Parse(query()) is { } result)
                return fallback with
                {
                    TemperatureC = result.Celsius, WarningTemperatureC = result.Warning,
                    CriticalTemperatureC = result.Critical, FromTemperatureDescriptor = true
                };
        }
        catch (Exception e) when (e is Win32Exception or UnauthorizedAccessException or IOException)
        {
            // Access and storage driver support vary per disk. Never reuse an earlier sample.
        }
        return fallback;
    }

    internal static Reading? Parse(ReadOnlySpan<byte> descriptor)
    {
        if (descriptor.Length < HeaderSize) return null;
        uint version = BinaryPrimitives.ReadUInt32LittleEndian(descriptor);
        uint size = BinaryPrimitives.ReadUInt32LittleEndian(descriptor[4..]);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(descriptor[12..]);
        if (version != HeaderSize + InfoSize || size > descriptor.Length || count == 0 ||
            size < HeaderSize + count * InfoSize) return null;

        // Index zero is the NVMe composite. Do not substitute a controller or NAND sensor.
        for (int i = 0; i < count; i++)
        {
            var info = descriptor[(HeaderSize + i * InfoSize)..];
            if (BinaryPrimitives.ReadUInt16LittleEndian(info) != 0) continue;
            if (Degrees(info[2..]) is not int current) return null;
            return new(current, Degrees(descriptor[10..]), Degrees(descriptor[8..]));
        }
        return null;
    }

    private static int? Degrees(ReadOnlySpan<byte> bytes)
    {
        // SHORT in Celsius. Exclude STORAGE_TEMPERATURE_VALUE_NOT_REPORTED (0x8000)
        // and implausible values such as a driver converting an absent Kelvin value.
        short value = BinaryPrimitives.ReadInt16LittleEndian(bytes);
        return value is >= -55 and <= 200 ? value : null;
    }

    [SupportedOSPlatform("windows")]
    internal static byte[]? Query(uint diskNumber)
    {
        // No data access rights. Share existing readers and writers, OPEN_EXISTING only.
        using var handle = CreateFileW($@"\\.\PhysicalDrive{diskNumber}", 0, FileShare.ReadWrite, 0, FileMode.Open, 0, 0);
        if (handle.IsInvalid) return null;
        // STORAGE_PROPERTY_QUERY with PropertyStandardQuery and zeroed AdditionalParameters.
        uint[] query = [StorageDeviceTemperatureProperty, 0, 0];
        byte[] output = new byte[4096];
        if (!DeviceIoControl(handle, IoctlStorageQueryProperty, query, query.Length * sizeof(uint),
                output, output.Length, out uint returned, 0) || returned > output.Length) return null;
        return output[..(int)returned];
    }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share, nint security,
        FileMode disposition, uint flags, nint template);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, [In] uint[] input, int inputSize,
        [Out] byte[] output, int outputSize, out uint returned, nint overlapped);
}
