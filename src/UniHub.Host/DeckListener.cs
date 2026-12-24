using System.Collections.Immutable;
using UniHub.Adapter.LiveScreenGuard;
using UniHub.SessionAgent;
using UniHub.Shared;
using UniHub.Transport;

namespace UniHub.Host;

// Bindings are authorized for this unlocked session only. No simulated keyboard input.
internal sealed class DeckListener
{
    internal IHubIpcClient? Client { get; set; }
    private volatile ImmutableDictionary<byte, DeckBinding> map = ImmutableDictionary<byte, DeckBinding>.Empty;
    private DeckReader? reader;
    private CancellationTokenSource? stop;
    private Task? listening;
    private volatile string connection = "未订阅";

    internal LivePeripheral Binding() => new("ulanzi", "ulanzi", Read, Apply, Release, Release);

    private Device Read(Device? source)
    {
        if (source == null) { Release(); throw new IOException(); }
        var device = source;
        if (!device.Connected || !LocalSession.Unlocked() || listening?.IsCompleted == true) Release();
        if (device.Connected && !map.IsEmpty && reader == null && LocalSession.Unlocked()) Subscribe();
        var state = new DeckControls(connection, [.. map.Values.OrderBy(b => b.Index)], 14);
        return device with { Capabilities = device.Capabilities.SetItem(state.Id, new(state, Access.ReadWrite)),
            Details = [connection, $"已绑定 {map.Count} / 14"] };
    }

    private Outcome Apply(Patch patch)
    {
        if (patch is not SetDeckBinding(var binding, var remove) || binding.Index >= 14 ||
            !Enum.IsDefined(binding.Operation) || !LocalSession.Unlocked()) return Outcome.Invalid;
        if (remove)
        {
            map = map.Remove(binding.Index);
            if (map.IsEmpty) Release();
            return Outcome.Applied;
        }
        if (binding.Operation == DeckOperation.SwitchScene &&
            binding.Target is not ("performance" or "balanced" or "day" or "night" or "quiet" or "competitive"))
            return Outcome.Invalid;
        if (binding.Operation == DeckOperation.SwitchDefaultAudio &&
            string.IsNullOrWhiteSpace(binding.Target)) return Outcome.Invalid;
        if (reader == null && !Subscribe()) return Outcome.Locked;
        map = map.SetItem(binding.Index, binding);
        return Outcome.Applied;
    }

    private bool Subscribe()
    {
        var result = DeckReader.TryOpen(out reader);
        connection = result.ToString();
        if (reader == null) return false;
        stop = new();
        listening = Listen(reader, stop.Token);
        return true;
    }

    private async Task Listen(DeckReader input, CancellationToken token)
    {
        HashSet<byte> held = [];
        try
        {
            while (!token.IsCancellationRequested)
            {
                var key = await input.ReadAsync(token).ConfigureAwait(false);
                if (key == null) continue;
                if (!key.Value.Down) { held.Remove(key.Value.Index); continue; }
                if (!held.Add(key.Value.Index) || !map.TryGetValue(key.Value.Index, out var binding) ||
                    !LocalSession.Unlocked() || Client is not { } client || token.IsCancellationRequested) continue;
                HubCommand[] commands = binding.Operation switch
                {
                    DeckOperation.SwitchScene => [new ApplyScene(binding.Target!)],
                    DeckOperation.DarkRoom => [new ApplyScene("night")],
                    DeckOperation.SwitchDefaultAudio => [new Write("audio", new PatchEndpoint(binding.Target!, MakeDefault: true))],
                    DeckOperation.RestoreAutoCooling => [new Write("gpu", new RestoreAuto()), new Write("board", new RestoreAuto())],
                    _ => []
                };
                foreach (var command in commands)
                {
                    if (!LocalSession.Unlocked() || token.IsCancellationRequested) return;
                    var result = await client.ExecuteAsync(command, token).ConfigureAwait(false);
                    connection = $"SharedRead · {binding.Index + 1} · {result.Outcome}";
                }
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or ObjectDisposedException or UnauthorizedAccessException)
        {
            if (!token.IsCancellationRequested) connection = "已断开，等待重连";
        }
        finally { input.Dispose(); }
    }

    private void Release()
    {
        stop?.Cancel();
        stop?.Dispose();
        stop = null;
        reader?.Dispose();
        reader = null;
        listening = null;
        connection = "未订阅";
    }
}
