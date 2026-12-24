using System.Buffers.Binary;
using System.Collections.Immutable;

namespace UniHub.Adapter.MagneticKeyboard;

internal enum FalchionQuery
{
    Profile, PollingIndex, FnMode, Layout, Connection, Actuation, DeadZone, RapidTrigger, RapidSettings,
    SpeedTap, SpeedPairs0, SpeedPairs1, EscapeTrigger, EscapeActuation, EscapeDeadZone, EscapeRapid,
    TouchMode, TouchModes, SoftwareMode, StaticEffect, StaticAnalog, Lever, LeverModes, WTMode,
    SlideBack, DoubleTap, SlideForward, DynamicLighting
}

public sealed record FalchionRapid(bool Enabled, bool Independent, decimal PressMm, decimal ReleaseMm,
    bool? Continuous, int? KeyPages, int? KeyCount);
public sealed record FalchionKey(int TriggerType, int? Target, decimal? TriggerMm, decimal ActuationMm,
    decimal TopDeadZoneMm, decimal BottomDeadZoneMm, FalchionRapid Rapid);
public sealed record FalchionStatic(int Brightness, uint Color, int Speed, bool Analog);
public sealed record FalchionPanel(int Lever, ImmutableArray<bool> LeverModes, bool WTMode,
    int TouchMode, ImmutableArray<bool> TouchModes, int SlideBack, int DoubleTap, int SlideForward);
public sealed record FalchionStatus(int Count, int Current, int Effect, FalchionStatic? Static,
    int PollingHz, bool FnMode, int Layout, int Nation, int Connection, bool SoftwareMode, bool DynamicLighting,
    decimal ActuationMm, decimal TopDeadZoneMm, decimal BottomDeadZoneMm, bool RapidTrigger,
    FalchionRapid GlobalRapid, bool SpeedTap, ImmutableArray<(int First, int Second)> SpeedPairs,
    FalchionKey Escape, FalchionPanel Panel);

// Gear Link m705 v1.00.25. All offsets include the Windows report ID.
// Each per-key GET below targets Escape (ASUS key 110), never an input event stream.
internal static class FalchionCodec
{
    public static byte[] Get(FalchionQuery query)
    {
        ReadOnlySpan<byte> command = query switch
        {
            FalchionQuery.Profile => [0x12, 0],
            FalchionQuery.PollingIndex => [0x12, 0x15],
            FalchionQuery.FnMode => [0x25, 0x28],
            FalchionQuery.Layout => [0x12, 0x12],
            FalchionQuery.Connection => [0x12, 3],
            FalchionQuery.Actuation => [0x25, 5],
            FalchionQuery.DeadZone => [0x25, 10],
            FalchionQuery.RapidTrigger => [0x25, 0],
            FalchionQuery.RapidSettings => [0x25, 0x22],
            FalchionQuery.SpeedTap => [0x25, 1],
            FalchionQuery.SpeedPairs0 => [0x25, 8],
            FalchionQuery.SpeedPairs1 => [0x25, 8, 1],
            FalchionQuery.EscapeTrigger => [0x25, 2, 0, 0, 110],
            FalchionQuery.EscapeActuation => [0x25, 4, 0, 0, 110],
            FalchionQuery.EscapeDeadZone => [0x25, 9, 0, 0, 110],
            FalchionQuery.EscapeRapid => [0x25, 6, 0, 0, 110],
            FalchionQuery.TouchMode => [0x25, 0x10],
            FalchionQuery.TouchModes => [0x25, 0x11],
            FalchionQuery.SoftwareMode => [0x27, 0],
            FalchionQuery.StaticEffect => [0x25, 14],
            FalchionQuery.StaticAnalog => [0x25, 3],
            FalchionQuery.Lever => [0x22, 1],
            FalchionQuery.LeverModes => [0x25, 11],
            FalchionQuery.WTMode => [0x25, 0x3A],
            FalchionQuery.SlideBack => [0x25, 18, 0, 0, 3, 194],
            FalchionQuery.DoubleTap => [0x25, 18, 0, 0, 3, 198],
            FalchionQuery.SlideForward => [0x25, 18, 0, 0, 3, 193],
            FalchionQuery.DynamicLighting => [0x12, 0x16],
            _ => throw new ArgumentOutOfRangeException(nameof(query))
        };
        var report = new byte[65];
        command.CopyTo(report.AsSpan(1));
        return report;
    }

    public static byte[] Validate(FalchionQuery query, byte[]? reply)
    {
        var request = Get(query);
        // Trigger reports return type/independent sensitivity in the two index bytes.
        int match = query is FalchionQuery.EscapeTrigger or FalchionQuery.EscapeRapid or FalchionQuery.RapidSettings ? 3 : 5;
        if (reply is not { Length: 65 } || !reply.AsSpan(0, match).SequenceEqual(request.AsSpan(0, match)))
            throw new InvalidDataException($"Falchion {query} 回复缺失或不匹配。");
        return reply;
    }

    public static (int Count, int Current, int Effect) Profile(byte[] report)
    {
        var (count, current) = Codec.DecodeProfileStatus(report) ?? throw new InvalidDataException();
        if (count != 6 || report[5] == 0xFA) throw new InvalidDataException();
        return (count, current, report[10]);
    }

    public static int Setting(FalchionQuery query, byte[] report)
    {
        if (report.AsSpan(6).ContainsAnyExcept((byte)0)) throw new InvalidDataException();
        return query switch
        {
            FalchionQuery.FnMode => Flag(report[5]) ? 1 : 0,
            FalchionQuery.PollingIndex => report[5] switch
            {
                0 => 1000, 1 => 2000, 2 => 4000, 3 => 8000, _ => throw new InvalidDataException()
            },
            _ => throw new ArgumentOutOfRangeException(nameof(query))
        };
    }

    public static byte[] Set(FalchionQuery query, int value) => FalchionWrite.Setting(query, value).Request;

    private static bool Flag(int value) => value switch { 0 => false, 1 => true, _ => throw new InvalidDataException() };
    private static int Word(byte[] report, int index) => BinaryPrimitives.ReadUInt16LittleEndian(report.AsSpan(index));
    private static decimal Mm(int value, int min, int max) =>
        value >= min && value <= max ? value / 100m : throw new InvalidDataException();

    internal static FalchionRapid Rapid(byte[] r, bool global)
    {
        bool independent = Flag(Word(r, 3));
        bool enabled = Flag(r[global ? 13 : 10]);
        int offset = global ? 8 : 5;
        decimal press = Mm(Word(r, offset), enabled ? 1 : 0, 250);
        return new(enabled, independent, press, independent ? Mm(Word(r, offset + 2), enabled ? 1 : 0, 250) : press,
            global ? Flag(r[12]) : null, global ? r[5] : null, global ? Word(r, 6) : null);
    }

    public static FalchionStatus Decode(IReadOnlyDictionary<FalchionQuery, byte[]> reports)
    {
        byte[] Read(FalchionQuery q) => Validate(q, reports.GetValueOrDefault(q));
        var (count, current, effect) = Profile(Read(FalchionQuery.Profile));
        var layout = Read(FalchionQuery.Layout);
        var zones = Read(FalchionQuery.DeadZone);
        var escZones = Read(FalchionQuery.EscapeDeadZone);
        var trigger = Read(FalchionQuery.EscapeTrigger);
        int type = Word(trigger, 3);
        if (type > 3) throw new InvalidDataException();
        FalchionKey escape = new(type, type <= 1 ? Word(trigger, 5) : null,
            type <= 1 ? Mm(Word(trigger, 7), 10, 350) : null,
            Mm(Word(Read(FalchionQuery.EscapeActuation), 5), 10, 350),
            Mm(escZones[6], 0, 50), Mm(escZones[5], 0, 50), Rapid(Read(FalchionQuery.EscapeRapid), false));

        var pairs = ImmutableArray.CreateBuilder<(int, int)>();
        foreach (var page in new[] { FalchionQuery.SpeedPairs0, FalchionQuery.SpeedPairs1 })
        {
            var r = Read(page);
            int slots = page == FalchionQuery.SpeedPairs0 ? 3 : 2;
            for (int i = 0; i < slots; i++)
            {
                int first = Word(r, 5 + 4 * i), second = Word(r, 7 + 4 * i);
                if (first is not (0 or 65535) && second is not (0 or 65535)) pairs.Add((first, second));
            }
        }

        FalchionStatic? light = null;
        if (effect == 0)
        {
            var r = Read(FalchionQuery.StaticEffect);
            if (r[6] > 100) throw new InvalidDataException();
            light = new(r[6], (uint)(r[10] << 16 | r[11] << 8 | r[12]), r[5], Flag(Read(FalchionQuery.StaticAnalog)[5]));
        }

        ImmutableArray<bool> Modes(FalchionQuery q, int n) => [.. Read(q).Skip(5).Take(n).Select(b => Flag(b))];
        FalchionPanel panel = new(Read(FalchionQuery.Lever)[5], Modes(FalchionQuery.LeverModes, 6),
            Flag(Read(FalchionQuery.WTMode)[5]), Read(FalchionQuery.TouchMode)[5], Modes(FalchionQuery.TouchModes, 4),
            Word(Read(FalchionQuery.SlideBack), 5), Word(Read(FalchionQuery.DoubleTap), 5),
            Word(Read(FalchionQuery.SlideForward), 5));
        return new(count, current, effect, light, Setting(FalchionQuery.PollingIndex, Read(FalchionQuery.PollingIndex)),
            Flag(Setting(FalchionQuery.FnMode, Read(FalchionQuery.FnMode))), layout[5], layout[6],
            Read(FalchionQuery.Connection)[5], Flag(Read(FalchionQuery.SoftwareMode)[5]),
            Flag(Read(FalchionQuery.DynamicLighting)[5]), Mm(Word(Read(FalchionQuery.Actuation), 5), 10, 350),
            Mm(zones[6], 0, 50), Mm(zones[5], 0, 50), Flag(Read(FalchionQuery.RapidTrigger)[5]),
            Rapid(Read(FalchionQuery.RapidSettings), true), Flag(Read(FalchionQuery.SpeedTap)[5]),
            pairs.ToImmutable(), escape, panel);
    }
}
