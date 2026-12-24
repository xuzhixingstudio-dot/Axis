using UniHub.Shared;

namespace UniHub.Adapter.PointerHid;

public enum ViperSetting { Dpi, PollingRate, Sleep, Threshold, Indicators }

public sealed partial class Driver
{
    private readonly ViperWriteLock sleepLock, thresholdLock, indicatorLock;
    public DongleIndicators? Indicators { get; private set; }
    public Access IndicatorAccess { get; private set; } = Access.Read;
    public Access ThresholdAccess { get; private set; } = Access.Read;
    public Health ThresholdHealth => thresholdLock.Locked ? Health.Degraded : Health.Healthy;
    public Health IndicatorHealth => indicatorLock.Locked ? Health.Degraded : Health.Healthy;

    public Outcome WriteThreshold(int percent)
    {
        lock (Gate)
        {
            if (session == null || ThresholdAccess != Access.ReadWrite || thresholdLock.Locked) return Outcome.Locked;
            if (percent is < 5 or > 100) return Outcome.Invalid;
            return Change(thresholdLock, () => session.ApplyThreshold(LowBatteryPercent, percent, thresholdLock),
                value => LowBatteryPercent = value);
        }
    }

    public Outcome WriteIndicators(DongleIndicators modes)
    {
        lock (Gate)
        {
            if (session == null || IndicatorAccess != Access.ReadWrite || indicatorLock.Locked) return Outcome.Locked;
            if (!Enum.IsDefined(modes.First) || !Enum.IsDefined(modes.Second) || !Enum.IsDefined(modes.Third))
                return Outcome.Invalid;
            return Change(indicatorLock, () => session.ApplyIndicators(Indicators, modes, indicatorLock),
                value =>
                {
                    Indicators = value;
                    if (Receiver != null) Receiver = Receiver with { Indicators = value };
                });
        }
    }

    public DpiTable? Stages { get; private set; }
    public int? SleepSeconds { get; private set; }
    public int? LowBatteryPercent { get; private set; }
    public Access SleepAccess { get; private set; } = Access.Read;
    public Health SleepHealth => sleepLock.Locked ? Health.Degraded : Health.Healthy;

    public Outcome WriteSleep(int seconds)
    {
        lock (Gate)
        {
            if (session is null || SleepAccess != Access.ReadWrite || sleepLock.Locked) return Outcome.Locked;
            if (!ViperV4.ValidSleep(seconds)) return Outcome.Invalid;
            return Change(sleepLock, () => session.ApplySleep(SleepSeconds, seconds, sleepLock),
                value => SleepSeconds = value);
        }
    }

    public Outcome WriteStages(DpiTable target)
    {
        lock (Gate)
        {
            if (session is null || Stages is null || DpiAccess != Access.ReadWrite || DpiLocked) return Outcome.Locked;
            if (!Codec.ValidTable(target)) return Outcome.Invalid;
            return Change(dpiLock, () => session.ApplyStages(Stages, target, dpiLock), value => Stages = value);
        }
    }

    private Outcome Change<T>(ViperWriteLock fault, Func<(Outcome, T)> apply, Action<T> store)
    {
        Access = DpiAccess = SleepAccess = ThresholdAccess = IndicatorAccess = Access.Read;
        try
        {
            var (outcome, actual) = apply();
            if (actual is null)
            {
                Release();
                paused = false;
                return outcome;
            }
            store(actual);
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

    // A user-requested diagnostic never resends the failed SET. Require two fresh,
    // stable GETs matching the currently displayed value on the same handle.
    public bool Recheck(ViperSetting setting)
    {
        lock (Gate)
        {
            if (paused || session is not { UseV4Reports: true } live) return false;
            if (setting != ViperSetting.Indicators && (live.TimedOut || Readings.Any(r => r.Status == 4)))
                return false;
            bool recovered = setting switch
            {
                ViperSetting.Threshold when LowBatteryPercent is int percent =>
                    thresholdLock.Recheck(() => live.ReadThreshold() == percent && live.ReadThreshold() == percent),
                ViperSetting.Indicators when Indicators is { } modes =>
                    indicatorLock.Recheck(() => live.ReadIndicators() == modes && live.ReadIndicators() == modes),
                ViperSetting.Sleep when SleepSeconds is int seconds =>
                    sleepLock.Recheck(() => live.ReadSleep() == seconds && live.ReadSleep() == seconds),
                ViperSetting.Dpi when Stages is { } table =>
                    dpiLock.Recheck(() => live.ReadStages() is { } a && ViperV4.Same(table, a)
                        && live.ReadStages() is { } b && ViperV4.Same(table, b)),
                ViperSetting.PollingRate when Current is { } rate =>
                    rateLock.Recheck(() => live.Get(Query.GetPollRate2).Value == rate.Hz
                        && live.Get(Query.GetPollRate2).Value == rate.Hz),
                _ => false
            };
            if (recovered) Update();
            return recovered;
        }
    }
}
