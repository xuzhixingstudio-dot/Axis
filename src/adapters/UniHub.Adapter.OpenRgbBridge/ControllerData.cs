using System.Buffers.Binary;
using System.Text;

namespace UniHub.Adapter.OpenRgbBridge;

public sealed record Target(uint Index, string Name, bool IsMemory, int LedCount);

internal sealed record ControllerData(Target Target, string Identity, int Active, byte[] Mode, bool Custom, uint[] Colors)
{
    public bool SameState(ControllerData other) => Identity == other.Identity && Target == other.Target &&
        Active == other.Active && Mode.AsSpan().SequenceEqual(other.Mode) && Colors.AsSpan().SequenceEqual(other.Colors);
}

// SDK v3 includes brightness and uses index-based controller IDs. Reject unsupported layouts.
internal ref struct ControllerReader(ReadOnlySpan<byte> bytes)
{
    private readonly ReadOnlySpan<byte> source = bytes;
    private int position;

    private ReadOnlySpan<byte> Take(int length)
    {
        if (length < 0 || length > source.Length - position) throw new InvalidDataException();
        position += length;
        return source.Slice(position - length, length);
    }

    private int Short() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));
    private int Int() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));
    private string Text()
    {
        var value = Take(Short());
        if (value.IsEmpty || value[^1] != 0 || value[..^1].Contains((byte)0)) throw new InvalidDataException();
        return Encoding.UTF8.GetString(value[..^1]);
    }

    public ControllerData Read(uint index)
    {
        if (Int() != source.Length) throw new InvalidDataException();
        int type = Int();
        var name = Text();
        Text(); Text(); // vendor and description
        if (type is not (0 or 1) || string.IsNullOrWhiteSpace(name))
            throw new InvalidDataException("Only SDK motherboards and memory are supported.");
        Text(); Text(); Text(); // version, serial, location (never exposed)
        string identity = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(source[4..position]));
        int modes = Short(), active = Int();
        if (modes > 256 || active < 0 || active >= modes) throw new InvalidDataException();
        byte[] mode = [];
        bool custom = false, supportsCustom = false;
        for (int i = 0; i < modes; i++)
        {
            int start = position;
            var label = Text();
            Take(11 * 4); // value, flags, speed/brightness/color bounds, speed, brightness, direction
            int colorMode = Int();
            Take(Short() * 4);
            bool suitable = colorMode == 1 && label is "Direct" or "Custom" or "Static";
            supportsCustom |= suitable;
            if (i == active)
            {
                mode = source[start..position].ToArray();
                custom = suitable;
            }
        }
        if (!supportsCustom) throw new InvalidDataException("No per-LED custom mode.");
        int zones = Short();
        for (int i = 0; i < zones; i++)
        {
            Text();
            Take(16);
            Take(Short()); // optional matrix
        }
        int leds = Short();
        if (leds is < 1 or > Codec.MaxLeds) throw new InvalidDataException();
        for (int i = 0; i < leds; i++) { Text(); Take(4); }
        if (Short() != leds || source.Length - position != leds * 4) throw new InvalidDataException();
        uint[] colors = new uint[leds];
        for (int i = 0; i < leds; i++)
        {
            var led = Take(4);
            colors[i] = (uint)(led[0] << 16 | led[1] << 8 | led[2]);
        }
        return new(new(index, name, type == 1, leds), identity, active, mode, custom, colors);
    }
}
