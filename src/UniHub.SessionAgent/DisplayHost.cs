using System.Diagnostics;
using System.Security.Principal;
using UniHub.Ipc;
using UniHub.Shared;
using UniHub.Transport;

namespace UniHub.SessionAgent;

// The snapshot and monotonic timer belong to the resident agent, never a pipe connection.
internal sealed class DisplayHost(IDisplayPreview display, Func<bool> unlocked) : IDisposable
{
    private readonly Lock sync = new();
    private Guid owner;

    internal PreviewReply Execute(PreviewRequest request)
    {
        lock (sync)
        {
            if (display.Deadline == null && !display.RollbackFailed) owner = default;
            if (request.Owner == Guid.Empty || owner != default && owner != request.Owner)
                return new(false, null, false);
            bool accepted = false;
            try
            {
                switch (request.Action)
                {
                    case PreviewAction.Status:
                        accepted = true;
                        break;
                    case PreviewAction.Begin when request.Layout is { } layout && unlocked():
                        var top = display.Read();
                        if (layout.Screens.Count != top.Outputs.Length ||
                            layout.Screens.GetValueOrDefault(layout.Primary)?.Enabled != true ||
                            top.Outputs.Any(o => !layout.Screens.TryGetValue(o.Id, out var s) ||
                                s.Hdr && (!o.HdrSupported || !s.Enabled))) break;
                        owner = request.Owner;
                        display.Preview(layout);
                        accepted = true;
                        break;
                    case PreviewAction.Confirm when owner == request.Owner && unlocked():
                        accepted = display.Confirm();
                        break;
                    case PreviewAction.Restore:
                        display.Rollback();
                        accepted = display.Deadline == null && !display.RollbackFailed;
                        break;
                }
            }
            catch (Exception) { accepted = false; }
            return new(accepted, display.Deadline, display.RollbackFailed);
        }
    }

    internal async Task Serve(Stream pipe, CancellationToken token)
    {
        var request = await Frames.ReadAsync<PreviewRequest>(pipe, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var reply = Execute(request);
        await Frames.WriteAsync(pipe, reply, token).ConfigureAwait(false);
    }

    internal async Task Listen(CancellationToken token)
    {
        using var identity = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        var sid = LocalPipe.LogonSid(identity);
        var host = Path.Combine(AppContext.BaseDirectory, "UniHub.Host.exe");
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var pipe = LocalPipe.Listen(PreviewRequest.PipeName, sid, true);
                await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
                if (!LocalPipe.Matches(pipe, process.SessionId, host)) continue;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(8));
                await Serve(pipe, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (Exception e) when (e is IOException or InvalidDataException or OperationCanceledException or
                UnauthorizedAccessException or System.ComponentModel.Win32Exception or System.Text.Json.JsonException)
            {
                // A disconnected Host must not dispose or reset the active preview.
                await Task.Delay(100, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    public void Dispose()
    {
        lock (sync) display.Dispose();
    }
}
