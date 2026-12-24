using System.Security.Cryptography;
using System.Text;
using UniHub.Shared;

namespace UniHub.Adapter.LogitechHidpp;

// Only the built-in table can qualify a mouse. Never match a friendly name,
// community rule, receiver product ID alone, or the HID++ protocol version.
public sealed record ExperimentalIdentity(string UnitHash, string Firmware, bool HostMode)
{
    public ExperimentalDeviceFingerprint Fingerprint(ushort product, byte slot, string parent, string appVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(parent);
        ArgumentException.ThrowIfNullOrWhiteSpace(appVersion);
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{parent}/{slot:X2}/{UnitHash}")));
        return new(0x046D, product, hash, Firmware, appVersion);
    }

    internal static async Task<ExperimentalIdentity?> ReadAsync(Request request, ushort product, Snapshot state)
    {
        if (state.Category != DeviceCategory.Pointer || state.Sensors.Length != 1 ||
            product != 0xC08B && Probe.Classify(product) != Link.Lightspeed) return null;

        byte info = await Probe.FindAsync(request, 0x0003);
        if (info == 0 || state.Features.ContainsValue(info)) return null;
        var ids = await request(info, 0, []);
        if (ids.Length != 16 || ids[0] is 0 or > 8 ||
            ids.AsSpan(1, 4).IndexOfAnyExcept((byte)0) < 0 ||
            ids.AsSpan(1, 4).IndexOfAnyExcept(byte.MaxValue) < 0) return null;
        bool reviewed = (ids[6], Convert.ToHexString(ids, 7, 6)) switch
        {
            (8, "C08B00000000") => product == 0xC08B && state.DeviceIndex == 0xFF, // G502 HERO
            (4, "407400000000") => Probe.Classify(product) == Link.Lightspeed &&
                state.DeviceIndex is >= 1 and <= 6, // G305
            _ => false
        };
        if (!reviewed) return null;
        string? firmware = null;
        for (byte i = 0; i < ids[0]; i++)
        {
            var entity = await request(info, 1, [i]);
            if (entity.Length != 16) return null;
            if ((entity[0] & 15) != 0) continue; // application firmware only
            if (firmware != null || entity.AsSpan(4, 4).IndexOfAnyExcept((byte)0) < 0 ||
                entity.AsSpan(4, 4).IndexOfAnyExcept(byte.MaxValue) < 0) return null;
            firmware = Convert.ToHexString(entity, 1, 7);
        }
        if (firmware == null) return null;
        byte profiles = await Probe.FindAsync(request, 0x8100);
        if (profiles == 0 || profiles == info || state.Features.ContainsValue(profiles)) return null;
        bool hostMode = (await request(profiles, 2, []))[0] == 2; // GET only. Never change profile mode.
        return new(Convert.ToHexString(SHA256.HashData(ids.AsSpan(1, 12))), firmware, hostMode);
    }
}
