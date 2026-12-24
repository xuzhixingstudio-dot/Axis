using UniHub.Shared;

namespace UniHub.Adapter.MagneticKeyboard;

public sealed record FalchionResult(Outcome Outcome, int Target, int? Actual)
{
    public string? Warning => Outcome == Outcome.Applied ? null :
        $"Falchion {Outcome}，目标 {Target}，实际 {Actual?.ToString() ?? "未知"}。" +
        (Outcome == Outcome.ReadbackMismatch ? "回显、配置块或设备状态核验失败。" : "") + "请刷新后手动重试。";
}

internal sealed partial class FalchionSession(Func<byte[], byte[]?> exchange, bool hardware = false)
{
    private byte[] Read(FalchionQuery query) => FalchionCodec.Validate(query, exchange(FalchionCodec.Get(query)));

    public FalchionStatus Pull()
    {
        var profile = Read(FalchionQuery.Profile);
        var before = FalchionCodec.Profile(profile);
        var reports = new Dictionary<FalchionQuery, byte[]> { [FalchionQuery.Profile] = profile };
        foreach (var query in Enum.GetValues<FalchionQuery>())
        {
            if (query == FalchionQuery.Profile ||
                before.Effect != 0 && query is FalchionQuery.StaticEffect or FalchionQuery.StaticAnalog) continue;
            reports.Add(query, Read(query));
        }
        if (before != FalchionCodec.Profile(Read(FalchionQuery.Profile)))
            throw new InvalidDataException("读取期间配置或灯效发生变化，请重新读取。");
        return FalchionCodec.Decode(reports);
    }

    // Keep the polling replay tests separate from the hardware allowlist.
    internal FalchionResult Apply(FalchionStatus baseline, FalchionQuery query, int target, bool confirmed) =>
        query switch
        {
            FalchionQuery.FnMode => Change(baseline, FalchionControl.FnMode, target, confirmed),
            FalchionQuery.PollingIndex => Change(baseline, FalchionControl.OfflinePolling, target, confirmed),
            _ => new(Outcome.Invalid, target, null)
        };

    internal FalchionResult Brightness(FalchionStatus baseline, int target, bool confirmed) =>
        Change(baseline, FalchionControl.Brightness, target, confirmed);

    private static FalchionWrite Encode(FalchionControl control, FalchionStatus baseline, int? target = null) => control switch
    {
        FalchionControl.Brightness => FalchionWrite.Static(baseline.Static! with { Brightness = target ?? baseline.Static.Brightness }),
        FalchionControl.Color => FalchionWrite.Static(baseline.Static! with { Color = (uint?)target ?? baseline.Static.Color }),
        FalchionControl.Actuation => FalchionWrite.Actuation(target / 100m ?? baseline.ActuationMm),
        FalchionControl.RapidSensitivity => FalchionWrite.RapidSensitivity(target / 100m ?? baseline.GlobalRapid.PressMm),
        FalchionControl.FnMode => FalchionWrite.Setting(FalchionQuery.FnMode, target ?? (baseline.FnMode ? 1 : 0)),
        FalchionControl.OfflinePolling => FalchionWrite.Setting(FalchionQuery.PollingIndex, target ?? baseline.PollingHz),
        _ => throw new ArgumentOutOfRangeException(nameof(control))
    };

    private static int Actual(FalchionControl control, byte[] reply) => control switch
    {
        FalchionControl.Brightness => reply[6],
        FalchionControl.Color => reply[10] << 16 | reply[11] << 8 | reply[12],
        FalchionControl.Actuation => reply[5] | reply[6] << 8,
        FalchionControl.RapidSensitivity => reply[8] | reply[9] << 8,
        FalchionControl.FnMode => FalchionCodec.Setting(FalchionQuery.FnMode, reply),
        FalchionControl.OfflinePolling => FalchionCodec.Setting(FalchionQuery.PollingIndex, reply),
        _ => throw new ArgumentOutOfRangeException(nameof(control))
    };

    internal static FalchionResult? Preflight(FalchionStatus baseline, FalchionControl control, int target, bool confirmed)
    {
        if (!confirmed) return new(Outcome.ConfirmationRequired, target, null);
        bool valid = control switch
        {
            FalchionControl.Brightness => target is >= 0 and <= 100,
            FalchionControl.Color => target is >= 0 and <= 0xFFFFFF,
            FalchionControl.Actuation => target is >= 10 and <= 350 &&
                target / 100m > baseline.TopDeadZoneMm && target / 100m <= 3.50m - baseline.BottomDeadZoneMm,
            FalchionControl.RapidSensitivity => target is >= 1 and <= 250,
            FalchionControl.FnMode => target is 0 or 1,
            FalchionControl.OfflinePolling => target is 1000 or 8000,
            _ => false
        };
        if (!valid) return new(Outcome.Invalid, target, null);
        if (baseline is not { Count: 6, Current: >= 1 and <= 6, Connection: 0, SoftwareMode: false } ||
            control is FalchionControl.Brightness or FalchionControl.Color && !Driver.SupportsStaticBrightness(baseline) ||
            control == FalchionControl.RapidSensitivity && !Driver.SupportsRapidSensitivity(baseline))
            return new(Outcome.Locked, target, null);
        return null;
    }

    private bool Ready(FalchionStatus baseline, FalchionControl control)
    {
        if (FalchionCodec.Profile(Read(FalchionQuery.Profile)) != (6, baseline.Current, baseline.Effect) ||
            Read(FalchionQuery.Connection)[5] != 0 || Read(FalchionQuery.SoftwareMode)[5] != 0) return false;
        return control switch
        {
            FalchionControl.Color or FalchionControl.Brightness =>
                Read(FalchionQuery.DynamicLighting)[5] == 0 && Read(FalchionQuery.StaticAnalog)[5] == 0,
            FalchionControl.Actuation => FalchionWrite.DeadZone(baseline.TopDeadZoneMm, baseline.BottomDeadZoneMm)
                .Matches(Read(FalchionQuery.DeadZone)),
            FalchionControl.RapidSensitivity => FalchionWrite.RapidTrigger(baseline.RapidTrigger)
                .Matches(Read(FalchionQuery.RapidTrigger)),
            _ => true
        };
    }

    internal FalchionResult Change(FalchionStatus baseline, FalchionControl control, int target, bool confirmed)
    {
        if (hardware && control == FalchionControl.OfflinePolling) return new(Outcome.Locked, target, null);
        if (Preflight(baseline, control, target, confirmed) is { } refusal) return refusal;
        bool attempted = false;
        int? actual = null;
        try
        {
            if (!Ready(baseline, control)) return new(Outcome.Locked, target, null);
            var write = Encode(control, baseline, target);
            var current = Read(write.Query);
            actual = Actual(control, current);
            // Verify every byte of the block that would be replaced, including reserved bytes.
            var original = Encode(control, baseline);
            if (!original.Matches(current)) return new(Outcome.Locked, target, actual);
            if (target == actual) return new(Outcome.Applied, target, actual);

            attempted = true;
            actual = null;
            byte[]? ack;
            try { ack = exchange(write.Request); }
            catch (Exception e) when (e is IOException or OperationCanceledException) { ack = null; }
            var reply = Read(write.Query);
            actual = Actual(control, reply);
            return new(write.Verified(ack, reply) && Ready(baseline, control)
                ? Outcome.Applied : Outcome.ReadbackMismatch, target, actual);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or OperationCanceledException
            or UnauthorizedAccessException or ArgumentOutOfRangeException)
        {
            return new(attempted ? Outcome.ReadbackMismatch : Outcome.Locked, target, actual);
        }
    }

    private static readonly Lock Gate = new();

    internal static T? WithDevice<T>(Func<FalchionSession, T?> read)
    {
        lock (Gate)
        {
            try
            {
                List<string> matches = [];
                WindowsHid.Scan((path, endpoint) => { if (Probe.ControlCandidate(endpoint)) matches.Add(path); });
                if (matches.Count != 1) return default;
                using var stream = new FileStream(matches[0], FileMode.Open, FileAccess.ReadWrite,
                    FileShare.ReadWrite, 1, FileOptions.Asynchronous);
                byte[]? Exchange(byte[] request)
                {
                    using var timeout = new CancellationTokenSource(750);
                    stream.WriteAsync(request, timeout.Token).AsTask().GetAwaiter().GetResult();
                    var response = new byte[65];
                    return stream.ReadAsync(response, timeout.Token).AsTask().GetAwaiter().GetResult() == response.Length
                        ? response : null;
                }
                return read(new FalchionSession(Exchange, hardware: true));
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or OperationCanceledException)
            { return default; }
        }
    }

    // Separate from Pull. An unanswered appearance query must never invalidate the settings snapshot.
    internal int? ReadColorId() => FalchionAppearance.Decode(exchange(FalchionAppearance.Get()));

    internal (int Count, int Current)? ReadProfile() => Codec.DecodeProfileStatus(Read(FalchionQuery.Profile));
}
