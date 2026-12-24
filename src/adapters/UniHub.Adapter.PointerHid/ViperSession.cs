using UniHub.Shared;

namespace UniHub.Adapter.PointerHid;

internal sealed partial class ViperSession(Func<byte[], bool> send, Func<byte[], bool> receive,
    Action<int> wait, Action release, bool useV4Reports = false) : IDisposable
{
    // OpenRazer uses 59,900 us for both V4 PIDs. A busy reply is polled,
    // never by resending a command. The Windows ID byte must initially be zero.
    private byte[] Exchange(byte[] request)
    {
        if (!send(request)) return [];
        int limit = UseV4Reports ? 8 : 2;
        for (int attempt = 0; attempt < limit; attempt++)
        {
            wait(60);
            byte[] reply = new byte[Codec.FeatureLength];
            if (!receive(reply)) return [];
            if (attempt == limit - 1 || RazerHidCodec.Status(request, reply) != 1) return reply;
        }
        return [];
    }

    internal Reading Get(Query query)
    {
        if (UseV4Reports)
        {
            if (query == Query.GetPollRate) throw new ArgumentOutOfRangeException(nameof(query));
            if (query is Query.GetBatteryLevel or Query.GetChargingStatus or Query.GetPollRate2)
                return GetWireless(query);
        }
        const byte id = RazerHidQuery.Transaction;
        return RazerHidQuery.Decode(query, id, Exchange(RazerHidQuery.Encode(query, id)));
    }

    internal (Outcome Outcome, Reading Reading) Apply(Reading previous, ViperWriteLock fault, int first, int? second)
    {
        var query = previous.Query;
        var request = query switch
        {
            Query.GetDpiXY when !UseV4Reports && second.HasValue => RazerHidCodec.SetDpiXY(first, second.Value),
            Query.GetPollRate2 when second is null => RazerHidCodec.SetPollRate2(first),
            _ => throw new ArgumentOutOfRangeException(nameof(previous))
        };

        // No SET without a fresh, correlated GET on this handle. Reject stale UI values.
        var fresh = Get(query);
        if (fresh.Value is null || fresh != previous || !fault.Begin()) return (Outcome.Locked, fresh);
        if (UseV4Reports && query == Query.GetPollRate2) request[2] = 5;
        var reply = Exchange(request);
        bool acknowledged = RazerHidCodec.Status(request, reply) == 2 && reply[6] == request[6];
        if (query == Query.GetPollRate2) wait(60); // allow the radio to settle
        var actual = Get(query); // also verify when the SET acknowledgement was lost
        bool verified = acknowledged && actual.Value == first && actual.Second == second && fault.Complete();
        return (verified ? Outcome.Applied : Outcome.ReadbackMismatch, actual);
    }

    public void Dispose() => release();
}
