using System.Diagnostics;
using LibreHardwareMonitor.PawnIo;

namespace UniHub.Adapter.PlatformSensors;

// Computer.Open instantiates Nct677X (configuration writes) and reads SMBIOS serials.
// Only use the two audited CPU modules, after desktop and processor approval.
internal static class PawnSensors
{
    internal static Sensor[] Capture(bool elevated, bool running, Func<IEnumerable<Sensor>> read) =>
        elevated && running ? read().ToArray() : [];

    private static readonly EnergySampler Power = new();

    internal sealed class EnergySampler
    {
        private (uint Units, uint Energy, long Time)? previous;
        private readonly Lock gate = new();

        internal decimal? Sample(uint units, uint energy, long now)
        {
            lock (gate)
            {
                if (previous is { } last && now <= last.Time) return null;
                var baseline = previous;
                previous = energy == 0 ? null : (units, energy, now);
                if (baseline is not { } before || units != before.Units) return null;
                return PackagePower(units, before.Energy, energy, Stopwatch.GetElapsedTime(before.Time, now));
            }
        }
    }

    internal static Sensor[] ReadCpu(CpuProfile profile)
    {
        using var driver = DriverTrust.PawnIoTrust.Open();
        SignedLpcIo.VerifyLibrary();
        if (profile.Intel)
        {
            var intel = new IntelMsr();
            try
            {
                return ReadIntel(profile.CoreDts, address =>
                    intel.ReadMsr(address, out uint low, out _) ? low : null);
            }
            finally { intel.Close(); }
        }

        var module = new AmdFamily17();
        try
        {
            // Same bus mutex and constants as LHM 0.9.6 Amd17Cpu. Never issue SMU commands.
            using var pci = new Mutex(false, @"Global\Access_PCI");
            bool acquired;
            try { acquired = pci.WaitOne(500); }
            catch (AbandonedMutexException) { acquired = true; }
            Sensor[] temperatures = [];
            if (acquired)
            {
                try { temperatures = ReadTemperatures(module.ReadSmn, profile); }
                finally { pci.ReleaseMutex(); }
            }

            if (!module.ReadMsr(0xC0010299, out uint units, out _) ||
                !module.ReadMsr(0xC001029B, out uint energy, out _))
            {
                Power.Sample(0, 0, Stopwatch.GetTimestamp());
                return temperatures;
            }
            return Power.Sample(units, energy, Stopwatch.GetTimestamp()) is decimal watts
                ? [.. temperatures, new("Package", "Power", watts, "amdcpu")] : temperatures;
        }
        finally { module.Close(); }
    }

    internal static Sensor[] ReadIntel(bool coreDts, Func<uint, uint?> read)
    {
        // IA32_TEMPERATURE_TARGET[23:16]. No model default if the target is absent.
        if (read(0x1A2) is not uint target) return [];
        int tjMax = (int)((target >> 16) & 0xFF);
        if (tjMax is < 70 or > 115) return [];
        List<Sensor> result = [];
        void Add(uint address, string name)
        {
            if (read(address) is not uint status || (status & 0x80000000) == 0) return;
            int temperature = tjMax - (int)((status >> 16) & 0xFF);
            if (temperature > 0) result.Add(new(name, "Temperature", temperature, "intelcpu"));
        }
        Add(0x1B1, "Package DTS");
        if (coreDts) Add(0x19C, "Sampled Core DTS");
        return [.. result];
    }

    // Amd17Cpu.Processor.UpdateSensors and k10temp. Tctl stays the control
    // temperature. Only report a separate, corrected Tdie for known offsets.
    internal static Sensor[] ReadTemperatures(Func<uint, uint> readSmn, CpuProfile profile)
    {
        List<Sensor> result = [];
        if (Temperature(readSmn(0x59800)) is decimal c && c > profile.Offset)
        {
            result.Add(new(profile.Offset == 0 ? "Core (Tctl/Tdie)" : "Core (Tctl)", "Temperature", c, "amdcpu"));
            if (profile.Offset != 0) result.Add(new("Core (Tdie)", "Temperature", c - profile.Offset, "amdcpu"));
        }
        for (uint i = 0; i < profile.CcdCount; i++)
            if (CcdTemperature(readSmn(profile.CcdBase + i * 4)) is decimal die)
                result.Add(new($"CCD{i + 1} (Tdie)", "Temperature", die, "amdcpu"));
        return [.. result];
    }

    internal static decimal? CcdTemperature(uint raw)
    {
        // Bit 11 is valid. With it set this is LHM's low 12 bits * 0.125 - 305.
        if ((raw & 0x800) == 0) return null;
        decimal value = (raw & 0x7FF) * 0.125m - 49;
        return value is > 0 and < 125 ? value : null;
    }

    // Module load/IO failure may be reported as a zero-filled buffer.
    internal static decimal? Temperature(uint raw)
    {
        // k10temp: RangeSel and TjSel=3 select the same range, never subtract twice.
        bool shifted = (raw & 0x80000) != 0 || (raw & 0x30000) == 0x30000;
        decimal value = (raw >> 21) * 0.125m - (shifted ? 49 : 0);
        return value is > 0 and < 125 ? value : null;
    }

    internal static decimal? PackagePower(uint units, uint before, uint after, TimeSpan elapsed)
    {
        int exponent = (int)(units >> 8 & 31);
        // Bound the unit and interval together: a reset cannot look like a full
        // 32-bit wrap at plausible desktop power (65536 J / 30 s at exponent 16).
        if (exponent is < 8 or > 16 || before is 0 or uint.MaxValue || after is 0 or uint.MaxValue ||
            elapsed < TimeSpan.FromMilliseconds(50) || elapsed > TimeSpan.FromSeconds(30)) return null;
        decimal value = (decimal)unchecked(after - before) / (1L << exponent) / (decimal)elapsed.TotalSeconds;
        return value is >= 0.01m and < 500 ? decimal.Round(value, 2) : null;
    }
}
