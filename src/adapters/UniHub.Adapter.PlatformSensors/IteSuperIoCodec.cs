using UniHub.Shared;

namespace UniHub.Adapter.PlatformSensors;

// Board calibration includes the ADC step and external divider. No assumed VIN wiring or
// universal ADC scale (in particular, sources disagree on the IT8792E's mV per count).
internal readonly record struct IteSuperIoRail(int Vin, decimal VoltsPerCount)
{
    internal bool Valid => Vin is >= 0 and <= 6 && VoltsPerCount is > 0 and < 1;
    internal byte Register => (byte)(0x20 + Vin);
}

// Register pairs, alternate IT8665E fan 6 and count floor:
// https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/master/LibreHardwareMonitorLib/Hardware/Motherboard/Lpc/IT87XX.cs
// FAN16_FROM_REG and multiplexed temperature/VIN inputs:
// https://github.com/torvalds/linux/blob/master/drivers/hwmon/it87.c
// https://github.com/frankcrawford/it87/blob/master/it87.c (IT8665E, IT8688E, IT8696E)
internal static class IteSuperIoCodec
{
    // CR20/21 are exact IDs. LHM and it87 use 8733 for the IT8792E family (also
    // shared by other variants). 8792 is the requested model-number alias.
    internal static string? Identify(ushort id) => id switch
    {
        0x8688 => "IT8688E", 0x8689 => "IT8689E", 0x8696 => "IT8696E",
        0x8686 => "IT8686E", 0x8665 => "IT8665E", 0x8733 or 0x8792 => "IT8792E",
        _ => null
    };

    internal static bool ThreeChannels(ushort id) => id is 0x8733 or 0x8792;

    internal static (byte Low, byte High) FanRegisters(ushort id, int channel) => channel switch
    {
        1 => (0x0D, 0x18), 2 => (0x0E, 0x19), 3 => (0x0F, 0x1A),
        4 => (0x80, 0x81), 5 => (0x82, 0x83),
        6 when id == 0x8665 => (0x93, 0x94), 6 => (0x4C, 0x4D),
        _ => throw new ArgumentOutOfRangeException(nameof(channel))
    };

    // A missing register means the channel was disabled or unavailable. Never substitute zero.
    internal static Sensor[] Decode(ushort id, IReadOnlyDictionary<int, byte> raw,
        IteSuperIoRail? plus12 = null, IteSuperIoRail? plus5 = null)
    {
        if (Identify(id) is not { } chip) return [];
        List<Sensor> result = [];
        for (int channel = 1; channel <= (ThreeChannels(id) ? 3 : 6); channel++)
        {
            if (raw.TryGetValue(0x28 + channel, out byte t) && ValidTemperature(unchecked((sbyte)t)))
                result.Add(new($"ITE Temp {channel}", "Temperature", unchecked((sbyte)t), "board"));

            var (low, high) = FanRegisters(id, channel);
            if (!raw.TryGetValue(low, out byte lo) || !raw.TryGetValue(high, out byte hi)) continue;
            int count = lo | hi << 8;
            // FFFF is a stopped fan. Zero is invalid, as are implausibly short counts.
            if (count <= 0x3F) continue;
            decimal rpm = count == 0xFFFF ? 0 : 1_350_000m / (2 * count);
            result.Add(new($"ITE Fan {channel}", "Fan", rpm, "board"));
        }

        void Voltage(IteSuperIoRail? rail, string name, decimal min, decimal max)
        {
            if (rail is not { Valid: true } r || !raw.TryGetValue(r.Register, out byte adc) || adc is 0 or 255) return;
            decimal volts = adc * r.VoltsPerCount;
            if (volts >= min && volts <= max) result.Add(new(name, "Voltage", volts, "board"));
        }
        if (plus12?.Vin != plus5?.Vin)
        {
            Voltage(plus12, "+12V", 10.8m, 13.2m);
            Voltage(plus5, "+5V", 4.5m, 5.5m);
        }
        if (result.Count == 0) return [];
        result.Add(new(chip, "ChipId", id, "board"));
        return [.. result];
    }

    // Match Codec.SensorMetrics' range. Also reject floating/reset inputs (FF/00).
    private static bool ValidTemperature(decimal value) => value is > -30 and < 125 and not (-1 or 0);

    internal static Metric? BoardMetric(Sensor s)
    {
        if (s.Hardware != "board") return null;
        if (s.Kind == "ChipId" && s.Value is >= 0 and <= ushort.MaxValue &&
            s.Value == (ushort)s.Value && Identify((ushort)s.Value) is { } chip && chip == s.Name)
            return new("board.chip", $"{chip} Super I/O", s.Value, "", 0, $"PawnIO · 0x{(int)s.Value:X4}");
        if (s.Name.Length == 0 || s.Name[^1] is < '1' or > '6') return null;
        char channel = s.Name[^1];
        if (s.Kind == "Fan" && s.Name == $"ITE Fan {channel}" && s.Value is >= 0 and < 65535)
            return new($"fan.{channel}", $"主板风扇 {channel}", s.Value, "RPM", 0,
                s.Value == 0 ? "0 RPM · 停转或未接线" : null);
        if (s.Kind == "Temperature" && s.Name == $"ITE Temp {channel}" && ValidTemperature(s.Value))
            return new($"board.ite.temp.{channel}", $"主板温度 {channel}", s.Value, "°C", 0);
        return null; // Codec.BoardMetric already handles +12V / +5V.
    }
}
