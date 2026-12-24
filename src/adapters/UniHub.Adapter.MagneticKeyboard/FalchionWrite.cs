using System.Buffers.Binary;

namespace UniHub.Adapter.MagneticKeyboard;

internal enum FalchionControl { Brightness, Color, Actuation, RapidSensitivity, FnMode, OfflinePolling }

// Gear Link m705. Only the controls selected by the live session may reach the device.
// Verification always needs an independent GET, even when the keyboard echoes the SET.
internal sealed class FalchionWrite
{
    public FalchionQuery Query { get; }
    public byte[] Request { get; }
    private readonly int? slot;

    private FalchionWrite(FalchionQuery query, byte command, ReadOnlySpan<byte> payload, int? slot = null)
    {
        Query = query;
        this.slot = slot;
        Request = new byte[65];
        Request[1] = 0x51;
        Request[2] = command;
        payload.CopyTo(Request.AsSpan(5));
    }

    public bool Verified(byte[]? ack, byte[]? reply)
    {
        if (ack == null || !ack.AsSpan().SequenceEqual(Request)) return false;
        try
        {
            var read = FalchionCodec.Validate(Query, reply);
            return Matches(read);
        }
        catch (InvalidDataException) { return false; }
    }

    // Called on a validated GET. 51/5A sends one shared value after the flags,
    // whereas 25/22 returns both values before the flags, with mode in bytes 3–4.
    public bool Matches(byte[] read)
    {
        if (slot != null) return FalchionCodec.Profile(read).Current == slot;
        if (Query != FalchionQuery.RapidSettings) return read.AsSpan(5).SequenceEqual(Request.AsSpan(5));
        return !read.AsSpan(3, 5).ContainsAnyExcept((byte)0) &&
            read.AsSpan(8, 2).SequenceEqual(Request.AsSpan(10, 2)) &&
            read.AsSpan(10, 2).SequenceEqual(Request.AsSpan(10, 2)) &&
            !read.AsSpan(12).ContainsAnyExcept((byte)0);
    }

    public static FalchionWrite RapidSensitivity(decimal mm) =>
        new(FalchionQuery.RapidSettings, 0x5A, [0, 0, 0, 0, 0, (byte)Hundredths(mm, .01m, 2.50m), 0]);

    public static FalchionWrite Setting(FalchionQuery query, int target) => (query, target) switch
    {
        (FalchionQuery.FnMode, 0 or 1) => new(query, 0x62, [(byte)target]),
        (FalchionQuery.PollingIndex, 1000 or 8000) => new(query, 0x31, [(byte)(target == 8000 ? 3 : 0)]),
        _ => throw new ArgumentOutOfRangeException(nameof(target))
    };

    internal static ushort Hundredths(decimal mm, decimal min, decimal max)
    {
        if (mm < min || mm > max || mm % .01m != 0) throw new ArgumentOutOfRangeException(nameof(mm));
        return (ushort)(mm * 100);
    }

    public static FalchionWrite Actuation(decimal mm)
    {
        Span<byte> value = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(value, Hundredths(mm, .10m, 3.50m));
        return new(FalchionQuery.Actuation, 0x50, value);
    }

    public static FalchionWrite DeadZone(decimal top, decimal bottom) =>
        new(FalchionQuery.DeadZone, 0x58, [(byte)Hundredths(bottom, 0, .50m), (byte)Hundredths(top, 0, .50m)]);

    public static FalchionWrite RapidTrigger(bool enabled) =>
        new(FalchionQuery.RapidTrigger, 0x5C, [(byte)(enabled ? 1 : 0)]);

    // Project rules only permit disabling SOCD. No key pairs or automatic profile switches.
    public static FalchionWrite DisableSpeedTap() => new(FalchionQuery.SpeedTap, 0x57, [0]);

    // Historical RIGStats replay fixture only. Gear Link sends 06 for slot six.
    public static FalchionWrite Profile(int slot) => slot is >= 1 and <= 6
        ? new(FalchionQuery.Profile, 0, [(byte)(slot % 6)], slot)
        : throw new ArgumentOutOfRangeException(nameof(slot));

    public static FalchionWrite Static(FalchionStatic value)
    {
        if (value is not { Analog: false, Speed: 30, Brightness: >= 0 and <= 100, Color: <= 0xFFFFFF })
            throw new ArgumentOutOfRangeException(nameof(value));
        return new(FalchionQuery.StaticEffect, 0x2C,
            [30, (byte)value.Brightness, 0, 255, 255, (byte)(value.Color >> 16), (byte)(value.Color >> 8), (byte)value.Color]);
    }
}
