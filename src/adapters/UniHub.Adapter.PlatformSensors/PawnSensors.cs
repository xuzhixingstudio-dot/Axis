using System.Diagnostics;
using System.Runtime.Intrinsics.X86;
using LibreHardwareMonitor.PawnIo;

namespace UniHub.Adapter.PlatformSensors;

// Computer.Open instantiates Nct677X (configuration writes) and reads SMBIOS serials.
// Use only the public read operations of LHM's signed AMD module on the audited processor.
internal static class PawnSensors
{
    internal static Sensor[] Capture(bool elevated, bool running, Func<IEnumerable<Sensor>> read) =>
        elevated && running ? read().ToArray() : [];

    internal static bool Supports(string? cpu) =>
        cpu?.StartsWith("AMD Ryzen 9 9950X3D ", StringComparison.OrdinalIgnoreCase) == true &&
        X86Base.IsSupported && IsGraniteRidge(X86Base.CpuId(1, 0).Eax);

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
                var elapsed = Stopwatch.GetElapsedTime(before.Time, now);
                // Discard stale counters after suspend or a long interruption.
                return elapsed > TimeSpan.FromSeconds(30) ? null :
                    PackagePower(units, before.Energy, energy, elapsed);
            }
        }
    }

    internal static IEnumerable<Sensor> ReadCpu(string? cpu)
    {
        if (!Supports(cpu)) yield break;
        using var driver = DriverTrust.PawnIoTrust.Open();
        SignedLpcIo.VerifyLibrary();
        var module = new AmdFamily17();
        try
        {
            // Same bus mutex and constants as LHM 0.9.6 Amd17Cpu. Never issue SMU commands.
            using var pci = new Mutex(false, @"Global\Access_PCI");
            bool acquired;
            try { acquired = pci.WaitOne(500); }
            catch (AbandonedMutexException) { acquired = true; }
            if (acquired)
            {
                Sensor[] temperatures;
                try { temperatures = ReadTemperatures(module.ReadSmn); }
                finally { pci.ReleaseMutex(); }
                foreach (var sensor in temperatures) yield return sensor;
            }

            if (!module.ReadMsr(0xC0010299, out uint units, out _) ||
                !module.ReadMsr(0xC001029B, out uint energy, out _))
            {
                Power.Sample(0, 0, Stopwatch.GetTimestamp());
                yield break;
            }
            if (Power.Sample(units, energy, Stopwatch.GetTimestamp()) is decimal watts)
                yield return new("Package", "Power", watts, "amdcpu");
        }
        finally { module.Close(); }
    }

    // CPUID.1:EAX family 1Ah / model 44h, any stepping.
    internal static bool IsGraniteRidge(int signature) => (signature & 0x0FFF0FF0) == 0x00B40F40;

    // LHM 0.9.6 Amd17Cpu.Processor.UpdateSensors, model 44h. Its SVI readout
    // is explicitly disabled for Ryzen 9000. Only these two CCDs exist on 9950X3D.
    internal static Sensor[] ReadTemperatures(Func<uint, uint> readSmn)
    {
        List<Sensor> result = [];
        if (Temperature(readSmn(0x59800)) is decimal c)
            result.Add(new("Core (Tctl/Tdie)", "Temperature", c, "amdcpu"));
        for (uint i = 0; i < 2; i++)
            if (CcdTemperature(readSmn(0x59B08 + i * 4)) is decimal die)
                result.Add(new($"CCD{i + 1} (Tdie)", "Temperature", die, "amdcpu"));
        return result.ToArray();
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
        decimal value = (raw >> 21) * 0.125m - ((raw & 0x80000) == 0 ? 0 : 49);
        return value is > 0 and <= 125 ? value : null;
    }

    internal static decimal? PackagePower(uint units, uint before, uint after, TimeSpan elapsed)
    {
        int exponent = (int)(units >> 8 & 31);
        if (exponent == 0 || before == 0 || after == 0 || elapsed <= TimeSpan.Zero) return null;
        decimal value = (decimal)unchecked(after - before) / (1L << exponent) / (decimal)elapsed.TotalSeconds;
        return value is > 0 and < 1000 ? decimal.Round(value, 2) : null;
    }
}
