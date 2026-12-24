using System.Buffers.Binary;
using UniHub.Shared;

namespace UniHub.Adapter.PointerHid;

public static class ButtonCodec
{
    internal static byte[] Query(ButtonSlot slot)
    {
        if (!Enum.IsDefined(slot.Button) || !Enum.IsDefined(slot.Layer))
            throw new ArgumentOutOfRangeException(nameof(slot));
        return Codec.Frame(2, 0x8C, [1, (byte)slot.Button, (byte)slot.Layer, 0, 0, 0, 0, 0, 0, 0]);
    }

    public static byte[] Encode(ButtonSlot slot, ButtonBinding binding)
    {
        var frame = Query(slot);
        frame[8] = 12;
        var action = frame.AsSpan(12, 7);
        int code = binding.Code;
        if ((binding.Y != 0 && binding.Kind != BindingKind.DpiClutch) ||
            (binding.Modifiers != KeyModifiers.None && binding.Kind != BindingKind.Key))
            throw new ArgumentOutOfRangeException(nameof(binding));
        switch (binding.Kind)
        {
            case BindingKind.Disabled when code == 0: break;
            case BindingKind.Mouse when IsButton(code):
                action[0] = 1; action[1] = 1; action[2] = (byte)code;
                break;
            case BindingKind.Key when code is >= 1 and <= byte.MaxValue:
                action[0] = 2; action[1] = 2; action[2] = (byte)binding.Modifiers; action[3] = (byte)code;
                break;
            case BindingKind.Media when code is 0xB5 or 0xB6 or 0xB7 or 0xCD or 0xE2 or 0xE9 or 0xEA:
                action[0] = 10; action[1] = 2; action[3] = (byte)code;
                break;
            case BindingKind.DpiClutch when Codec.ValidDpi(new(code, binding.Y)):
                action[0] = 6; action[1] = 5; action[2] = 5;
                BinaryPrimitives.WriteUInt16BigEndian(action[3..], (ushort)code);
                BinaryPrimitives.WriteUInt16BigEndian(action[5..], (ushort)binding.Y);
                break;
            case BindingKind.HyperShift when code == 0 && slot.Layer == ButtonLayer.Standard:
                action[0] = 12; action[1] = 1; action[2] = 1;
                break;
            default:
                if (code != 0) throw new ArgumentOutOfRangeException(nameof(binding));
                action[0] = 6; action[1] = 1;
                action[2] = binding.Kind switch
                {
                    BindingKind.DpiUp => 1, BindingKind.DpiDown => 2,
                    BindingKind.DpiCycleUp => 6, BindingKind.DpiCycleDown => 7,
                    _ => throw new ArgumentOutOfRangeException(nameof(binding))
                };
                break;
        }
        frame[89] = Codec.Xor(frame);
        return frame;
    }

    private static bool IsButton(int value) => value is >= 1 and <= 5 or 9 or 10;

    internal static ButtonBinding? Decode(ButtonSlot slot, byte[]? data)
    {
        if (data is not { Length: 10 } || data[0] != 1 || data[1] != (byte)slot.Button ||
            data[2] != (byte)slot.Layer) return null;
        int x = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(6));
        int y = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(8));
        ButtonBinding? binding = data.AsSpan(3) switch
        {
            [0, 0, ..] => new(BindingKind.Disabled),
            [1, 1, var button, ..] => new(BindingKind.Mouse, button),
            [2, 2, var mask, var key, ..] => new(BindingKind.Key, key, Modifiers: (KeyModifiers)mask),
            [10, 2, 0, var media, ..] => new(BindingKind.Media, media),
            [6, 1, 1, ..] => new(BindingKind.DpiUp),
            [6, 1, 2, ..] => new(BindingKind.DpiDown),
            [6, 1, 6, ..] => new(BindingKind.DpiCycleUp),
            [6, 1, 7, ..] => new(BindingKind.DpiCycleDown),
            [6, 5, 5, ..] => new(BindingKind.DpiClutch, x, y),
            [12, 1, 1, ..] => new(BindingKind.HyperShift),
            _ => null
        };
        // A disabled or inherited assignment can retain stale data. Never replay it as a SET.
        try { return binding is { } b && Encode(slot, b).AsSpan(9, 10).SequenceEqual(data) ? b : null; }
        catch (ArgumentOutOfRangeException) { return null; }
    }
}
