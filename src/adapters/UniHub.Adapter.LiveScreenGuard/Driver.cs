using UniHub.Shared;

namespace UniHub.Adapter.LiveScreenGuard;

public sealed class Driver
{
    public const int QueueDepth = 2;
    private readonly Queue<byte[]> frames = new(QueueDepth);
    private readonly Lock gate = new();
    private readonly TimeProvider clock;
    private readonly TimeSpan interval;
    private byte[]? displayed;
    private long? lastRender;
    private int buffered;
    private bool sleeping;

    public Access Access => Access.Read;
    public int MaxFps { get; }
    public bool IsBlack { get { lock (gate) return sleeping; } }
    public int BufferedBytes { get { lock (gate) return buffered; } }

    // A black pixel fills the preview while asleep. Wake with an empty surface, never the previous image.
    public ReadOnlySpan<byte> PreviewRgb24
    {
        get
        {
            lock (gate)
            {
                if (sleeping) return "\0\0\0"u8;
                return displayed is null ? [] : displayed.AsSpan(Codec.HeaderSize);
            }
        }
    }

    public Driver(ushort vendor, ushort product, TimeProvider? timeProvider = null)
    {
        MaxFps = Probe.Identify(vendor, product) == ScreenKind.DynamicDashboardIII ? 2 : 15;
        interval = TimeSpan.FromTicks((TimeSpan.TicksPerSecond + MaxFps - 1) / MaxFps);
        clock = timeProvider ?? TimeProvider.System;
    }

    public void SetSession(bool competitive, bool locked, bool suspended = false)
    {
        lock (gate)
        {
            sleeping = competitive || locked || suspended;
            if (!sleeping) return;
            frames.Clear();
            displayed = null;
            buffered = 0;
        }
    }

    // A large frame may leave too little room for the next one. Release it after presentation.
    public void ReleasePreview()
    {
        lock (gate)
        {
            buffered -= displayed?.Length ?? 0;
            displayed = null;
        }
    }

    // Queue<T> uses a circular buffer. Drop the incoming frame before copying or allocating.
    public bool TryEnqueue(Command command, ushort width, ushort height, ReadOnlySpan<byte> rgb24)
    {
        int size = Codec.Size(command, width, height, rgb24.Length);
        lock (gate)
        {
            if (sleeping || frames.Count == QueueDepth || size > Codec.MaxBufferedBytes - buffered)
                return false;
            frames.Enqueue(Codec.Encode(command, width, height, rgb24));
            buffered += size;
            return true;
        }
    }

    // The displayed frame and both queue slots share a single byte budget.
    public bool TryRender(out ushort width, out ushort height)
    {
        lock (gate)
        {
            width = height = 0;
            long now = clock.GetTimestamp();
            if (sleeping || frames.Count == 0 ||
                (lastRender is long previous && clock.GetElapsedTime(previous, now) < interval))
                return false;
            buffered -= displayed?.Length ?? 0;
            displayed = frames.Dequeue();
            Codec.Decode(displayed, out width, out height);
            lastRender = now;
            return true;
        }
    }
}
