using System.Collections.Immutable;

namespace UniHub.Adapter.BoardRgbVendors;

public sealed class AsusAuraUsbDriver : Driver<AuraInfo>
{
    internal AsusAuraUsbDriver(Reports reports, WritePolicy<AuraInfo>? policy = null)
        : base(reports, policy) { }

    private protected override AuraInfo Identify(Reports channel) =>
        AsusAuraUsbCodec.Decode(channel.Query(AsusAuraUsbCodec.FirmwareQuery()),
            channel.Query(AsusAuraUsbCodec.ConfigQuery()));

    private protected override Light Normalize(Light light) => AsusAuraUsbCodec.Normalize(light);

    private protected override IEnumerable<byte[]> Encode(AuraInfo info, ImmutableSortedDictionary<byte, Light> changes) =>
        changes.SelectMany(pair => AsusAuraUsbCodec.Effect(info, pair.Key, pair.Value));
}
