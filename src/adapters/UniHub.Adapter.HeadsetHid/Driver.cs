using UniHub.Shared;
using UniHub.Transport;

namespace UniHub.Adapter.HeadsetHid;

internal interface IVerifiedSession : IReadOnlySource<Anc>, IDisposable
{
    void Write(SetAnc change);
}

public sealed class Driver : IDisposable
{
    private readonly Func<IReadOnlyList<Endpoint>> scan;
    private readonly Func<Endpoint, IVerifiedSession>? open;
    private IVerifiedSession? session;
    private readonly Lock gate = new();
    private bool disposed, paused, maintenance;
    private CapabilityId fault;
    private bool includeTimer;
    private bool disconnected;

    public Driver() : this(WindowsHid.Scan, WindowsHid.Open) { }

    internal Driver(Func<IReadOnlyList<Endpoint>> scan, Func<Endpoint, IVerifiedSession>? open)
    {
        this.scan = scan;
        this.open = open;
    }

    public Access Access { get; private set; } = Access.Read;
    public AmbientSettings? Ambient => Status?.Anc != null && session is H9Session live ? live.Settings : null;
    public Access AmbientAccess => !Locked && Ambient != null ? Access.ReadWrite : Access.Read;
    public Access SidetoneAccess => !Locked && Status?.Sidetone != null ? Access.ReadWrite : Access.Read;
    public Access BalanceAccess => !Locked && Status?.GameChatRaw != null ? Access.ReadWrite : Access.Read;
    public Access TimerAccess => !Locked && Status?.AutoPowerOffMinutes != null ? Access.ReadWrite : Access.Read;
    public Anc? Current { get; private set; }
    public H9Status? Status { get; private set; }
    public bool Locked { get; private set; }
    public Health Health => Locked ? Health.Degraded : Health.Healthy;
    public string? Notice { get; private set; }

    public IReadOnlyList<Endpoint> Pull() => Pull(includeTimer: false);

    public IReadOnlyList<Endpoint> Pull(bool includeTimer)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            Close();
            if (paused || maintenance) return [];
            var endpoints = scan().Where(Probe.Matches).ToArray();
            if (endpoints.Length == 0) disconnected = true;
            if (open is null || endpoints.Length != 1) return endpoints;
            this.includeTimer = includeTimer;
            session = open(endpoints[0]);
            try
            {
                if (session is H9Session live)
                {
                    Status = live.Pull(includeTimer);
                    if (!Status.Connected)
                    {
                        // A timeout cannot clear a prior failed-write lock on the next good poll.
                        if (!live.ProbeUnanswered) disconnected = true;
                    }
                    else if (!Locked || disconnected && Field(Status, fault) != null)
                    {
                        Locked = false;
                        disconnected = false;
                    }
                    Current = Status.Anc;
                    if (!Locked && Current != null) Access = Access.ReadWrite;
                    if (!Locked) Notice = Status.Connected ? null : "接收器在线，耳机待开机";
                }
                else Current = session.Read();
            }
            catch
            {
                Close();
                throw;
            }
            return endpoints;
        }
    }

    private static int? Field(H9Status status, CapabilityId id) => id switch
    {
        CapabilityId.Anc => (int?)status.Anc?.Mode,
        CapabilityId.Sidetone => status.Sidetone,
        CapabilityId.AudioBalance => status.GameChatRaw,
        CapabilityId.PowerManagement => status.AutoPowerOffMinutes,
        _ => null
    };

    // A normal refresh does not count as a disconnect or replay a failed write.
    public bool Revalidate()
    {
        lock (gate)
        {
            if (!Locked || session is not H9Session live) return false;
            bool timer = includeTimer || fault == CapabilityId.PowerManagement;
            var first = live.Pull(timer);
            if (!first.Connected) return false;
            var block = live.Settings;
            var second = live.Pull(timer);
            if (fault == CapabilityId.Anc && (block == null || block != live.Settings)) return false;
            if (!first.Connected || !second.Connected || Field(first, fault) is not int value ||
                Field(second, fault) != value) return false;
            Status = second;
            Current = second.Anc;
            disconnected = false;
            Locked = false;
            Notice = null;
            Access = Current == null ? Access.Read : Access.ReadWrite;
            return true;
        }
    }

    internal bool ConfirmIndependentReadback(SetAnc expected)
    {
        lock (gate)
        {
            Access = !Locked && session != null && Enum.IsDefined(expected.Mode) && Current?.Mode == expected.Mode
                ? Access.ReadWrite : Access.Read;
            return Access == Access.ReadWrite;
        }
    }

    public Outcome Write(SetAnc change)
    {
        lock (gate)
        {
            if (session is null || Locked || Access != Access.ReadWrite) return Outcome.Locked;
            if (!Enum.IsDefined(change.Mode)) return Outcome.Invalid;
            if (session is H9Session) return SetAmbient(mode: change.Mode);
            return Apply(CapabilityId.Anc, change.Mode.ToString(), () =>
            {
                session.Write(change);
                Current = session.Read();
                return (Current.Mode == change.Mode, Current.Mode.ToString());
            });
        }
    }

    public Outcome SetAmbient(int? level = null, bool? voiceFocus = null, AncMode? mode = null)
    {
        if (level is < 1 or > 20 || mode.HasValue && !Enum.IsDefined(mode.Value) ||
            level == null && voiceFocus == null && mode == null) return Outcome.Invalid;
        lock (gate)
        {
            if (AmbientAccess != Access.ReadWrite || session is not H9Session live || Status is null)
                return Outcome.Locked;
            return Apply(CapabilityId.Anc, $"模式 {mode} 环境声 {level} 关注语音 {voiceFocus}", () =>
            {
                var target = live.WriteAmbient(mode, level, voiceFocus);
                var (actual, matches) = live.VerifyAnc();
                Current = actual;
                Status = Status with { Anc = actual };
                return (matches && target == live.Settings, live.Settings?.ToString() ?? "未知");
            });
        }
    }

    public Outcome SetSidetoneEnabled(bool enabled, int level = 1) =>
        enabled && level == 0 ? Outcome.Invalid : SetSidetone(enabled ? level : 0);

    public Outcome SetSidetone(int level) => level is < 0 or > 10
        ? Outcome.Invalid : SetLevel(CapabilityId.Sidetone, level);

    public Outcome SetBalance(int gameChat) => !Codec.IsBalanceValue(gameChat)
        ? Outcome.Invalid : SetLevel(CapabilityId.AudioBalance, gameChat);

    public Outcome SetAutoPowerOff(int minutes) => !Codec.IsTimerValue(minutes)
        ? Outcome.Invalid : SetLevel(CapabilityId.PowerManagement, minutes);

    private Outcome SetLevel(CapabilityId field, int value)
    {
        lock (gate)
        {
            if (Locked || session is not H9Session live || Status is not { Connected: true } before ||
                Field(before, field) == null) return Outcome.Locked;
            return Apply(field, value.ToString(), () =>
            {
                Status = field switch
                {
                    CapabilityId.Sidetone => before with { Sidetone = live.WriteSidetone(value) },
                    CapabilityId.AudioBalance => before with { GameChatRaw = live.WriteBalance(value) },
                    CapabilityId.PowerManagement => before with { AutoPowerOffMinutes = live.WriteTimer(value) },
                    _ => throw new ArgumentOutOfRangeException(nameof(field))
                };
                int? observed = Field(Status, field);
                return (observed == value, observed?.ToString() ?? "未知");
            });
        }
    }

    private Outcome Apply(CapabilityId field, string target, Func<(bool Matches, string Actual)> verify)
    {
        Access = Access.Read;
        Locked = true;
        fault = field;
        string actual = "未知";
        try
        {
            (bool matches, actual) = verify();
            if (!matches) return Outcome.ReadbackMismatch;
            Locked = false;
            Notice = null;
            Access = Current == null ? Access.Read : Access.ReadWrite;
            return Outcome.Applied;
        }
        catch (Exception e) when (e is IOException or InvalidDataException) { return Outcome.ReadbackMismatch; }
        finally
        {
            if (Locked)
            {
                Notice = $"{field} 写入或回读未确认，目标 {target}，实际 {actual}。请手动复验后重试或重连。";
                Current = null;
                Status = null;
            }
        }
    }

    private void Close()
    {
        Access = Access.Read;
        Current = null;
        Status = null;
        var old = session;
        session = null;
        old?.Dispose();
    }

    public void Pause() => Release();
    public void Release() { lock (gate) { paused = true; Close(); } }
    public void Resume() { lock (gate) if (!maintenance) paused = false; }
    public void SetMaintenance(bool value)
    {
        lock (gate)
        {
            maintenance = value;
            if (value) Release();
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            Close();
        }
    }
}
