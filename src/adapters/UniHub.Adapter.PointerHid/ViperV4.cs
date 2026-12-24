using System.Buffers.Binary;
using UniHub.Shared;

namespace UniHub.Adapter.PointerHid;

// Transaction bytes from #2760 wireless-config. The XOR excludes the transaction.
// No raw report or caller-selected transaction is exposed to the host.
internal static class ViperV4
{
    internal static byte[] Stages() => Request(1, 80, 4, 0x86, 1);
    internal static byte[] Sleep() => Request(3, 2, 7, 0x83);
    internal static byte[] Threshold() => Request(4, 1, 7, 0x81);

    // Standard 00/82 GET, 22 ASCII bytes. OpenRazer exposes it for both V4 PIDs.
    internal static byte[] Identity() => Request(31, 22, 0, 0x82);

    internal static byte[] Read(Query query, bool alternate) => query switch
    {
        Query.GetPollRate2 => Request(alternate ? (byte)2 : (byte)31, 2, 0, 0xC0, 1),
        Query.GetChargingStatus => Request(alternate ? (byte)0x1D : (byte)31, 2, 7, 0x84),
        Query.GetBatteryLevel => Request(alternate ? (byte)0x1E : (byte)31, 2, 7, 0x80),
        _ => throw new ArgumentOutOfRangeException(nameof(query))
    };

    private static byte[] Request(byte id, byte size, byte group, byte command, byte arg = 0)
    {
        var frame = new byte[Codec.FeatureLength];
        frame[2] = id;
        frame[6] = size;
        frame[7] = group;
        frame[8] = command;
        frame[9] = arg;
        frame[89] = Codec.Xor(frame);
        return frame;
    }

    internal static byte[] SetSleep(int seconds)
    {
        if (!ValidSleep(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
        var frame = Request(7, 2, 7, 3);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(9), (ushort)seconds);
        frame[89] = Codec.Xor(frame);
        return frame;
    }

    internal static bool ValidSleep(int seconds) => seconds is >= 60 and <= 900 && seconds % 60 == 0;

    internal static bool Success(byte[] request, byte[] response) =>
        RazerHidCodec.Status(request, response) == 2 && response[6] == request[6];

    internal static bool Same(DpiTable a, DpiTable b) =>
        a.ActiveIndex == b.ActiveIndex && a.Stages.SequenceEqual(b.Stages);
}

internal sealed partial class ViperSession
{
    internal string? ReceiverPath { get; init; }
    internal bool UseV4Reports { get; } = useV4Reports;
    private readonly Dictionary<Query, bool> selectedIds = [];
    internal bool TimedOut { get; private set; }

    private Reading GetWireless(Query query)
    {
        bool selected = selectedIds.TryGetValue(query, out bool alternate);
        var request = ViperV4.Read(query, alternate);
        var reply = Exchange(request);
        // One documented alternative on a correlated timeout only. Never retry a SET.
        if (!selected && RazerHidCodec.Status(request, reply) == 4)
        {
            request = ViperV4.Read(query, true);
            reply = Exchange(request);
        }
        byte id = request[2];
        byte? status = RazerHidCodec.Status(request, reply);
        if (!ViperV4.Success(request, reply) || reply[9] != request[9])
            return new(query, id, status);

        var result = RazerHidQuery.DecodeResponse(query, request, reply);
        if (result.Value.HasValue) selectedIds[query] = id != RazerHidQuery.Transaction;
        return result;
    }

    private bool Received(byte[] request, byte[] response)
    {
        TimedOut |= RazerHidCodec.Status(request, response) == 4;
        return ViperV4.Success(request, response);
    }

    internal DpiTable? ReadStages()
    {
        var request = ViperV4.Stages();
        var response = Exchange(request);
        if (!Received(request, response)) return null;
        try { return Codec.DecodeDpi(response); }
        catch (InvalidDataException) { return null; }
    }

    internal int? ReadSleep()
    {
        var request = ViperV4.Sleep();
        var response = Exchange(request);
        if (!Received(request, response)) return null;
        try { return Codec.DecodeSleep(response); }
        catch (InvalidDataException) { return null; }
    }

    internal int? ReadThreshold()
    {
        var request = ViperV4.Threshold();
        var response = Exchange(request);
        if (!Received(request, response)) return null;
        try { return Codec.DecodeThreshold(response); }
        catch (InvalidDataException) { return null; }
    }

    // Not a health signal. A refusal or timeout here leaves TimedOut and every write gate as they were.
    internal string? ReadColorway()
    {
        var request = ViperV4.Identity();
        return ViperIdentity.Decode(request, Exchange(request));
    }

    internal DongleIndicators? ReadIndicators()
    {
        var request = Codec.GetIndicators();
        var response = Exchange(request);
        // A receiver-local timeout is not evidence about the mouse's radio link.
        if (!ViperV4.Success(request, response)) return null;
        try { return Codec.DecodeIndicators(response); }
        catch (InvalidDataException) { return null; }
    }

    internal (Outcome, int?) ApplyThreshold(int? previous, int target, ViperWriteLock fault) =>
        ApplySetting<int?>(previous, target, fault, ReadThreshold, Codec.EncodeThreshold(target), (a, b) => a == b);

    internal (Outcome, DongleIndicators?) ApplyIndicators(DongleIndicators? previous, DongleIndicators target, ViperWriteLock fault) =>
        ApplySetting<DongleIndicators?>(previous, target, fault, ReadIndicators, Codec.EncodeIndicators(target), (a, b) => a == b);

    internal (Outcome, int?) ApplySleep(int? previous, int target, ViperWriteLock fault) =>
        ApplySetting<int?>(previous, target, fault, ReadSleep, ViperV4.SetSleep(target), (a, b) => a == b);

    internal (Outcome, DpiTable?) ApplyStages(DpiTable previous, DpiTable target, ViperWriteLock fault)
    {
        var request = Codec.EncodeDpi(target);
        request[2] = 2;
        return ApplySetting<DpiTable?>(previous, target, fault, ReadStages, request,
            (a, b) => a != null && b != null && ViperV4.Same(a, b));
    }

    private (Outcome, T) ApplySetting<T>(T previous, T target, ViperWriteLock fault,
        Func<T> read, byte[] request, Func<T, T, bool> same)
    {
        var fresh = read();
        if (fresh is null || !same(previous, fresh)) return (Outcome.Locked, fresh);
        if (!fault.Begin()) return (Outcome.Locked, fresh);
        var reply = Exchange(request);
        var actual = read();
        // 07/15 echoes all three modes. A stale acknowledgement must not clear the marker.
        bool acknowledged = ViperV4.Success(request, reply) &&
            (request[8] != 0x15 || request.AsSpan(9, 3).SequenceEqual(reply.AsSpan(9, 3)));
        bool verified = acknowledged && actual is not null && same(target, actual) && fault.Complete();
        return (verified ? Outcome.Applied : Outcome.ReadbackMismatch, actual);
    }
}
