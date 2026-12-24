using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Text;
using System.Text.RegularExpressions;

namespace UniHub.Adapter.PlatformSensors;

internal readonly record struct CpuIdentity(string Vendor, int Signature, string Brand, int ThermalFeatures,
    bool HasMsr, bool Guest)
{
    internal static CpuIdentity Current()
    {
        if (!X86Base.IsSupported) return default;
        var (max, b, c, d) = X86Base.CpuId(0, 0);
        if (max < 1) return default;
        var (signature, _, features, flags) = X86Base.CpuId(1, 0);
        // A Windows host running VBS can also advertise a hypervisor. Only the Hyper-V
        // root partition has CreatePartitions. SMBIOS vetoes still take precedence.
        bool guest = features < 0 && !HyperVRoot();
        Span<int> brand = stackalloc int[12];
        if ((uint)X86Base.CpuId(unchecked((int)0x80000000), 0).Eax < 0x80000004)
            return new("", signature, "", 0, false, guest);
        for (int i = 0; i < 12; i += 4)
            (brand[i], brand[i + 1], brand[i + 2], brand[i + 3]) =
                X86Base.CpuId(unchecked((int)0x80000002) + i / 4, 0);
        return new(Text([b, d, c]), signature, Text(brand).TrimEnd('\0'),
            max >= 6 ? X86Base.CpuId(6, 0).Eax : 0, (flags & (1 << 5)) != 0, guest);
    }

    private static string Text(ReadOnlySpan<int> words) => Encoding.ASCII.GetString(MemoryMarshal.AsBytes(words));

    private static bool HyperVRoot()
    {
        var (max, b, c, d) = X86Base.CpuId(0x40000000, 0);
        return max >= 0x40000003 && Text([b, c, d]) == "Microsoft Hv" &&
            X86Base.CpuId(0x40000001, 0).Eax == 0x31237648 && (X86Base.CpuId(0x40000003, 0).Ebx & 1) != 0;
    }
}

// One physical package. Match both sources to the complete retail name, never a brand prefix.
internal sealed record CpuProfile(bool Intel = false, int Offset = 0, uint CcdBase = 0, int CcdCount = 0,
    bool CoreDts = false, bool Confirmed = false)
{
    // The board telemetry slot forwards board.* verbatim. Keep Intel DTS and
    // offset-corrected AMD Tdie separate from the existing Tctl fan source.
    internal ImmutableArray<string> Keys => Intel
        ? CoreDts ? ["board.cpu.package", "board.cpu.core"] : ["board.cpu.package"]
        : CcdCount switch
        {
            2 => ["tctl", "package", "ccd.1", "ccd.2"],
            1 => ["tctl", "package", "ccd.1"],
            _ => Offset == 0 ? ["tctl", "package"] : ["tctl", "package", "board.cpu.tdie"]
        };

    internal static CpuProfile? Match(BoardIdentity board, string? name, CpuIdentity cpu)
    {
        if (board == default || cpu.Guest || !cpu.HasMsr || string.IsNullOrWhiteSpace(name) ||
            string.IsNullOrWhiteSpace(cpu.Brand) || (cpu.Signature & 0xF000F000) != 0 ||
            BoardApprovalPolicy.Evaluate(board).Reason is BoardDenial.VirtualMachine or BoardDenial.MobileOrLaptop or BoardDenial.Server)
            return null;

        static string Normalize(string s) => string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
        string brand = Normalize(name);
        if (brand != Normalize(cpu.Brand)) return null;

        // CPUID.1:EAX display family/model, ignoring stepping.
        int family = (cpu.Signature >> 8) & 15;
        int model = (cpu.Signature >> 4) & 15;
        if (family is 6 or 15) model |= (cpu.Signature >> 12) & 0xF0;
        if (family == 15) family += (cpu.Signature >> 20) & 255;
        if (cpu.Vendor == "AuthenticAMD")
            return Ryzen(family, model, brand);
        if (cpu.Vendor == "GenuineIntel" && family == 6)
            return Core(model, brand, cpu.ThermalFeatures);
        return null;
    }

    private static CpuProfile? Ryzen(int family, int model, string brand)
    {
        var match = Regex.Match(brand, @"\AAMD RYZEN ([3579] [0-9]{4}[A-Z0-9]*)(?: (?:QUAD|SIX|EIGHT|4|6|8|12|16)-CORE PROCESSOR)?\z");
        if (!match.Success) return null;
        string sku = match.Groups[1].Value;
        return (family, model, sku) switch
        {
            (0x17, 0x01, "5 1600X" or "7 1700X" or "7 1800X") => new(Offset: 20),
            (0x17, 0x01, "3 1200" or "3 1300X" or "5 1400" or "5 1500X" or "5 1600" or "7 1700") => new(),
            (0x17, 0x08, "7 2700X") => new(Offset: 10),
            (0x17, 0x08, "5 2600" or "5 2600X" or "7 2700") => new(),
            (0x17, 0x71, "3 3100" or "3 3300X" or "5 3600" or "5 3600X" or "5 3600XT" or
                "7 3700X" or "7 3800X" or "7 3800XT") => new(CcdBase: 0x59954, CcdCount: 1),
            (0x17, 0x71, "9 3900X" or "9 3900XT" or "9 3950X") => new(CcdBase: 0x59954, CcdCount: 2),
            (0x19, 0x21, "5 5600" or "5 5600X" or "5 5600X3D" or "7 5700X" or "7 5700X3D" or
                "7 5800X" or "7 5800X3D") => new(CcdBase: 0x59954, CcdCount: 1),
            (0x19, 0x21, "9 5900X" or "9 5950X") => new(CcdBase: 0x59954, CcdCount: 2),
            (0x19, 0x61, "5 7500F" or "5 7600" or "5 7600X" or "5 7600X3D" or "7 7700" or "7 7700X" or
                "7 7800X3D") => new(CcdBase: 0x59B08, CcdCount: 1),
            (0x19, 0x61, "9 7900" or "9 7900X" or "9 7900X3D" or "9 7950X" or "9 7950X3D") =>
                new(CcdBase: 0x59B08, CcdCount: 2),
            (0x1A, 0x44, "5 9600X" or "7 9700X" or "7 9800X3D") => new(CcdBase: 0x59B08, CcdCount: 1),
            (0x1A, 0x44, "9 9900X" or "9 9900X3D" or "9 9950X" or "9 9950X3D") =>
                new(CcdBase: 0x59B08, CcdCount: 2, Confirmed: sku == "9 9950X3D"),
            _ => null
        };
    }

    private static CpuProfile? Core(int model, string brand, int features)
    {
        // CPUID.06H:EAX[6] package thermal management, [0] core DTS.
        if ((features & 0x40) == 0) return null;
        var match = Regex.Match(brand, @"\A(?:(11|12|13|14)TH GEN )?INTEL\(R\) CORE\(TM\) (I[3579]-[0-9]{4,5}[A-Z]*)(?: CPU)?(?: @ [0-9]\.[0-9]{2}GHZ)?\z");
        if (!match.Success) return null;
        string sku = match.Groups[2].Value;
        if (match.Groups[1].Success && !sku.AsSpan(3).StartsWith(match.Groups[1].Value, StringComparison.Ordinal))
            return null;
        bool approved = (model, sku) switch
        {
            (0x5E, "I5-6600K" or "I7-6700" or "I7-6700K") => true,
            (0x9E, "I5-7600K" or "I7-7700" or "I7-7700K" or "I5-8600K" or "I7-8700" or "I7-8700K" or
                "I5-9600K" or "I7-9700K" or "I9-9900K") => true,
            (0xA5, "I5-10400" or "I5-10400F" or "I5-10600K" or "I7-10700K" or "I9-10900K") => true,
            (0xA7, "I5-11400" or "I5-11400F" or "I5-11600K" or "I7-11700K" or "I9-11900K") => true,
            (0x97, "I5-12400" or "I5-12400F" or "I5-12600K" or "I5-12600KF" or "I7-12700" or "I7-12700K" or
                "I7-12700KF" or "I9-12900K" or "I9-12900KF") => true,
            (0xB7 or 0xBF, "I5-13400" or "I5-13400F" or "I5-14400" or "I5-14400F") => true,
            (0xB7, "I5-13600K" or "I5-13600KF" or "I7-13700K" or "I7-13700KF" or "I9-13900K" or
                "I9-13900KF" or "I5-14600K" or "I5-14600KF" or "I7-14700K" or "I7-14700KF" or
                "I9-14900K" or "I9-14900KF") => true,
            _ => false
        };
        // On hybrid generations never treat a scheduler-selected P/E core as representative.
        return approved ? new(Intel: true, CoreDts: model is not (0x97 or 0xB7 or 0xBF) && (features & 1) != 0) : null;
    }
}
