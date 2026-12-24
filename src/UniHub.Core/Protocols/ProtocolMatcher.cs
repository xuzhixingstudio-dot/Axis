using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.Core.Protocols;

public enum MatchKind { Unknown, Family, Exact }
public enum PackSource { BuiltIn, User }

// ReportLength is the length of a single enumerated collection, including the Windows ID byte.
public sealed record HardwareFingerprint(
    ushort? Vid = null, ushort? Pid = null, byte? Interface = null, ushort? UsagePage = null,
    ushort? Usage = null, ushort? ReportLength = null, string? DisplayEdid = null,
    ushort? ChipId = null, bool Nvml = false, byte? ReportId = null)
{
    public ushort? InputLength { get; init; }
    public ushort? OutputLength { get; init; }
    public ushort? FeatureLength { get; init; }
}

public sealed record DeviceRule(
    string ProtocolFamily, string? Model, ushort? Vid, ushort? Pid, byte? Interface,
    ushort? UsagePage, ushort? Usage, ushort? ReportLength, byte? ReportId,
    string? DisplayEdid, ushort? ChipId, ushort ChipMask, string Permission,
    ImmutableArray<CapabilityId> Capabilities, ImmutableArray<string> DeclarativeControls,
    ImmutableArray<byte> VcpCodes)
{
    public ColorwaySet? Colorways { get; init; }
    internal bool Exact => Pid.HasValue || DisplayEdid != null || (ChipId.HasValue && ChipMask == ushort.MaxValue);

    internal int Specificity
    {
        get
        {
            ReadOnlySpan<bool> fields = [Vid.HasValue, Pid.HasValue, Interface.HasValue, UsagePage.HasValue,
                Usage.HasValue, ReportLength.HasValue, ReportId.HasValue, DisplayEdid != null, ChipId.HasValue];
            return fields.Count(true);
        }
    }

    internal bool Matches(HardwareFingerprint device)
    {
        if (ProtocolFamily == "mccs")
            return device.DisplayEdid is { } id && DevicePackParser.ValidEdid(id) &&
                (DisplayEdid == null || DisplayEdid.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (ProtocolFamily == "pawnio")
            return device.ChipId is ushort chip && (chip & ChipMask) == ChipId;
        if ((ProtocolFamily == "nvml") != device.Nvml || device.DisplayEdid != null || device.ChipId != null)
            return false;

        return device.Vid.HasValue && device.Pid.HasValue &&
            (Vid == null || Vid == device.Vid) && (Pid == null || Pid == device.Pid) &&
            (Interface == null || Interface == device.Interface) &&
            (UsagePage == null || UsagePage == device.UsagePage) && (Usage == null || Usage == device.Usage) &&
            (ReportLength == null || ReportLength == device.ReportLength ||
             ReportLength == device.InputLength || ReportLength == device.OutputLength || ReportLength == device.FeatureLength) &&
            (ReportId == null || device.ReportId == null || ReportId == device.ReportId);
    }
}

public sealed record DevicePack(string Id, PackSource Source, string License, bool VerifiedOnHardware,
    ImmutableArray<string> ForbiddenOpcodes, ImmutableArray<DeviceRule> Rules);

public sealed record ProtocolMatch(MatchKind Kind, DevicePack? Pack, DeviceRule? Rule)
{
    // A declared ceiling only. Never an authorization to send a command.
    public bool ControlledWriteCandidate => Kind == MatchKind.Exact &&
        Pack is { Source: PackSource.BuiltIn, VerifiedOnHardware: true } &&
        Rule?.Permission == "controlled-write";
}

public sealed class ProtocolMatcher(PackLoadReport report)
{
    private static readonly ProtocolMatch Unknown = new(MatchKind.Unknown, null, null);
    private readonly (DevicePack Pack, DeviceRule Rule)[] rules = report.Packs
        .SelectMany(pack => pack.Rules.Select(rule => (Pack: pack, Rule: rule)))
        .OrderByDescending(x => x.Rule.Exact)
        .ThenByDescending(x => x.Rule.Specificity)
        .ThenByDescending(x => x.Pack.Source)
        .ThenBy(x => x.Pack.Id, StringComparer.Ordinal).ToArray();

    internal static bool Blocked(ushort? vid, ushort? pid) => (vid, pid) is
        (0x0451, 0xACE1) or (0x3679, 0x0001) or (0x18D1, 0xD002);

    public ProtocolMatch Match(HardwareFingerprint device)
    {
        if (Blocked(device.Vid, device.Pid)) return Unknown;
        foreach (var (pack, rule) in rules)
            if (rule.Matches(device))
                return new(rule.Exact ? MatchKind.Exact : MatchKind.Family, pack, rule);
        return Unknown;
    }

    // A user pack may refine recognition without repeating the finishes, so skip rules that declare none.
    public ColorwaySet? Colorways(HardwareFingerprint device) => Blocked(device.Vid, device.Pid) ? null :
        rules.Select(x => x.Rule).FirstOrDefault(rule => rule.Colorways != null && rule.Matches(device))?.Colorways;
}
