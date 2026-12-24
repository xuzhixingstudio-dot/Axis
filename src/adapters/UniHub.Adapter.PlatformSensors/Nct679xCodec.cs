using UniHub.Shared;

namespace UniHub.Adapter.PlatformSensors;

// External VIN wiring belongs to the board, not the Super I/O ID. Gain = (R1 + R2) / R2.
// NCT6796D §8.6.1 gives VIN0, 56k/10k (6.6) as a +12 V example. No universal +5 V pin.
internal readonly record struct Nct679xDivider(int Vin, decimal Gain)
{
    internal int Register => Vin switch
    {
        0 => 0x484, 1 => 0x481, 2 => 0x48C, 3 => 0x48D, 4 => 0x486,
        5 => 0x48A, 6 => 0x48B, 7 => 0x48E, 8 => 0x485, _ => -1
    };
}

// Nuvoton NCT6791D rev 1.11 §§9.249, 9.263–274, 9.338–342
// https://15h.org/images/3/3f/NCT6791D.PDF
// Nuvoton NCT6796D rev 0.6 §§8.6, 8.8.1, 9.208, 9.288–313
// https://www.nuvoton.com/resource-files/NCT6796D_Datasheet_V0_6.pdf
internal static class Nct679xCodec
{
    // CR20/21. Keep bit 3: D42x contains two different parts.
    internal static string? Identify(byte high, byte low) => Identify((ushort)(high << 8 | low));
    internal static string? Identify(ushort id) => (id & 0xFFF8) switch
    {
        0xC800 => "NCT6791D", 0xC910 => "NCT6792D", 0xD120 => "NCT6793D",
        0xD350 => "NCT6795D", 0xD420 => "NCT6796D", 0xD450 => "NCT6797D",
        0xD428 => "NCT6798D", 0xD800 => "NCT6799D", _ => null
    };

    // §8.8.1: CC/CD are the 13-bit count, CE/CF are the seventh 16-bit RPM.
    internal static ReadOnlySpan<int> FanRegisters(ushort id)
    {
        ReadOnlySpan<int> rpm = [0x4C0, 0x4C2, 0x4C4, 0x4C6, 0x4C8, 0x4CA, 0x4CE];
        return (id & 0xFFF8) is 0xD420 or 0xD450 or 0xD428 or 0xD800 ? rpm : rpm[..6];
    }

    internal static Sensor[] Decode(ushort id, IReadOnlyDictionary<int, byte> raw,
        Nct679xDivider? plus12 = null, Nct679xDivider? plus5 = null)
    {
        if (Identify(id) is not { } chip) return [];
        List<Sensor> sensors = [];
        void Add(string name, string kind, decimal value) => sensors.Add(new(name, kind, value, "board"));
        int? Word(int address) => raw.TryGetValue(address, out byte hi) &&
            raw.TryGetValue(address + 1, out byte lo) ? hi << 8 | lo : null;

        string[] inputs = ["System", "CPU", "AUXTIN0", "AUXTIN1", "AUXTIN2", "AUXTIN3"];
        for (int i = 0; i < inputs.Length; i++)
            if (raw.TryGetValue(0x490 + i, out byte t) && t is > 0 and < 125)
                Add(inputs[i], "Temperature", t);

        // Agent 0 domain 0 only. Disabled PECI resets to 40 °C and ARTR errors leave
        // the last temperature latched. Never publish this value for a virtual or stale source.
        if ((raw.GetValueOrDefault(0x701) & 0x81) == 0x81 && (raw.GetValueOrDefault(0x703) & 0x10) != 0 &&
            raw.TryGetValue(0x704, out byte config) && (config & 0x83) == 0 &&
            Word(0x717) is >= 0x8200 and < 0xFFFF && Word(0x720) is int peci &&
            (peci >> 8) is > 0 and < 125 && (peci & 0x3F) == 0)
            Add("PECI 0", "Temperature", peci / 256m);

        void Voltage(string name, int address, decimal gain, decimal min, decimal max)
        {
            if (!raw.TryGetValue(address, out byte adc) || adc is 0 or 255) return;
            decimal volts = adc * 0.008m * gain;
            if (volts >= min && volts <= max) Add(name, "Voltage", volts);
        }
        Voltage("Vcore", 0x480, 1, 0.1m, 2m);
        Voltage("+3.3V", 0x483, 2, 2.97m, 3.63m);
        Voltage("3VSB", 0x487, 2, 2.97m, 3.63m);
        if ((raw.GetValueOrDefault(0x05D) & 1) != 0) Voltage("VBAT", 0x488, 2, 1.5m, 3.6m);
        if (plus12?.Vin != plus5?.Vin)
        {
            if (plus12 is { Register: >= 0, Gain: > 1 and <= 20 } a)
                Voltage("+12V", a.Register, a.Gain, 10.8m, 13.2m);
            if (plus5 is { Register: >= 0, Gain: > 1 and <= 20 } b)
                Voltage("+5V", b.Register, b.Gain, 4.5m, 5.5m);
        }

        var fans = FanRegisters(id);
        for (int i = 0; i < fans.Length; i++)
            if (Word(fans[i]) is int rpm && rpm != 0xFFFF)
                Add($"NCT679x Fan {i + 1}", "Fan", rpm);
        if (!sensors.Any(s => s.Value != 0)) return [];
        Add(chip, "ChipId", id);
        return [.. sensors];
    }

    // Called from Codec.BoardMetric at integration. System, CPU, Vcore and the main rails
    // already have standard mappings there. Keep physical fan numbers even across holes.
    internal static Metric? BoardMetric(Sensor s)
    {
        if (s.Hardware != "board") return null;
        if (s.Kind == "ChipId" && s.Value is >= 0 and <= ushort.MaxValue && Identify((ushort)s.Value) == s.Name)
            return new("board.chip", $"{s.Name} Super I/O", s.Value, "", 0, $"PawnIO · 0x{(int)s.Value:X4}");
        if (s.Kind == "Temperature" && s.Name is "AUXTIN0" or "AUXTIN1" or "AUXTIN2" or "AUXTIN3" or "PECI 0")
            return new(s.Name == "PECI 0" ? "board.peci.0" : $"board.auxtin.{s.Name[^1]}",
                $"主板 {s.Name} 温度", s.Value, "°C", s.Name == "PECI 0" ? 2 : 0);
        if (s.Kind == "Voltage" && s.Name is "3VSB" or "VBAT")
            return new("voltage." + s.Name.ToLowerInvariant(), $"{s.Name} 电压", s.Value, "V", 3);
        const string prefix = "NCT679x Fan ";
        if (s.Kind == "Fan" && s.Name.Length == prefix.Length + 1 && s.Name.StartsWith(prefix, StringComparison.Ordinal)
            && s.Name[^1] is >= '1' and <= '7' && s.Value is >= 0 and < 65535)
            return new($"fan.{s.Name[^1]}", $"主板风扇 {s.Name[^1]}", s.Value, "RPM", 0,
                s.Value == 0 ? "0 RPM · 停转或未接线" : null);
        return null;
    }
}
