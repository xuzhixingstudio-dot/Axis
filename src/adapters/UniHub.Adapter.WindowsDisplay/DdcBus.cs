namespace UniHub.Adapter.WindowsDisplay;

// Serialize the native calls across all instances (including Probe and Driver).
// Wait before the first call too, so adjacent batches never share a quiet period.
internal sealed class DdcBus(Action<int> wait, TimeProvider? clock = null)
{
    private readonly Lock gate = new();

    internal static bool IsTransient(int? error) =>
        error is unchecked((int)0xC0262582) or unchecked((int)0xC0262583);

    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private readonly Dictionary<string, (long Start, int Seconds, int Error)> failures = [];

    internal Reading[] ReadBatch(string source, IEnumerable<byte> codes, Func<byte, Reading> query)
    {
        List<Reading> values = [];
        foreach (byte code in codes.Order())
        {
            // Yield the shared bus between features, including during a cold full scan.
            lock (gate)
            {
                if (failures.TryGetValue(source, out var prior) &&
                    time.GetElapsedTime(prior.Start) < TimeSpan.FromSeconds(prior.Seconds))
                {
                    values.Add(new(code, null, null) { Error = prior.Error });
                    continue;
                }
                var result = Read(() => query(code));
                values.Add(result);
                if (!IsTransient(result.Error)) failures.Remove(source);
                else
                {
                    // One unavailable feature should not hide the whole menu.
                    int seconds = prior.Error == 0 ? 0 : Math.Clamp(prior.Seconds * 2, 1, 30);
                    failures[source] = (time.GetTimestamp(), seconds, result.Error!.Value);
                }
            }
        }
        return [.. values];
    }

    internal Reading Read(Func<Reading> query)
    {
        lock (gate)
        {
            wait(60);
            var result = query();
            if (!IsTransient(result.Error)) return result;
            wait(80);
            result = query();
            if (!IsTransient(result.Error)) return result;
            wait(150);
            return query();
        }
    }

    internal void ChangeTopology(Action change)
    {
        lock (gate)
        {
            wait(60);
            change();
            wait(4500);
        }
    }

    internal Reading? WriteAndVerify(Func<bool> write, Func<Reading> verify, int settleMs = 100)
    {
        lock (gate)
        {
            wait(60);
            if (!write()) return null;
            // Verification is decisive. Neither the SET nor its GET may be retried.
            wait(settleMs);
            return verify();
        }
    }
}
