using System.Net.NetworkInformation;
using UniHub.Shared;

namespace UniHub.Adapter.WindowsPlatform;

public sealed record PowerScheme(Guid Id, string Name, Plan? Mode, string Guidance)
{
    public bool? UsbSelectiveSuspend { get; init; }
}
public sealed record Link(string Name, string Description, NetworkInterfaceType Type,
    OperationalStatus Status, long Mbps, int? RatedMbps, string? Warning);
public sealed record PlatformState(PowerScheme Power, Link[] Links);

public static class Codec
{
    public static PowerScheme Scheme(Guid id, string name, string? cpu = null)
    {
        Plan? mode = id.ToString() switch
        {
            "381b4222-f694-41f0-9685-ff5bb260df2e" => Plan.Balanced,
            "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c" => Plan.Performance,
            "a1841308-3541-4fab-bc81-f71556f20b4a" => Plan.Saver,
            _ => null
        };
        var model = System.Text.RegularExpressions.Regex.Match(cpu ?? "",
            @"\bAMD Ryzen 9 (9950X3D|9900X3D|7950X3D|7900X3D)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return new(id, name, mode, !model.Success ? "" : mode == Plan.Balanced
            ? $"{model.Groups[1].Value} 双 CCD 已使用推荐的「平衡」计划。"
            : $"{model.Groups[1].Value} 双 CCD 调度建议使用「平衡」计划，当前计划保持不变。");
    }

    // Negotiated speed is not the NIC's rated speed. Only warn for identifiable Ethernet models.
    public static Link Describe(string name, string description, NetworkInterfaceType type,
        OperationalStatus status, long bitsPerSecond)
    {
        long mbps = status == OperationalStatus.Up && bitsPerSecond > 0 ? bitsPerSecond / 1_000_000 : 0;
        int? rated = null;
        if (type is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet)
        {
            string model = description.Replace(" ", "").ToUpperInvariant();
            if (model.Contains("10G")) rated = 10000;
            else if (model.Contains("2.5G")) rated = 2500;
            else if (model.Contains("5G")) rated = 5000;
            else if (model.Contains("1GBE") || model.Contains("GIGABIT")) rated = 1000;
        }

        string? warning = mbps > 0 && mbps < rated ? $"链路降速：{mbps} Mbps（标称 {rated} Mbps）" : null;
        return new(name, description, type, status, mbps, rated, warning);
    }

    public static PlatformNetwork Network(Link[] links)
    {
        int Speed(int rated) => (int)links.Where(l => l.RatedMbps == rated).Select(l => l.Mbps).DefaultIfEmpty().Max();
        return new(Speed(10000), Speed(5000),
            links.Any(l => l.Type == NetworkInterfaceType.Wireless80211 && l.Status == OperationalStatus.Up),
            links.Any(l => l.Description.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase)
                && l.Status == OperationalStatus.Up), string.Empty)
        {
            Links = [.. links.Where(l => l.RatedMbps is 10000 or 5000).OrderByDescending(l => l.RatedMbps)
                .Select(l => new Metric($"link.{l.RatedMbps}", l.Description, l.Mbps, "Mbps", 0,
                    l.Mbps == 0 ? l.Status.ToString() : l.Warning))]
        };
    }

    public static byte[] MagicPacket(ReadOnlySpan<byte> mac)
    {
        if (mac.Length != 6 || (mac[0] & 1) != 0 || !mac.ContainsAnyExcept((byte)0))
            throw new ArgumentException("Expected a six-byte unicast MAC address.", nameof(mac));

        byte[] packet = new byte[102];
        packet.AsSpan(0, 6).Fill(0xff);
        for (int offset = 6; offset < packet.Length; offset += 6)
            mac.CopyTo(packet.AsSpan(offset, 6));
        return packet;
    }
}
