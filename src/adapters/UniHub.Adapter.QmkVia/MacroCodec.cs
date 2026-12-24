using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using UniHub.Shared;
using Kind = UniHub.Shared.OnboardMacroStepKind;

namespace UniHub.Adapter.QmkVia;

// Official v11/12 use decimal digits and '|'. Never infer a compact dialect from ambiguous data.
public enum MacroDelayEncoding { QmkDecimal, SegmentedByte }

public static class MacroCodec
{
    internal static byte[] Count() => Codec.Frame(0x0C);
    internal static byte[] Size() => Codec.Frame(0x0D);
    internal static byte[] Read(int offset, int count) => Block(offset, count, []);
    internal static byte[] Write(int offset, ReadOnlySpan<byte> data) => Block(offset, data.Length, data);

    private static byte[] Block(int offset, int count, ReadOnlySpan<byte> data)
    {
        if (offset < 0 || count is < 1 or > Codec.BlockSize || offset > ushort.MaxValue - count)
            throw new ArgumentOutOfRangeException(nameof(offset));
        var frame = new byte[Codec.PayloadSize];
        frame[0] = data.IsEmpty ? (byte)0x0E : (byte)0x0F;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(1), (ushort)offset);
        frame[3] = (byte)count;
        data.CopyTo(frame.AsSpan(4));
        return frame;
    }

    public static ushort Keycode(ushort version, int index) => version switch
    {
        9 or 10 when index is >= 0 and < 16 => (ushort)(0x5F12 + index),
        // v11 still reserves FN_MO13 and FN_MO23 at the start of QK_MACRO.
        11 when index is >= 0 and < 16 => (ushort)(0x7702 + index),
        12 when index is >= 0 and < 128 => (ushort)(0x7700 + index),
        _ => throw new ArgumentOutOfRangeException(nameof(index))
    };

    internal static OnboardMacroCapabilities Limits(ushort version, int count, int bytes)
    {
        if (count < 1 || count > (version == 12 ? 128 : 16)) throw new InvalidDataException("Invalid macro count.");
        Keycode(version, count - 1);
        if (bytes < count || bytes > ushort.MaxValue) throw new InvalidDataException("Invalid macro capacity.");
        return new(true, false, count, bytes, Math.Min(512, bytes),
            version <= 10 ? [Kind.KeyTap, Kind.KeyDown, Kind.KeyUp, Kind.Text] :
                [Kind.KeyTap, Kind.KeyDown, Kind.KeyUp, Kind.Text, Kind.DelayMs], [OnboardMacroRepeatMode.Once],
            NotesZh: "仅支持 ASCII 文本。槽位名称与绑定由设备提供。", NotesEn: "ASCII text only. Names and assignments come from the device.");
    }

    private static bool Printable(int c) => c is >= 32 and <= 126 or 9 or 10 or 13;
    private static bool Allowed(ushort usage) => usage is >= 4 and <= 101 or >= 104 and <= 115 or >= 224 and <= 231;

    // Encode the contents of one slot, without its terminator.
    public static byte[] Encode(ushort version, ImmutableArray<OnboardMacroStep> steps,
        MacroDelayEncoding delay = MacroDelayEncoding.QmkDecimal)
    {
        if (!Enum.IsDefined(delay) || !Limits(version, 1, ushort.MaxValue).Accepts(0, steps, OnboardMacroRepeatMode.Once))
            throw new InvalidDataException("Invalid macro steps.");
        List<byte> data = [];
        foreach (var step in steps)
        {
            if (step.Kind == Kind.Text)
            {
                if (step.Text!.Length > ushort.MaxValue - data.Count || !step.Text.All(c => Printable(c)))
                    throw new InvalidDataException("Invalid VIA text.");
                data.AddRange(Encoding.ASCII.GetBytes(step.Text));
            }
            else if (step.Kind == Kind.DelayMs)
            {
                for (int ms = step.DelayMs; ms > 0;)
                {
                    int part = Math.Min(ms, delay == MacroDelayEncoding.SegmentedByte ? 255 : 9999);
                    data.AddRange([1, 4]);
                    if (delay == MacroDelayEncoding.SegmentedByte) data.Add((byte)part);
                    else data.AddRange(Encoding.ASCII.GetBytes(part.ToString(CultureInfo.InvariantCulture) + "|"));
                    ms -= part;
                }
            }
            else
            {
                if (!Allowed(step.HidUsage)) throw new InvalidDataException("Unsupported VIA key.");
                if (version >= 11) data.Add(1);
                data.Add(step.Kind switch { Kind.KeyTap => (byte)1, Kind.KeyDown => (byte)2, _ => (byte)3 });
                data.Add((byte)step.HidUsage);
            }
            if (data.Count >= ushort.MaxValue) throw new InvalidDataException("Macro buffer overflow.");
        }
        return data.ToArray();
    }

    private static ImmutableArray<OnboardMacroStep> Parse(ushort version, ReadOnlySpan<byte> data, MacroDelayEncoding delay)
    {
        var steps = ImmutableArray.CreateBuilder<OnboardMacroStep>();
        while (!data.IsEmpty)
        {
            if (Printable(data[0]))
            {
                int n = 1;
                while (n < data.Length && Printable(data[n])) n++;
                steps.Add(new(Kind.Text, Text: Encoding.ASCII.GetString(data[..n])));
                data = data[n..];
                continue;
            }
            if (version >= 11)
            {
                if (data[0] != 1) throw new InvalidDataException("Unknown VIA prefix.");
                data = data[1..];
            }
            if (data.Length < 2) throw new InvalidDataException("Truncated macro.");
            byte action = data[0];
            data = data[1..];
            if (action == 4 && version >= 11)
            {
                int ms = data[0];
                if (delay == MacroDelayEncoding.QmkDecimal)
                {
                    int end = data.IndexOf((byte)'|');
                    if (end is < 1 or > 4 || data[..end].ContainsAnyExceptInRange((byte)'0', (byte)'9'))
                        throw new InvalidDataException("Invalid VIA delay.");
                    ms = int.Parse(data[..end], CultureInfo.InvariantCulture);
                    data = data[end..];
                }
                if (ms == 0) throw new InvalidDataException("Zero delay.");
                steps.Add(new(Kind.DelayMs, DelayMs: ms));
            }
            else
            {
                if (action is < 1 or > 3 || !Allowed(data[0])) throw new InvalidDataException("Unknown VIA macro action.");
                steps.Add(new(action switch { 1 => Kind.KeyTap, 2 => Kind.KeyDown, _ => Kind.KeyUp },
                    data[0], Codec.KeyName(data[0])));
            }
            data = data[1..];
        }
        return steps.ToImmutable();
    }

    public static ImmutableArray<OnboardMacroSlot> Decode(ushort version, int count, ReadOnlySpan<byte> buffer,
        MacroDelayEncoding delay = MacroDelayEncoding.QmkDecimal)
    {
        Limits(version, count, buffer.Length);
        if (!Enum.IsDefined(delay) || buffer[^1] != 0) throw new InvalidDataException("Incomplete macro bank.");
        var slots = ImmutableArray.CreateBuilder<OnboardMacroSlot>(count);
        for (int i = 0; i < count; ++i)
        {
            int end = buffer.IndexOf((byte)0);
            if (end < 0) throw new InvalidDataException("Missing macro terminator.");
            slots.Add(new(i, $"M{i:00}", Parse(version, buffer[..end], delay), OnboardMacroRepeatMode.Once, end + 1, []));
            buffer = buffer[(end + 1)..];
        }
        return slots.MoveToImmutable();
    }

    internal static byte[] Replace(byte[] original, ImmutableArray<OnboardMacroSlot> slots, int index, byte[] encoded)
    {
        int start = slots.Take(index).Sum(s => s.EstimatedBytes);
        int end = start + slots[index].EstimatedBytes;
        int used = slots.Sum(s => s.EstimatedBytes);
        int next = start + encoded.Length + 1;
        int total = next + used - end;
        if (total > original.Length) throw new InvalidDataException("Macro buffer overflow.");
        var target = original.ToArray();
        encoded.CopyTo(target, start);
        target[next - 1] = 0;
        original.AsSpan(end, used - end).CopyTo(target.AsSpan(next));
        if (total < used) target.AsSpan(total, used - total).Clear();
        return target;
    }
}
