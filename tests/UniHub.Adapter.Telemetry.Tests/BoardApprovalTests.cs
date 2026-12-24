using UniHub.Adapter.PlatformSensors;

namespace UniHub.Adapter.Telemetry.Tests;

public class BoardApprovalTests
{
    private const string Msi = "Micro-Star International Co., Ltd.";
    private const string Godlike = "MEG X870E GODLIKE (MS-7E48)";
    private const string Gigabyte = "Gigabyte Technology Co., Ltd.";
    private const string Aorus = "X570 AORUS MASTER";
    private static readonly Sample Running = new(Elevated: true, PawnIoRunning: true,
        Sensors: [new("Tctl", "Temperature", 43, "amdcpu"), new("System", "Temperature", 35, "board")]);

    // Count the high-level IOCTLs too: e.g. ReadWord selects an index even
    // when the calling reader has not sent an explicit configuration key.
    private sealed class Ports : ILpcIo
    {
        internal readonly string Suffix = ".UniHub.Tests." + Guid.NewGuid();
        internal int Opens, Reads, Writes, Slots;
        internal readonly List<byte> Output = [];
        internal ILpcIo Open() { Opens++; return this; }
        public void SelectSlot(int slot) => Slots++;
        public void FindBars() => Writes++;
        public void SelectMonitor() => Writes++;
        public byte ReadByte(byte register) { Reads++; return 0; }
        public ushort ReadWord(byte register) { Reads++; return 0xFFFF; }
        public byte ReadPort(ushort port) { Reads++; return 0; }
        public void WritePort(ushort port, byte value) { Writes++; Output.Add(value); }
        public void Dispose() { }

        internal void AssertUnused()
        {
            Assert.Equal(0, Reads);
            Assert.Equal(0, Writes);
            Assert.Equal(0, Slots);
            Assert.Equal(0, Opens);
        }
    }

    private static void Denied(BoardIdentity board, BoardDenial expected)
    {
        var ports = new Ports();
        var policy = BoardApprovalPolicy.Evaluate(board);
        Assert.Equal(SuperIoPath.Unapproved, policy.Path);
        Assert.Equal(expected, policy.Reason);
        Assert.Null(policy.Source);
        var result = Probe.ReadBoard(Running, board, ports.Open, ports.Suffix, out var diagnostic);
        Assert.Equal($"SuperIoUnapproved.{expected}", diagnostic);
        Assert.Same(Running.Sensors, result.Sensors);
        var telemetry = Assert.IsType<UniHub.Shared.Telemetry>(Codec.Decode(result).Value);
        Assert.Contains(telemetry.Metrics, m => m.Key == "tctl" && m.Value == 43);
        Assert.Contains(telemetry.Metrics, m => m.Key == "board.system" && m.Value == 35);
        Assert.Throws<IOException>(() => new Nct679xPawnIoReader(policy, ports.Open, ports.Suffix).Read());
        Assert.Throws<IOException>(() => new IteSuperIoPawnIoReader(policy, ports.Open, ports.Suffix).Read());
        ports.AssertUnused();
    }

    [Theory]
    [InlineData("Other", Godlike)]
    [InlineData("Other", "MS-7E48")]
    [InlineData("MSI", "MEG X870E GODLIKE MAX")]
    [InlineData(Msi, "MEG X870E GODLIKE (MS-7E49)")]
    [InlineData("ASRock", "B650M-CW")]
    [InlineData("ASRock", Aorus)]
    [InlineData(Gigabyte, "X570 AORUS MASTER REV 2")]
    [InlineData("Gigabyte Technology Co., Ltd. OEM", Aorus)]
    [InlineData("Unknown", "Unknown")]
    public void NoBrandPrefixOrSystemModelFallback(string vendor, string product) =>
        Denied(new(vendor, product, SystemModel: Godlike), BoardDenial.UnknownBoard);

    [Theory]
    [InlineData(null, null)]
    [InlineData(null, Godlike)]
    [InlineData(" ", "MS-7E48")]
    [InlineData(Msi, null)]
    [InlineData("ASRock", " ")]
    [InlineData(Gigabyte, "")]
    public void MissingIdentityCannotProbe(string? vendor, string? product) =>
        Denied(new(vendor, product, SystemModel: Aorus), BoardDenial.MissingBoardIdentity);

    [Theory]
    [InlineData("VMware, Inc.")]
    [InlineData("Hyper-V UEFI")]
    [InlineData("Virtual Machine")]
    [InlineData("QEMU")]
    [InlineData("virtualbox")]
    [InlineData("Parallels Software International Inc.")]
    [InlineData("KVM")]
    [InlineData("Xen")]
    public void VirtualMachineOverridesExactDesktop(string marker)
    {
        Denied(new(Msi, Godlike, SystemModel: marker), BoardDenial.VirtualMachine);
        Denied(new("ASRock", "B650M-C", SystemManufacturer: marker), BoardDenial.VirtualMachine);
        Denied(new(Gigabyte, Aorus, SystemFamily: marker), BoardDenial.VirtualMachine);
    }

    [Theory]
    [InlineData("Laptop")]
    [InlineData("Pro NOTEBOOK")]
    [InlineData("portable PC")]
    [InlineData("Mobile Workstation")]
    [InlineData("Tablet")]
    [InlineData("Convertible")]
    public void MobileMarkerOverridesDesktop(string marker) =>
        Denied(new(Gigabyte, Aorus, SystemModel: marker), BoardDenial.MobileOrLaptop);

    [Theory]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(14)]
    [InlineData(30)]
    [InlineData(31)]
    [InlineData(32)]
    public void EveryEnclosureAndEveryArrayElementIsChecked(int chassis)
    {
        var identity = Probe.BoardInfo([Msi, Godlike, null], [[Msi, "Desktop", null, "1", "0"]],
            [["3"], [Probe.WmiValue(new ushort[] { 7, (ushort)chassis })]]);
        Denied(identity, BoardDenial.MobileOrLaptop);
    }

    [Theory]
    [InlineData("2")]
    [InlineData("8")]
    public void MobileSystemTypeOverridesDesktop(string type) =>
        Denied(new("ASRock", "B650M-C", PcSystemType: type), BoardDenial.MobileOrLaptop);

    [Theory]
    [InlineData("4", null, null, null)]
    [InlineData("5", null, null, null)]
    [InlineData("7", null, null, null)]
    [InlineData("1", "2", null, null)]
    [InlineData("1", "3", null, null)]
    [InlineData("1", "4", null, null)]
    [InlineData("1", "5", null, null)]
    [InlineData(null, null, "3,23", null)]
    [InlineData(null, null, "28", null)]
    [InlineData(null, null, null, "Enterprise Server")]
    public void ServerOverridesDesktop(string? type, string? role, string? chassis, string? model) =>
        Denied(new(Msi, Godlike, SystemModel: model, PcSystemType: type, DomainRole: role, ChassisTypes: chassis),
            BoardDenial.Server);

    [Fact]
    public void UnavailableOrAmbiguousSystemCannotAuthorizeBoard()
    {
        Denied(Probe.BoardInfo([Msi, Godlike, null], [], []), BoardDenial.MissingBoardIdentity);
        Denied(Probe.BoardInfo([Msi, Godlike, null], [new string?[5]], []), BoardDenial.MissingBoardIdentity);
        string?[] desktop = [Msi, Godlike, null, "1", "1"];
        Denied(Probe.BoardInfo([Msi, Godlike, null], [desktop, desktop], []), BoardDenial.MissingBoardIdentity);
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "PawnIoNotInstalled")]
    [InlineData(false, "PawnIoNotRunning")]
    public void NoReadingsReportsActualDenialWithoutDriverAdvice(bool running, string? error)
    {
        var ports = new Ports();
        var sample = new Sample(Board: "OEM", Elevated: true, PawnIoRunning: running, Error: error,
            BiosDate: new DateOnly(2026, 1, 1));
        var result = Probe.ReadBoard(sample, new("MSI", "OEM"), ports.Open, ports.Suffix, out var diagnostic);
        Assert.Equal("SuperIoUnapproved.UnknownBoard", diagnostic);
        Assert.Equal(diagnostic, result.Status);
        var telemetry = Assert.IsType<UniHub.Shared.Telemetry>(Codec.Decode(result).Value);
        Assert.Contains(result.Status, telemetry.Source);
        Assert.DoesNotContain("PawnIO", telemetry.Source);
        Assert.Equal("bios", Assert.Single(telemetry.Metrics).Key);
        ports.AssertUnused();
    }

    [Theory]
    [InlineData(Msi, Godlike, "Nct6687")]
    [InlineData("MSI", "MS-7E48", "Nct6687")]
    [InlineData(Msi, "MEG X870E GODLIKE", "Nct6687")]
    [InlineData(" asrock ", "b650m-c ", "Nct679x")]
    [InlineData(Gigabyte, Aorus, "Ite")]
    [InlineData("Gigabyte", Aorus, "Ite")]
    public void MissingChipStopsAfterTheApprovedProtocol(string manufacturer, string product, string path)
    {
        var board = new BoardIdentity(manufacturer, product, PcSystemType: "1", DomainRole: "0", ChassisTypes: "7");
        var approval = BoardApprovalPolicy.Evaluate(board);
        Assert.Equal(path, approval.Path.ToString());
        Assert.False(string.IsNullOrWhiteSpace(approval.Source));
        Assert.Null(approval.Reason);
        var ports = new Ports();
        var result = Probe.ReadBoard(Running, board, ports.Open, ports.Suffix, out var diagnostic);
        Assert.Null(diagnostic);
        Assert.Same(Running.Sensors, result.Sensors);
        Assert.Equal(path == "Nct6687" ? "Nct6687ReadUnavailable" : null, result.Error);
        Assert.Equal(1, ports.Opens);
        Assert.Equal(2, ports.Slots);
        Assert.Equal(path == "Ite" ? 4 : 2, ports.Reads);
        if (path == "Ite")
            Assert.Equal([0x87, 1, 0x55, 0x55, 2, 2, 0x87, 1, 0x55, 0xAA, 2, 2], ports.Output);
        else
            Assert.Equal([0x87, 0x87, 0xAA, 0x87, 0x87, 0xAA], ports.Output);
    }

    [Theory]
    [InlineData(Msi, Godlike)]
    [InlineData("ASRock", "B650M-C")]
    [InlineData(Gigabyte, Aorus)]
    public void OpenFailureStopsWithoutTryingAnotherReader(string manufacturer, string product)
    {
        int attempts = 0;
        ILpcIo Fail() { attempts++; throw new IOException(); }
        var result = Probe.ReadBoard(Running, new(manufacturer, product), Fail, new Ports().Suffix, out _);
        Assert.Equal(1, attempts);
        Assert.Same(Running.Sensors, result.Sensors);
    }

    [Fact]
    public void ApprovalCannotBeReusedForTheOtherFamily()
    {
        var ports = new Ports();
        var ite = BoardApprovalPolicy.Evaluate(new(Gigabyte, Aorus));
        var nuvoton = BoardApprovalPolicy.Evaluate(new("ASRock", null, Model: "B650M-C"));
        Assert.Equal(SuperIoPath.Nct679x, nuvoton.Path);
        Assert.Throws<IOException>(() => new Nct679xPawnIoReader(ite, ports.Open, ports.Suffix).Read());
        Assert.Throws<IOException>(() => new IteSuperIoPawnIoReader(nuvoton, ports.Open, ports.Suffix).Read());
        ports.AssertUnused();
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ApprovalNeverReplacesDriverAndElevationChecks(bool elevated, bool running)
    {
        var ports = new Ports();
        var sample = new Sample(Elevated: elevated, PawnIoRunning: running);
        Assert.Same(sample, Probe.ReadBoard(sample, new(Msi, Godlike), ports.Open, ports.Suffix, out _));
        ports.AssertUnused();
    }
}

public partial class Nct6687PawnIoTests
{
    [Theory]
    [InlineData("Micro-Star International Co., Ltd.", "MEG X870E GODLIKE (MS-7E48)")]
    [InlineData("MSI", "MS-7E48")]
    [InlineData("MSI", "MEG X870E GODLIKE")]
    public void ApprovedDedicatedBoardUsesExistingEcPage(string vendor, string product)
    {
        var ports = new Ports();
        var sample = new Sample(Manufacturer: vendor, Board: product, Elevated: true, PawnIoRunning: true);
        var result = Probe.ReadBoard(sample, new(vendor, product), () => ports, ports.Suffix, out _);
        Assert.Null(result.Error);
        Assert.Contains(result.Sensors!, s => s is { Name: "NCT6687", Kind: "ChipId", Value: 0xD592 });
        Assert.Equal(Enumerable.Range(0x100, 96), ports.Reads);
        Assert.Empty(ports.Writes);
        Assert.Equal(1, ports.Closes);
    }
}
