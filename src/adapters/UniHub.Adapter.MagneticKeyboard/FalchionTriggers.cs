using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace UniHub.Adapter.MagneticKeyboard;

public abstract record FalchionBinding
{
    public sealed record Normal(ushort Target, decimal ActuationMm) : FalchionBinding;
    // 25/02 does not report the toggle duration. Gear Link substitutes 200 ms.
    public sealed record Toggle(ushort Target, decimal ActuationMm, ushort? DurationMs) : FalchionBinding;
    public sealed record ModTap(ushort Hold, ushort Tap, ushort DurationMs) : FalchionBinding;
    public sealed record Dks(decimal StartMm, decimal EndMm, ImmutableArray<DksAction> Actions) : FalchionBinding;
}

public sealed record DksAction(ushort Target, byte LightPress, byte DeepPress, byte LightRelease, byte DeepRelease)
{
    internal byte Pack()
    {
        if (LightPress > 3 || DeepPress > 3 || LightRelease > 3 || DeepRelease > 3)
            throw new ArgumentOutOfRangeException(nameof(LightPress));
        return (byte)(LightPress << 6 | DeepPress << 4 | LightRelease << 2 | DeepRelease);
    }

    internal static DksAction Unpack(ushort target, byte value) =>
        new(target, (byte)(value >> 6), (byte)(value >> 4 & 3), (byte)(value >> 2 & 3), (byte)(value & 3));
}

public sealed record FalchionKeySettings(FalchionKeyPosition Key, FalchionBinding Primary, FalchionBinding? Fn,
    decimal ActuationMm, decimal TopMm, decimal BottomMm, FalchionRapid Rapid);

public readonly record struct FalchionTravel(ushort Index, decimal Millimetres)
{
    // Event collection FFC0/1 only. WebHID excludes the report ID.
    public static FalchionTravel? Decode(ReadOnlySpan<byte> data, ushort selectedKey)
    {
        if (data.Length != 20 || data[0] != 0x7E || BinaryPrimitives.ReadUInt16LittleEndian(data[1..]) != selectedKey ||
            !FalchionLayout.Ansi.Any(k => k.Index == selectedKey) && selectedKey is not (42 or 45)) return null;
        var value = BinaryPrimitives.ReadUInt16LittleEndian(data[3..]);
        return value <= 350 ? new(selectedKey, value / 100m) : null;
    }

    /// <summary>Filter a foreground-owned, report-ID-stripped event source. Never captures system input.</summary>
    public static async IAsyncEnumerable<FalchionTravel> ObserveAsync(IAsyncEnumerable<ReadOnlyMemory<byte>> events,
        ushort selectedKey, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        await foreach (var data in events.WithCancellation(timeout.Token).ConfigureAwait(false))
        {
            timeout.Token.ThrowIfCancellationRequested();
            if (Decode(data.Span, selectedKey) is { } sample) yield return sample;
        }
    }
}

internal static class GearCodec
{
    internal static ushort Word(byte[] r, int i) => BinaryPrimitives.ReadUInt16LittleEndian(r.AsSpan(i));
    internal static byte Lo(ushort n) => (byte)n;
    internal static byte Hi(ushort n) => (byte)(n >> 8);
    internal static byte Flag(bool value) => (byte)(value ? 1 : 0);

    internal static byte[] Frame(byte op, byte sub, ushort index = 0, params ReadOnlySpan<byte> data)
    {
        var frame = new byte[65];
        frame[1] = op;
        frame[2] = sub;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(3), index);
        data.CopyTo(frame.AsSpan(5));
        return frame;
    }

    internal static byte[] KeyGet(byte sub, ushort key) => Frame(0x25, sub, 0, Lo(key), Hi(key));

    internal static byte[] Validate(byte[] request, byte[]? reply)
    {
        int n = request[1] == 0x25 && request[2] is 2 or 6 or 0x22 ? 3 : 5;
        if (reply is not { Length: 65 } || !reply.AsSpan(0, n).SequenceEqual(request.AsSpan(0, n)))
            throw new InvalidDataException("Falchion 配置回复缺失或命令不匹配。");
        return reply;
    }

    internal static FalchionBinding ReadBinding(byte[] r)
    {
        var a = Word(r, 5);
        var b = Word(r, 7);
        return Word(r, 3) switch
        {
            0 => new FalchionBinding.Normal(a, b / 100m),
            1 => new FalchionBinding.Toggle(a, b / 100m, null),
            2 => new FalchionBinding.Dks(a / 100m, b / 100m,
                [.. Enumerable.Range(0, 4).Select(i => DksAction.Unpack(Word(r, 9 + i * 3), r[11 + i * 3]))]),
            3 => new FalchionBinding.ModTap(b, Word(r, 9), a),
            _ => throw new InvalidDataException("未知的磁轴触发类型。")
        };
    }

    internal static ushort Ap(decimal mm) => FalchionWrite.Hundredths(mm, .10m, 3.50m);

    // Pure wire encoding. Only Normal is admitted to the live remapping path.
    internal static byte[][] Binding(ushort key, FalchionBinding binding)
    {
        switch (binding)
        {
            case FalchionBinding.Normal(var target, var mm):
                var point = Ap(mm);
                return [Frame(0x51, 0x21, key, Lo(target), Hi(target), Lo(point), Hi(point))];
            case FalchionBinding.Toggle(var other, var actuation, ushort duration) when duration != 0:
                var ap = Ap(actuation);
                return [Frame(0x51, 0x22, key, Lo(other), Hi(other), Lo(ap), Hi(ap), Lo(duration), Hi(duration))];
            case FalchionBinding.ModTap(var hold, var tap, var delay) when delay != 0:
                return [Frame(0x51, 0x24, key, 0, Lo(hold), Hi(hold), Lo(delay), Hi(delay)),
                        Frame(0x51, 0x24, key, 1, Lo(tap), Hi(tap), Lo(delay), Hi(delay))];
            case FalchionBinding.Dks(var start, 3.50m, var actions)
                when start < 3.50m && !actions.IsDefault && actions.Length == 4:
                var first = Ap(start);
                return actions.Select((a, i) => Frame(0x51, 0x23, key, Lo(first), Hi(first), 0x5E, 1,
                    Lo(a.Target), Hi(a.Target), a.Pack(), (byte)(i + 1))).ToArray();
            default: throw new ArgumentOutOfRangeException(nameof(binding));
        }
    }

    internal static byte[] Rapid(ushort key, FalchionRapid value)
    {
        if (value is not { Continuous: not null, KeyCount: null, KeyPages: null } ||
            !value.Independent && value.PressMm != value.ReleaseMm) throw new ArgumentException(nameof(value));
        var press = FalchionWrite.Hundredths(value.PressMm, value.Enabled ? .01m : 0, 2.50m);
        var release = FalchionWrite.Hundredths(value.ReleaseMm, value.Enabled ? .01m : 0, 2.50m);
        return Frame(0x51, 0x54, Flag(value.Independent), Lo(key), Hi(key), Flag(value.Continuous.Value),
            Flag(value.Enabled), Lo(press), Hi(press), value.Independent ? Lo(release) : (byte)0, Hi(release));
    }

    internal static byte[] SpeedPair(ushort first, ushort second, bool enabled)
    {
        if (first == second || !FalchionLayout.Ansi.Any(k => k.Index == first) ||
            !FalchionLayout.Ansi.Any(k => k.Index == second)) throw new ArgumentException(nameof(first));
        return Frame(0x51, 0x55, 0, Lo(first), Hi(first), Lo(second), Hi(second), Flag(enabled));
    }

    internal static byte[][] SpeedPairs((ushort First, ushort Second)[] pairs, bool enabled)
    {
        if (pairs.Length is 0 or > 5 ||
            pairs.SelectMany(p => new[] { p.First, p.Second }).Distinct().Count() != pairs.Length * 2)
            throw new ArgumentException(nameof(pairs));
        return pairs.Select(p => SpeedPair(p.First, p.Second, enabled)).ToArray();
    }

    // The m705 page passes Number(profile.value) directly. No hardware dispatch
    // until the inactive slot's restricted bindings can be preflighted.
    internal static byte[] SelectProfile(byte slot) => slot is >= 1 and <= 6
        ? Frame(0x51, 0, 0, slot) : throw new ArgumentOutOfRangeException(nameof(slot));

    internal static byte[] TravelNotify(ushort key) => Frame(0x51, 0x61, 0, Lo(key), Hi(key));
    internal static byte[] CalibrationMode(ushort key, bool enabled) => Frame(0x80, 0x27, 0, Lo(key), Hi(key), Flag(enabled));
    internal static byte[] Calibrate(ushort key) => Frame(0x80, 0x26, 0, Lo(key), Hi(key));
    internal static bool CalibrationSucceeded(ushort key, byte[] reply) =>
        Word(Validate(Calibrate(key), reply), 5) == key && reply[7] == 1;
    internal static byte[] DynamicLighting(bool enabled) => Frame(0x73, 0, 0, Flag(enabled));
}
