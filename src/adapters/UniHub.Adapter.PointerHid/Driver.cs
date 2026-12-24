using System.Collections.Immutable;
using UniHub.Shared;
using UniHub.Transport;

namespace UniHub.Adapter.PointerHid;

// Compatibility seam for independent polling-rate replay. Never opens Windows HID.
internal interface IVerifiedSession : IReadOnlySource<PollingRate>, IDisposable
{
    void Write(SetPollingRate change);
}

public sealed partial class Driver : IDisposable
{
    private static readonly Lock Gate = new(); // serialize MI_03 requests, including read-only snapshots
    private readonly Func<(Endpoint[] Endpoints, ViperSession? Session)>? connect;
    private readonly Func<IReadOnlyList<Endpoint>>? scan;
    private readonly Func<Endpoint, IVerifiedSession>? open;
    private readonly ViperWriteLock rateLock;
    private readonly ViperWriteLock dpiLock;
    private IVerifiedSession? replay;
    private ViperSession? session;
    private bool replayLocked;
    private bool disposed;
    private bool paused;
    private Endpoint[] endpoints = [];

    public Driver() : this(FeatureProbe.Open, Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UniHub", "Viper")) { }

    internal Driver(Func<(Endpoint[], ViperSession?)> connect, string directory)
    {
        this.connect = connect;
        rateLock = new(directory, "polling");
        dpiLock = new(directory, "dpi");
        sleepLock = new(directory, "sleep");
        thresholdLock = new(directory, "threshold");
        indicatorLock = new(directory, "indicators");
    }

    internal Driver(Func<IReadOnlyList<Endpoint>> scan, Func<Endpoint, IVerifiedSession>? open)
        : this(FeatureProbe.Open, string.Empty)
    {
        connect = null;
        this.scan = scan;
        this.open = open;
    }

    public bool Locked => connect is null ? replayLocked : rateLock.Locked;
    public bool DpiLocked => dpiLock.Locked;
    public Health PollingHealth => Locked ? Health.Degraded : Health.Healthy;
    public Health DpiHealth => DpiLocked ? Health.Degraded : Health.Healthy;
    public Access Access { get; private set; } = Access.Read;
    public Access DpiAccess { get; private set; } = Access.Read;
    public PollingRate? Current { get; private set; }
    public DpiStage? CurrentDpi { get; private set; }
    public Battery? Battery { get; private set; }
    public Presence Presence { get; private set; }
    public ImmutableArray<Reading> Readings { get; private set; } = [];
    // Survives Release and radio sleep. Asked once per connection, by the full snapshot of an awake mouse.
    public string? Colorway { get; private set; }
    private bool identityRead;
    public ReceiverStatus? Receiver { get; private set; }
    private long receiverSample;
    private bool sleeping;

    private void PullSleepingReceiver(bool includeIndicators, ReceiverStatus? cached)
    {
        sleeping = true;
        if (includeIndicators)
        {
            if (cached?.Indicators == null || cached.Firmware == null || Environment.TickCount64 - receiverSample >= 30000)
            {
                Indicators = session!.ReadIndicators();
                Receiver = new(session.ReadReceiverFirmware(), null, false, null, Indicators);
                receiverSample = Environment.TickCount64;
            }
            else
            {
                Receiver = cached with { Connected = false, Quality = null };
                Indicators = cached.Indicators;
            }
        }
        Update();
    }

    // A manual Pull resumes ownership. Timer ticks must use Poll so Pause is sticky.
    public void Poll()
    {
        lock (Gate)
        {
            if (!paused && !disposed) Pull();
        }
    }

    public IReadOnlyList<Endpoint> Pull() => Pull(includeIndicators: false);

    public IReadOnlyList<Endpoint> Pull(bool includeIndicators)
    {
        lock (Gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var previousPath = session?.ReceiverPath;
            var cached = Receiver;
            Release();
            paused = false;
            try
            {
                if (connect is null) return PullReplay();
                (endpoints, session) = connect();
                Presence = Probe.Classify(endpoints);
                if (endpoints.Length == 0) (identityRead, Colorway) = (false, null);
                if (session is null) return endpoints;
                var candidates = endpoints.Where(e => Probe.Matches(e) && e.Interface == 3).ToArray();
                if (candidates.Length != 1)
                {
                    session.Dispose();
                    session = null;
                    return endpoints;
                }
                bool wireless = session.UseV4Reports && candidates[0].Pid == 0xE6;
                bool knownReceiver = wireless && endpoints.Length == 2 && endpoints.Any(e =>
                    e is { Pid: 0xE6, Interface: 4 } && Probe.Matches(e));
                var sameReceiver = previousPath != null && session.ReceiverPath == previousPath ? cached : null;
                if (knownReceiver && session.ReadLink() == false)
                {
                    PullSleepingReceiver(includeIndicators, sameReceiver);
                    return endpoints;
                }
                foreach (var q in Enum.GetValues<Query>())
                {
                    if (session.UseV4Reports && q == Query.GetPollRate) continue;
                    var reading = session.Get(q);
                    Readings = Readings.Add(reading);
                    // Older collections may not implement B8. A missing or unrelated first
                    // reply gives no evidence about the link and cannot authorize more queries.
                    if (wireless && q == Query.GetFirmwareVersion && reading.Status == null) return endpoints;
                    if (wireless && reading.Status is 0 or 4)
                    {
                        PullSleepingReceiver(includeIndicators && knownReceiver, sameReceiver);
                        return endpoints;
                    }
                }
                if (session.UseV4Reports)
                {
                    Stages = session.ReadStages();
                    if (!session.TimedOut) SleepSeconds = session.ReadSleep();
                    if (!session.TimedOut) LowBatteryPercent = session.ReadThreshold();
                    if (includeIndicators && wireless &&
                        (knownReceiver || (Stages != null && !session.TimedOut && Readings.All(r => r.Status == 2))))
                        Indicators = session.ReadIndicators();
                    if (includeIndicators && !identityRead && Stages != null && !session.TimedOut && Readings.All(r => r.Status == 2))
                    {
                        identityRead = true;
                        Colorway = session.ReadColorway();
                    }
                }
                Update();
                return endpoints;
            }
            catch
            {
                Release();
                paused = false;
                throw;
            }
        }
    }

    private void Update()
    {
        IndicatorAccess = Indicators.HasValue && !indicatorLock.Locked ? Access.ReadWrite : Access.Read;
        if (sleeping)
        {
            Presence = Probe.Classify(endpoints, WirelessState.Sleeping);
            return;
        }
        int? Value(Query q) => Readings.First(r => r.Query == q).Value;
        Battery = Value(Query.GetBatteryLevel) is int percent && Value(Query.GetChargingStatus) is int charging
            ? new(percent, charging == 1) : null;
        var dpi = Readings.First(r => r.Query == Query.GetDpiXY);
        CurrentDpi = Stages is { } table ? table.Stages[table.ActiveIndex] :
            dpi is { Value: int x, Second: int y } ? new(x, y) : null;
        Current = Value(Query.GetPollRate2) is int hz
            ? new(hz, [.. Codec.Rates], endpoints.Any(e => e is { Interface: 3, Pid: 0xE5 }) ? "USB" : "2.4 GHz") : null;
        bool awake = (CurrentDpi.HasValue || Current is not null) && endpoints.Any(e => e is { Interface: 3, Pid: 0xE6 });
        Presence = Probe.Classify(endpoints, awake ? WirelessState.Awake : WirelessState.Unknown);
        bool ready = session?.UseV4Reports != true || (!session.TimedOut && !Readings.Any(r => r.Status == 4));
        DpiAccess = ready && CurrentDpi.HasValue && !DpiLocked &&
            (session?.UseV4Reports != true || Stages != null) ? Access.ReadWrite : Access.Read;
        Access = ready && Current is not null && !Locked ? Access.ReadWrite : Access.Read;
        ThresholdAccess = ready && LowBatteryPercent.HasValue && !thresholdLock.Locked ? Access.ReadWrite : Access.Read;
        SleepAccess = ready && SleepSeconds.HasValue && !sleepLock.Locked ? Access.ReadWrite : Access.Read;
    }

    public Outcome WriteDpiXY(int x, int y)
    {
        lock (Gate)
        {
            if (DpiAccess != Access.ReadWrite || DpiLocked) return Outcome.Locked;
            if (!Codec.ValidDpi(new(x, y))) return Outcome.Invalid;
            if (Stages is { } table)
                return WriteStages(table with { Stages = table.Stages.SetItem(table.ActiveIndex, new(x, y)) });
            return Apply(Query.GetDpiXY, dpiLock, x, y);
        }
    }

    public Outcome Write(SetPollingRate change)
    {
        lock (Gate)
        {
            if (Locked || Access != Access.ReadWrite) return Outcome.Locked;
            if (!Codec.Rates.Contains(change.Hz)) return Outcome.Invalid;
            if (replay is not null) return WriteReplay(change);
            return Apply(Query.GetPollRate2, rateLock, change.Hz, null);
        }
    }

    private Outcome Apply(Query query, ViperWriteLock fault, int first, int? second)
    {
        if (session is null || paused) return Outcome.Locked;
        int index = Readings.IndexOf(Readings.First(r => r.Query == query));
        Access = DpiAccess = SleepAccess = ThresholdAccess = IndicatorAccess = Access.Read;
        try
        {
            var (outcome, actual) = session.Apply(Readings[index], fault, first, second);
            if (actual.Value is null)
            {
                // Link loss invalidates earlier telemetry and permissions until the next poll.
                Release();
                paused = false;
                return outcome;
            }
            Readings = Readings.SetItem(index, actual);
            Update();
            if (outcome == Outcome.Locked) Access = DpiAccess = SleepAccess = ThresholdAccess = IndicatorAccess = Access.Read;
            return outcome;
        }
        catch
        {
            Release();
            paused = false;
            throw;
        }
        finally { fault.End(); }
    }

    public void Pause() => Release();

    public void Release()
    {
        lock (Gate)
        {
            paused = true;
            Access = DpiAccess = SleepAccess = ThresholdAccess = IndicatorAccess = Access.Read;
            baseline = LastEdit = null;
            Indicators = null;
            Receiver = null;
            sleeping = false;
            Stages = null;
            SleepSeconds = LowBatteryPercent = null;
            Current = null;
            CurrentDpi = null;
            Battery = null;
            Readings = [];
            Presence = default;
            endpoints = [];
            session?.Dispose();
            session = null;
            replay?.Dispose();
            replay = null;
        }
    }

    public void Dispose()
    {
        lock (Gate)
        {
            disposed = true;
            Release();
        }
    }

    private Endpoint[] PullReplay()
    {
        var devices = scan!().Where(Probe.Matches).ToArray();
        var candidates = devices.Where(e => e.Interface == 3).ToArray();
        if (open is not null && candidates.Length == 1)
        {
            replay = open(candidates[0]);
            Current = replay.Read();
        }
        return devices;
    }

    internal bool ConfirmIndependentReadback(SetPollingRate expected)
    {
        lock (Gate)
        {
            bool match = !replayLocked && replay is not null && Codec.Rates.Contains(expected.Hz)
                && Current?.Hz == expected.Hz;
            Access = match ? Access.ReadWrite : Access.Read;
            return match;
        }
    }

    private Outcome WriteReplay(SetPollingRate change)
    {
        Access = Access.Read;
        replayLocked = true;
        Current = null;
        replay!.Write(change);
        Current = replay.Read();
        if (Current?.Hz != change.Hz) return Outcome.ReadbackMismatch;
        replayLocked = false;
        Access = Access.ReadWrite;
        return Outcome.Applied;
    }
}
