namespace UniHub.Adapter.QmkVia;

// Only two queries exist on this path. Never instantiate a board definition,
// read a key map or expose a handle through the desktop model.
public static class ReadOnlyKeyboard
{
    public static async Task<Snapshot> ReadAsync(Func<Stream> open, Func<bool> permitted, CancellationToken token)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(TimeSpan.FromMilliseconds(750));
        void Check()
        {
            budget.Token.ThrowIfCancellationRequested();
            if (!permitted()) throw new OperationCanceledException("VIA access revoked.");
            budget.Token.ThrowIfCancellationRequested();
        }

        Check();
        using var stream = open();
        async Task<byte[]> Ask(byte[] request, ushort version)
        {
            var report = Codec.Report(request, version, LightingKind.None);
            Check();
            await stream.WriteAsync(report, budget.Token).ConfigureAwait(false);
            var response = new byte[Codec.ReportSize];
            if (await stream.ReadAsync(response, budget.Token).ConfigureAwait(false) != response.Length)
                throw new EndOfStreamException("Incomplete VIA response.");
            budget.Token.ThrowIfCancellationRequested();
            return Codec.Decode(request, response, version);
        }

        var protocol = Codec.Protocol(await Ask(Codec.Version(), 0).ConfigureAwait(false));
        var layers = (await Ask(Codec.Layers(), protocol).ConfigureAwait(false))[0];
        if (layers == 0) throw new InvalidDataException("Missing VIA layers.");
        Check();
        return new(protocol, layers, 0, 0, [], null);
    }
}
