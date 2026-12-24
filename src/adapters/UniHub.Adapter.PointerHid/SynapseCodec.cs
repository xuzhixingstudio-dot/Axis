using System.Buffers.Binary;
using System.Collections.Immutable;

namespace UniHub.Adapter.PointerHid;

// Product 229, profile 1. GET selectors and SET data share the same fixed-size envelope.
// No arbitrary command, profile id or user supplied blob is accepted by the driver.
public static class SynapseCodec
{
    public const int CurveLength = 250;
    internal static byte[] MouseFirmware() => Codec.Frame(0, 0x87, new byte[4]);
    internal static byte[] ReceiverFirmware() => Codec.Frame(0, 0x93, new byte[4]);
    internal static byte[] ReceiverSerial() => Codec.Frame(0, 0x92, new byte[22]);
    internal static byte[] Link() => Codec.Frame(0, 0xB8, [0]);
    internal static byte[] Quality() => Codec.Frame(7, 0x96, [0]);
    internal static byte[] MaxProfiles() => Codec.Frame(5, 0x8A, [0]);
    internal static byte[] ProfileCount() => Codec.Frame(5, 0x80, [0]);
    internal static byte[] ProfileIds() => Codec.Frame(5, 0x81, new byte[80]);
    internal static byte[] ActiveProfile() => Codec.Frame(5, 0x84, [0]);

    internal static Version? Firmware(byte[]? data) => data is { Length: 4 } && data.Any(x => x != 0)
        ? new(data[0], data[1], data[2], data[3]) : null;

    internal static byte[] Rotation() => Codec.Frame(11, 0x94, [1, 0, 0]);
    public static byte[] EncodeRotation(MouseRotation rotation)
    {
        if (rotation.Degrees is < -44 or > 44) throw new ArgumentOutOfRangeException(nameof(rotation));
        return Codec.Frame(11, 0x14, [1, (byte)(rotation.Enabled ? 1 : 0), unchecked((byte)rotation.Degrees)]);
    }

    internal static MouseRotation? DecodeRotation(byte[]? data) =>
        data is [1, <= 1, var value] && unchecked((sbyte)value) is >= -44 and <= 44
            ? new(data[1] == 1, unchecked((sbyte)value)) : null;

    internal static byte[] SensorState() => Codec.Frame(11, 0x83, [0, 4, 0]);
    internal static byte[] LiftMode() => Codec.Frame(11, 0x8B, [0, 4, 0, 0]);
    internal static byte[] Cutoff() => Codec.Frame(11, 0x85, [0, 4, 0, 0, 0, 0, 0, 0, 0, 0]);

    public static byte[][] EncodeTracking(Tracking tracking)
    {
        if (tracking.Distance is < 1 or > 3 || tracking.Lift is < 2 or > 26 ||
            tracking.Landing < 1 || tracking.Landing >= tracking.Lift)
            throw new ArgumentOutOfRangeException(nameof(tracking));
        var state = Codec.Frame(11, 3, [0, 4, (byte)(tracking.Enabled ? 1 : 0)]);
        var mode = Codec.Frame(11, 11, [0, 4, (byte)(tracking.Asymmetric ? 4 : 1), (byte)(tracking.Distance - 1)]);
        if (!tracking.Enabled) return [state];
        if (!tracking.Asymmetric) return [state, mode];
        return [state, mode, Codec.Frame(11, 5, [0, 4, (byte)(tracking.Lift - 1), (byte)(tracking.Landing - 1),
            0, 0, 0, 0, 0, 0])];
    }

    internal static Tracking? DecodeTracking(byte[]? state, byte[]? mode, byte[]? cutoff)
    {
        if (state is not [0, 4, <= 1] || mode is not [0, 4, 1 or 4, <= 2] ||
            cutoff is not [0, 4, <= 25, <= 24, 0, 0, 0, 0, 0, 0]) return null;
        int lift = cutoff[2] + 1, landing = cutoff[3] + 1;
        if (lift == 1 && landing == 1 && mode[2] == 1) (lift, landing) = (13, 12);
        return lift > landing ? new(state[2] == 1, mode[2] == 4, mode[3] + 1, lift, landing) : null;
    }

    internal static byte[] Acceleration() => Codec.Frame(11, 0x90, [1, 0]);
    internal static byte[] Preset() => Codec.Frame(11, 0x91, [1, 0]);

    public static ImmutableArray<CurveNode> Template(SensitivityMode mode) => mode switch
    {
        SensitivityMode.Classic => [new(0, 1), new(20, 1.1), new(40, 1.2), new(70, 1.35), new(100, 1.5)],
        SensitivityMode.Natural => [new(0, 1), new(11, 1.45), new(20, 1.5), new(35, 1.5), new(100, 1.5)],
        SensitivityMode.Jump => [new(0, 1), new(9, 1), new(21, 1.5), new(24, 1.5), new(100, 1.5)],
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    // Synapse Web samples a shape-preserving cubic (PCHIP) on a 1000-point grid.
    // Each speed bin uses the first sample that rounds into it, then holds the last value.
    public static ImmutableArray<float> Interpolate(ReadOnlySpan<CurveNode> nodes)
    {
        if (nodes.Length is < 3 or > 5 || nodes[0].Offset != 0)
            throw new ArgumentOutOfRangeException(nameof(nodes));
        Span<double> widths = stackalloc double[nodes.Length - 1];
        Span<double> slopes = stackalloc double[widths.Length];
        Span<double> tangent = stackalloc double[nodes.Length];
        for (int i = 0; i < nodes.Length; i++)
        {
            var node = nodes[i];
            if (!double.IsFinite(node.Speed) || node.Speed < 0.1 || node.Speed > 6 ||
                !double.IsFinite(node.Offset) || node.Offset > 280) throw new ArgumentOutOfRangeException(nameof(nodes));
            if (i == 0) continue;
            double h = node.Offset - nodes[i - 1].Offset;
            if (h < 2) throw new ArgumentOutOfRangeException(nameof(nodes));
            widths[i - 1] = h;
            slopes[i - 1] = (node.Speed - nodes[i - 1].Speed) / h;
        }
        static double Endpoint(double h, double next, double slope, double other)
        {
            double d = ((2 * h + next) * slope - h * other) / (h + next);
            if (Math.Sign(d) != Math.Sign(slope)) return 0;
            return Math.Sign(slope) != Math.Sign(other) && Math.Abs(d) > 3 * Math.Abs(slope) ? 3 * slope : d;
        }
        tangent[0] = Endpoint(widths[0], widths[1], slopes[0], slopes[1]);
        tangent[^1] = Endpoint(widths[^1], widths[^2], slopes[^1], slopes[^2]);
        for (int i = 1; i < nodes.Length - 1; i++)
        {
            double p = widths[i - 1] + 2 * widths[i], q = 2 * widths[i - 1] + widths[i];
            tangent[i] = slopes[i - 1] * slopes[i] <= 0 ? 0 : (p + q) / (p / slopes[i - 1] + q / slopes[i]);
        }

        var result = ImmutableArray.CreateBuilder<float>(CurveLength);
        int segment = 0;
        for (int i = 0; i < 1000 && result.Count < CurveLength; i++)
        {
            double x = nodes[^1].Offset * i / 999;
            if (x < result.Count + 0.5) continue;
            while (segment < widths.Length - 1 && x >= nodes[segment + 1].Offset) segment++;
            double h = widths[segment], t = (x - nodes[segment].Offset) / h;
            double a = nodes[segment].Speed, b = nodes[segment + 1].Speed;
            double speed = a + (b - a) * t * t * (3 - 2 * t) +
                h * t * (1 - t) * ((1 - t) * tangent[segment] - t * tangent[segment + 1]);
            result.Add((float)Math.Max(0.1, speed));
        }
        while (result.Count < CurveLength) result.Add(result[^1]);
        return result.MoveToImmutable();
    }

    internal static byte[] CurvePage(int offset)
    {
        if ((uint)offset >= CurveLength || offset % 8 != 0) throw new ArgumentOutOfRangeException(nameof(offset));
        byte[] data = new byte[37];
        data[0] = 1;
        data[1] = (byte)SensitivityMode.Custom;
        data[2] = CurveLength;
        data[3] = (byte)offset;
        data[4] = (byte)Math.Min(8, CurveLength - offset);
        return Codec.Frame(11, 0x93, data);
    }

    public static byte[][] EncodeSensitivity(DynamicSensitivity value)
    {
        if (!Enum.IsDefined(value.Mode) || (value.Enabled && value.Mode == SensitivityMode.Custom &&
            (value.Samples.IsDefault || value.Samples.Length != CurveLength || value.Samples.Any(x => !float.IsFinite(x) || x is < 0.1f or > 6))))
            throw new ArgumentOutOfRangeException(nameof(value));
        List<byte[]> commands = [Codec.Frame(11, 16, [1, (byte)(value.Enabled ? 1 : 0)])];
        if (!value.Enabled) return [.. commands];
        commands.Add(Codec.Frame(11, 17, [1, (byte)value.Mode]));
        if (value.Mode == SensitivityMode.Custom)
        {
            for (int i = 0; i < CurveLength; i += 8)
            {
                var page = CurvePage(i);
                page[8] = 0x13;
                for (int j = 0; j < page[13]; j++)
                    BinaryPrimitives.WriteSingleLittleEndian(page.AsSpan(14 + 4 * j), value.Samples[i + j]);
                page[89] = Codec.Xor(page);
                commands.Add(page);
            }
        }
        return [.. commands];
    }

    internal static bool ReadPage(int offset, byte[]? data, Span<float> samples)
    {
        if (data is not { Length: 37 } || !data.AsSpan(0, 5).SequenceEqual(CurvePage(offset).AsSpan(9, 5)) ||
            data.AsSpan(5 + 4 * data[4]).IndexOfAnyExcept((byte)0) >= 0) return false;
        for (int j = 0; j < data[4]; j++)
        {
            float speed = BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(5 + 4 * j));
            if (!float.IsFinite(speed) || speed is < 0.1f or > 6) return false;
            samples[offset + j] = speed;
        }
        return true;
    }
}
