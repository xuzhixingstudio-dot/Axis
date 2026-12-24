using System.Collections.Immutable;
using System.Text;
using UniHub.Shared;

namespace UniHub.Adapter.LogitechHidpp;

public enum Link { Usb, Lightspeed, Bolt, Unifying }
public enum Presence { Awake, SleepingOrUnreachable, Empty, Unsupported, Timeout, Failed }

public sealed record Snapshot(byte DeviceIndex, Presence Presence)
{
    public ExperimentalIdentity? Identity { get; init; }
    public DeviceCategory? Category { get; init; }
    public Version? Protocol { get; init; }
    public string? Model { get; init; }
    public ImmutableDictionary<ushort, byte> Features { get; init; } = ImmutableDictionary<ushort, byte>.Empty;
    public Power? Power { get; init; }
    public ImmutableArray<Sensor> Sensors { get; init; } = [];
    public PollingRate? Polling { get; init; }
    public Access DpiAccess { get; init; }
    public Access RateAccess { get; init; }
    public Error? Error { get; init; }
    public string? Warning { get; init; }
    internal ImmutableArray<CapabilityId> Unavailable { get; init; } = [];
    internal ushort RateFeature => Features.ContainsKey(Codec.ExtendedRate) ? Codec.ExtendedRate : Codec.Rate;
}

public static class Probe
{
    public static bool Matches(ushort vendor, ushort product, ushort usagePage, int input, int output) =>
        vendor == 0x046D && product != 0 && usagePage == 0xFF00 && input is 7 or 20 && input == output;

    public static Link Classify(ushort product) => product switch
    {
        0xC547 or 0xC54D or 0xC539 or 0xC53F or 0xC541 or 0xC545 => Link.Lightspeed,
        0xC548 => Link.Bolt,
        0xC52B or 0xC532 => Link.Unifying,
        _ => Link.Usb
    };

    public static ImmutableArray<byte> Indices(Link link) => link switch
    {
        Link.Usb => [0xFF],
        Link.Lightspeed or Link.Bolt or Link.Unifying => [1, 2, 3, 4, 5, 6],
        _ => throw new ArgumentOutOfRangeException(nameof(link))
    };

    // Host supplies unbuffered asynchronous streams from the same vetted USB parent.
    // Ownership transfers on entry, including failed opens. A new connection needs a new Pull.
    public static Driver OpenWindows(ushort product, FileStream? shortPipe, FileStream? longPipe,
        Func<byte, CapabilityId, bool>? authorize = null)
    {
        try { return new(Classify(product), new WindowsReports(product, shortPipe, longPipe), authorize); }
        catch
        {
            try { shortPipe?.Dispose(); }
            finally { longPipe?.Dispose(); }
            throw;
        }
    }

    internal static async Task<Snapshot> DiscoverAsync(Request request, byte slot, bool targeted = false)
    {
        byte marker = (byte)Random.Shared.Next(1, 256);
        byte[] version = await request(0, 1, [0, 0, marker]);
        if (version[0] < 2) return new(slot, Presence.Unsupported);
        var features = ImmutableDictionary.CreateBuilder<ushort, byte>();
        features.Add(Codec.Root, 0);
        byte set = targeted ? (byte)0 : await FindAsync(request, Codec.FeatureSet);
        if (set == 0)
        {
            // Older implementations may answer root lookups without exposing FeatureSet.
            foreach (ushort id in new ushort[] { Codec.Name, Codec.Status, Codec.Voltage, Codec.Unified,
                         Codec.Dpi, Codec.Rate, Codec.ExtendedRate })
            {
                byte index = await FindAsync(request, id);
                if (index == 0) continue;
                if (features.ContainsValue(index)) throw new InvalidDataException("Duplicate feature index.");
                features.Add(id, index);
            }
        }
        else
        {
            int count = (await request(set, 0, []))[0]; // excludes Root
            if (count >= 0x8F) throw new InvalidDataException("Feature table overlaps reserved error index.");
            for (int index = 1; index <= count; index++)
            {
                ushort id = Codec.Word(await request(set, 1, [(byte)index]));
                if (!features.TryAdd(id, (byte)index)) throw new InvalidDataException("Duplicate feature ID.");
            }
            if (!features.TryGetValue(Codec.FeatureSet, out byte enumerated) || enumerated != set)
                throw new InvalidDataException("Inconsistent FeatureSet index.");
        }
        var snapshot = new Snapshot(slot, Presence.Awake)
        {
            Protocol = new(version[0], version[1]), Features = features.ToImmutable()
        };
        if (features.TryGetValue(Codec.Name, out byte name))
        {
            var bytes = new byte[(await request(name, 0, []))[0]];
            for (int offset = 0; offset < bytes.Length;)
            {
                byte[] part = await request(name, 1, [(byte)offset]);
                int take = Math.Min(bytes.Length - offset, part.Length);
                part.AsSpan(0, take).CopyTo(bytes.AsSpan(offset));
                offset += take;
            }
            snapshot = snapshot with { Model = Encoding.UTF8.GetString(bytes).TrimEnd('\0') };
        }
        // A receiver may pair keyboards and other devices as well as mice.
        // A sensor feature confirms a pointer, otherwise consult 0005/getDeviceType.
        if (targeted)
        {
            DeviceCategory? category = features.ContainsKey(Codec.Dpi) ? DeviceCategory.Pointer : null;
            if (category == null && features.TryGetValue(Codec.Name, out var deviceName))
                category = (await request(deviceName, 2, []))[0] switch
                {
                    0 => DeviceCategory.Keyboard,
                    3 or 4 or 5 => DeviceCategory.Pointer,
                    _ => null
                };
            snapshot = snapshot with { Category = category };
        }
        return snapshot;
    }

    internal static async Task<byte> FindAsync(Request request, ushort feature)
    {
        byte index = (await request(0, 0, [(byte)(feature >> 8), (byte)feature]))[0];
        if (index is 0x8F or 0xFF) throw new InvalidDataException("Reserved feature index.");
        return index;
    }
}

internal delegate Task<byte[]> Request(byte index, byte function, byte[] data);
