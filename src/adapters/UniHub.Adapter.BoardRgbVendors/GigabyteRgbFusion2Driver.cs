using System.Collections.Immutable;

namespace UniHub.Adapter.BoardRgbVendors;

public sealed class GigabyteRgbFusion2Driver : Driver<FusionInfo>
{
    internal GigabyteRgbFusion2Driver(Reports reports, WritePolicy<FusionInfo>? policy = null)
        : base(reports, policy) { }

    private protected override FusionInfo Identify(Reports channel) =>
        GigabyteRgbFusion2Codec.Decode(channel.Query(GigabyteRgbFusion2Codec.Query()));

    private protected override Light Normalize(Light light) => GigabyteRgbFusion2Codec.Normalize(light);

    private protected override IEnumerable<byte[]> Encode(FusionInfo info, ImmutableSortedDictionary<byte, Light> changes)
    {
        byte mask = 0;
        foreach (var (zone, light) in changes)
        {
            // Standard HDR_D_LED1/2 layout only. Never modify the controller's calibration.
            var order = zone switch { 5 => info.Strip1Order, 6 => info.Strip2Order, _ => info.BoardOrder };
            if (order == "Unknown") throw new InvalidDataException("灯区校准缺失或无效，拒绝写入。");
            yield return GigabyteRgbFusion2Codec.Effect(zone, light);
            mask |= (byte)(1 << zone);
        }
        yield return GigabyteRgbFusion2Codec.Apply(mask);
    }
}
