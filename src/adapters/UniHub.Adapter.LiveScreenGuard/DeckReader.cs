using System.Diagnostics;
using UniHub.Host.Inventory;

namespace UniHub.Adapter.LiveScreenGuard;

public enum DeckAction { SwitchScene, DarkRoom, SwitchDefaultAudio, RestoreAutoCooling }

/// <summary>One instance per authorized interactive session. Targets stay in the host's binding table.</summary>
public sealed class DeckMap
{
    private readonly Dictionary<byte, DeckAction> bindings = [];
    private readonly HashSet<byte> held = [];

    public void Bind(byte index, DeckAction action)
    {
        if (index >= DeckCodec.KeyCount || !Enum.IsDefined(action)) throw new ArgumentOutOfRangeException();
        bindings[index] = action;
    }

    public void Revoke()
    {
        bindings.Clear();
        held.Clear();
    }

    // Single consumer. The host must re-resolve and authorize the action before execution.
    public DeckAction? Resolve(DeckKey key)
    {
        if (!key.Down)
        {
            held.Remove(key.Index);
            return null;
        }
        return bindings.TryGetValue(key.Index, out var action) && held.Add(key.Index) ? action : null;
    }
}

public enum DeckAvailability { NotFound, VendorActive, BusyOrDenied, Ambiguous, SharedRead }

public sealed class DeckReader : IDisposable
{
    private readonly FileStream stream;
    private DeckReader(FileStream stream) => this.stream = stream;

    // WindowsHid.Scan verifies the device tree before invoking this callback. Do not
    // accept a caller-supplied path, keyboard collection or generic Rockchip interface.
    internal static bool CanRead(string path, Endpoint endpoint) =>
        WindowsHid.Candidate(path, out var vid, out var pid, out var mi) &&
        (vid, pid, mi) == (0x2207, 0x0019, 0) &&
        endpoint == new Endpoint(0x2207, 0x0019, 0, 12, 1, 1025, 1025, 0);

    public static DeckAvailability TryOpen(out DeckReader? reader)
    {
        reader = null;
        var vendors = Process.GetProcessesByName("UlanziDeck");
        foreach (var process in vendors) process.Dispose();
        if (vendors.Length != 0) return DeckAvailability.VendorActive;
        FileStream? opened = null;
        int matches = 0;
        try
        {
            WindowsHid.Scan((path, endpoint) =>
            {
                if (!CanRead(path, endpoint) || ++matches != 1) return;
                opened = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite,
                    bufferSize: 1, useAsync: true);
            });
            if (matches == 0) return DeckAvailability.NotFound;
            if (matches != 1 || opened == null) return DeckAvailability.Ambiguous;
            reader = new DeckReader(opened);
            opened = null;
            return DeckAvailability.SharedRead;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return DeckAvailability.BusyOrDenied;
        }
        finally { opened?.Dispose(); }
    }

    public async Task<DeckKey?> ReadAsync(CancellationToken token)
    {
        var bytes = new byte[DeckCodec.ReportBytes];
        int length = await stream.ReadAsync(bytes, token);
        if (length != bytes.Length) throw new IOException("按键台已断开或报告不完整");
        return DeckCodec.TryKey(bytes, out var key) ? key : null;
    }

    public void Dispose() => stream.Dispose();
}
