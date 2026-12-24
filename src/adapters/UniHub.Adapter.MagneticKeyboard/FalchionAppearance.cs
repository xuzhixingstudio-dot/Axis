namespace UniHub.Adapter.MagneticKeyboard;

// 12/19 getKeyboardSkuId, a read-only GET. Color ID table of Gear Link m705 v1.00.25 (see Protocol.md).
// 12/12 is not a colour: its two bytes are the key layout and the sales region.
internal static class FalchionAppearance
{
    internal static byte[] Get()
    {
        var report = new byte[65];
        report[1] = 0x12;
        report[2] = 0x19;
        return report;
    }

    internal static int? Decode(byte[]? reply) =>
        reply is { Length: 65 } && reply.AsSpan(0, 5).SequenceEqual(Get().AsSpan(0, 5)) ? reply[5] : null;

    // 00 is officially black, but also what a firmware that never fills the field returns.
    // Leave it to the pack or the user until a black unit confirms it. F0 only means a special edition.
    internal static string? Colorway(int? id) => id switch
    {
        1 => "white", 2 => "pink", 3 => "red", 4 => "blue", _ => null
    };
}
