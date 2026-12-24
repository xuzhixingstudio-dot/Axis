namespace UniHub.Adapter.PlatformSensors;

internal enum SuperIoPath { Unapproved, Nct6687, Nct679x, Ite }
internal enum BoardDenial { UnknownBoard, MobileOrLaptop, Server, VirtualMachine, MissingBoardIdentity }

// Only the baseboard can grant access. System and enclosure information can only veto it.
internal readonly record struct BoardIdentity(
    string? Manufacturer, string? Product, string? Model = null,
    string? SystemManufacturer = null, string? SystemModel = null, string? SystemFamily = null,
    string? PcSystemType = null, string? DomainRole = null, string? ChassisTypes = null, bool VirtualGuest = false);

internal sealed class BoardApprovalPolicy
{
    internal SuperIoPath Path { get; }
    internal BoardDenial? Reason { get; }
    internal string? Source { get; }

    private BoardApprovalPolicy(BoardDenial reason) => (Path, Reason) = (SuperIoPath.Unapproved, reason);
    private BoardApprovalPolicy(SuperIoPath path, string source) => (Path, Source) = (path, source);

    // Exact SMBIOS identities only. The LHM entries authorize family identification
    // for read-only sampling, not fan control, VIN calibration or a claim of local testing.
    private const string Lhm = "https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/" +
        "3d331e3370efb858411f19511373eff65a218701/LibreHardwareMonitorLib/Hardware/Motherboard/SuperIOHardware.cs";
    private sealed record Desktop(string[] Manufacturers, string[] Products, SuperIoPath Path, string Source);
    private static readonly Desktop[] Approved =
    [
        new(["Micro-Star International Co., Ltd.", "MSI"],
            ["MEG X870E GODLIKE (MS-7E48)", "MEG X870E GODLIKE", "MS-7E48"],
            SuperIoPath.Nct6687, "PawnIO-audit.md / NCT6687-R"),
        new(["ASRock"], ["B650M-C"], SuperIoPath.Nct679x, Lhm + "#L3923"), // NCT6799D
        new(["Gigabyte Technology Co., Ltd.", "Gigabyte"], ["X570 AORUS MASTER"],
            SuperIoPath.Ite, Lhm + "#L2121") // IT8688E
    ];

    internal static BoardApprovalPolicy Evaluate(BoardIdentity board)
    {
        string?[] fields = [board.Manufacturer, board.Product, board.Model, board.SystemManufacturer,
            board.SystemModel, board.SystemFamily, board.ChassisTypes];
        bool Has(params ReadOnlySpan<string> markers)
        {
            foreach (var value in fields)
                if (value != null)
                    foreach (var marker in markers)
                        if (value.Contains(marker, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // Win32_SystemEnclosure.ChassisTypes is a uint16 array, not a scalar.
        var chassis = board.ChassisTypes?.Split(',', StringSplitOptions.TrimEntries) ?? [];
        if (board.VirtualGuest || Has("VMware", "Hyper-V", "HyperV", "Virtual Machine", "VirtualBox", "QEMU", "Parallels",
                "KVM", "Xen", "HVM domU", "Virtual Platform", "Bochs"))
            return new(BoardDenial.VirtualMachine);
        if (board.PcSystemType is "2" or "8" ||
            chassis.Any(c => c is "8" or "9" or "10" or "11" or "12" or "14" or "30" or "31" or "32") ||
            Has("Laptop", "Mobile", "Notebook", "Portable", "Tablet", "Convertible", "Detachable", "Handheld"))
            return new(BoardDenial.MobileOrLaptop);
        if (board.PcSystemType is "4" or "5" or "7" || board.DomainRole is "2" or "3" or "4" or "5" ||
            chassis.Any(c => c is "23" or "25" or "26" or "27" or "28" or "29") ||
            Has("Server", "Rack Mount", "Rackmount", "Blade"))
            return new(BoardDenial.Server);

        var vendor = board.Manufacturer?.Trim();
        var product = (string.IsNullOrWhiteSpace(board.Product) ? board.Model : board.Product)?.Trim();
        if (string.IsNullOrEmpty(vendor) || string.IsNullOrEmpty(product))
            return new(BoardDenial.MissingBoardIdentity);

        foreach (var entry in Approved)
            if (entry.Manufacturers.Contains(vendor, StringComparer.OrdinalIgnoreCase) &&
                entry.Products.Contains(product, StringComparer.OrdinalIgnoreCase))
                return new(entry.Path, entry.Source);
        return new(BoardDenial.UnknownBoard);
    }
}
