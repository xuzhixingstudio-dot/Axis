using System.Buffers.Binary;

namespace UniHub.Adapter.PlatformSensors;

// MSI X870E / NCT6687-R monitor layout. The input begins at EC 0x100.
// Reference: https://github.com/Fred78290/nct6687d/blob/main/nct6687.c
// AMD voltage channels and MSI alternate tachometer order (MS-7E48).
internal static class Nct6687ReadOnlyCodec
{
    private const int MonitorLength = 0x60;

    internal static Sensor[] Decode(ReadOnlySpan<byte> page, int? thermistorChannel = null)
    {
        if (page.Length < MonitorLength) return [];
        page = page[..MonitorLength];
        if (!page.ContainsAnyExcept((byte)0) || !page.ContainsAnyExcept(byte.MaxValue)) return [];

        List<Sensor> sensors = [];
        Temperature(sensors, page, 0, "CPU");
        Temperature(sensors, page, 1, "System");
        Temperature(sensors, page, 2, "VRM MOS");
        Temperature(sensors, page, 3, "PCH");
        Temperature(sensors, page, 5, "Aux");
        // External probes depend on board wiring. Require an explicit, independently
        // verified channel instead of guessing from the value of an auxiliary input.
        if (thermistorChannel is >= 6 and < 16)
            Temperature(sensors, page, thermistorChannel.Value, "T_SENSOR");

        Voltage(sensors, page, 0x20, "+12V", 12);
        Voltage(sensors, page, 0x22, "+5V", 5);
        Voltage(sensors, page, 0x24, "VSOC");
        Voltage(sensors, page, 0x26, "DIMM", 2);
        Voltage(sensors, page, 0x28, "Vcore");
        Voltage(sensors, page, 0x30, "+3.3V");
        Voltage(sensors, page, 0x38, "AVSB");
        Voltage(sensors, page, 0x3A, "VREF");
        Rpm(sensors, page, 0x40, "CPU Fan");
        Rpm(sensors, page, 0x42, "Pump Fan");
        Rpm(sensors, page, 0x44, "Chipset Fan");
        Rpm(sensors, page, 0x46, "EZ-Connect Fan");
        for (int i = 4; i <= 8; i++)
            Rpm(sensors, page, 0x40 + i * 2, $"Tach #{i}");
        Rpm(sensors, page, 0x52, "System Fan #7");
        for (int i = 0; i < 6; i++)
            Rpm(sensors, page, 0x5E - 2 * i, $"System Fan #{i + 1}");
        return sensors.ToArray();
    }

    private static void Temperature(List<Sensor> sensors, ReadOnlySpan<byte> page, int channel, string name)
    {
        int offset = 2 * channel;
        if (page[offset] == 0xff && page[offset + 1] == 0xff) return;
        decimal celsius = unchecked((sbyte)page[offset]) + (page[offset + 1] >> 7) * 0.5m;
        if (celsius is > -30 and < 125 && celsius != 0)
            sensors.Add(new(name, "Temperature", celsius, "board"));
    }

    private static void Voltage(List<Sensor> sensors, ReadOnlySpan<byte> page, int offset, string name, int gain = 1)
    {
        // Left-aligned 12-bit millivolts. LHM's x2 VIN4 and x0.5 board correction cancel.
        int millivolts = BinaryPrimitives.ReadUInt16BigEndian(page[offset..]) >> 4;
        if (millivolts is > 0 and < 0xfff)
            sensors.Add(new(name, "Voltage", gain * millivolts / 1000m, "board"));
    }

    private static void Rpm(List<Sensor> sensors, ReadOnlySpan<byte> page, int offset, string name)
    {
        ushort rpm = BinaryPrimitives.ReadUInt16BigEndian(page[offset..]);
        if (rpm != ushort.MaxValue)
            sensors.Add(new(name, "Fan", rpm, "board"));
    }
}
