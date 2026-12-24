using UniHub.Shared;
using UniHub.Transport;

namespace UniHub.Adapter.GamepadHid;

// No hardware implementation in V1. Only an independently verified, device-specific
// protocol may supply this session. There is no raw-report write surface.
internal interface IVerifiedSession : IReadOnlySource<AdaptiveTrigger>, IDisposable
{
    void Write(SetTriggers change);
}

public sealed class Driver : IDisposable
{
    private readonly Func<IReadOnlyList<Endpoint>> scan;
    private readonly Func<Endpoint, IVerifiedSession>? open;
    private IVerifiedSession? session;
    private readonly Lock gate = new();
    private bool locked;
    private bool disposed;

    public Driver() : this(WindowsHid.Scan, null) { }

    internal Driver(Func<IReadOnlyList<Endpoint>> scan, Func<Endpoint, IVerifiedSession>? open)
    {
        this.scan = scan;
        this.open = open;
    }

    public Access Access { get; private set; } = Access.Read;
    public AdaptiveTrigger? Current { get; private set; }
    public bool Locked => locked;

    // Pull first. A reconnect always requires fresh independent verification.
    public IReadOnlyList<Endpoint> Pull()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            Release();
            var endpoints = scan().Where(Probe.Matches).ToArray();
            if (open is null || endpoints.Length != 1) return endpoints;
            session = open(endpoints[0]);
            try { Current = session.Read(); }
            catch
            {
                Release();
                throw;
            }
            return endpoints;
        }
    }

    private static bool Matches(AdaptiveTrigger actual, SetTriggers expected) =>
        actual.Left == expected.Left && actual.Right == expected.Right;

    private static bool Valid(SetTriggers change) => Enum.IsDefined(change.Left) && Enum.IsDefined(change.Right);

    internal bool ConfirmIndependentReadback(SetTriggers expected)
    {
        lock (gate)
        {
            if (locked || session is null || Current is null || !Valid(expected) || !Matches(Current, expected))
            {
                Access = Access.Read;
                return false;
            }
            Access = Access.ReadWrite;
            return true;
        }
    }

    public Outcome Write(SetTriggers change)
    {
        lock (gate)
        {
            if (session is null || locked || Access != Access.ReadWrite) return Outcome.Locked;
            if (!Valid(change)) return Outcome.Invalid;
            // Fail closed even if the transport throws, times out or disconnects.
            Access = Access.Read;
            locked = true;
            Current = null;
            session.Write(change);
            Current = session.Read();
            if (Current is null || !Matches(Current, change)) return Outcome.ReadbackMismatch;
            locked = false;
            Access = Access.ReadWrite;
            return Outcome.Applied;
        }
    }

    public void Pause() => Release();

    public void Release()
    {
        lock (gate)
        {
            Access = Access.Read;
            Current = null;
            var old = session;
            session = null;
            old?.Dispose();
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            Release();
        }
    }
}
