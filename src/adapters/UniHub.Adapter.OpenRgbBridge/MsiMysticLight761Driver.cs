using System.ComponentModel;
using UniHub.Shared;

namespace UniHub.Adapter.OpenRgbBridge;

public sealed class MsiMysticLight761Driver : IDisposable
{
    private readonly Func<IMsiFeature> open;
    private readonly Func<bool> stopLedKeeper;
    private readonly Func<bool> ledKeeperPresent;
    private readonly Lock gate = new();
    private IMsiFeature? device;
    private byte[]? baseline, expected;
    private bool paused, maintenance, disposed, sharingViolation;
    public const string Busy = "检测到 LEDKeeper2.exe 占用主板灯控句柄，退出 MSI Center 灯光进程后点「重试」即可接管";
    public Access Access { get; private set; } = Access.Read;
    public Health Health { get; private set; }
    public string? Notice { get; private set; }
    public IReadOnlyList<MsiLight> Current { get; private set; } = [];
    public bool CanRestore => Access == Access.ReadWrite && baseline != null &&
        !baseline.AsSpan().SequenceEqual(expected);

    public MsiMysticLight761Driver() : this(() => new MsiFeature(), null, LedKeeper.Present) { }
    internal MsiMysticLight761Driver(Func<IMsiFeature> open, Func<bool>? stopLedKeeper = null,
        Func<bool>? ledKeeperPresent = null)
    {
        this.open = open;
        this.stopLedKeeper = stopLedKeeper ?? (() => false);
        this.ledKeeperPresent = ledKeeperPresent ?? (() => true);
    }

    public bool CanTakeOver
    {
        get { lock (gate) return sharingViolation && !disposed && !maintenance && !paused && Health == Health.Healthy; }
    }

    // Bind only to the explicit "结束冲突灯光进程并接管" action. A regular retry never stops a process.
    public bool TakeOver(bool userConfirmed)
    {
        lock (gate)
        {
            if (!userConfirmed || !CanTakeOver) return false;
            Pull();
            if (!CanTakeOver) return Access == Access.ReadWrite;
            try
            {
                if (!stopLedKeeper())
                {
                    Notice = "未能确认或结束当前会话的 MSI 灯光进程，保持只读";
                    return false;
                }
            }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException or UnauthorizedAccessException)
            {
                Notice = "无法结束 LEDKeeper2.exe，请从 MSI Center 退出灯效后重试";
                return false;
            }
            Close();
            return Pull() && Access == Access.ReadWrite;
        }
    }

    public bool Pull()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (paused || maintenance) return false;
            sharingViolation = false;
            Access = Access.Read;
            try
            {
                device ??= open();
                var data = device.Read();
                Current = MsiConfig.Decode(data);
                if (expected != null && !data.AsSpan().SequenceEqual(expected))
                    return Fail("外部灯光配置已变化，已停止接管");
                baseline ??= [.. data];
                expected = [.. data];
                if (Health == Health.Degraded) return true;
                if (Current.Any(z => z.Mode is MsiMode.Direct or MsiMode.Audio))
                    Notice = "实时灯效无法从配置恢复，仅可读取";
                else if (!device.AcquireWriter())
                {
                    sharingViolation = device.SharingViolation && ledKeeperPresent();
                    Notice = sharingViolation ? Busy : "主板灯控写入句柄不可用，保持只读";
                }
                else
                {
                    Access = Access.ReadWrite;
                    Notice = null;
                }
                return true;
            }
            catch (Exception e) when (e is Win32Exception or IOException or InvalidDataException)
            {
                Close();
                sharingViolation = e is Win32Exception { NativeErrorCode: 32 } && ledKeeperPresent();
                Notice = sharingViolation ? Busy : $"MSI 灯控读取失败 · {e.Message}";
                return false;
            }
        }
    }

    public Outcome SetColor(uint rgb, MsiZone? zone = null) => SetMode(MsiMode.Static, rgb, zone);
    public Outcome Blackout() => SetColor(0);
    public Outcome Restore() => Apply(null);
    public Outcome SetMode(MsiMode mode, uint rgb = 0, MsiZone? zone = null) =>
        Apply(data => MsiConfig.Patch(data, zone, mode, rgb));

    private Outcome Apply(Func<byte[], byte[]>? patch)
    {
        lock (gate)
        {
            if (Access != Access.ReadWrite || baseline == null || device == null || expected == null)
                return Outcome.Locked;
            try
            {
                var current = device.Read();
                if (!current.AsSpan().SequenceEqual(expected))
                {
                    Fail("外部配置已变化，拒绝覆盖");
                    return Outcome.Locked;
                }
                byte[] next = patch == null ? [.. baseline] : patch(current);
                if (current.AsSpan().SequenceEqual(next)) return Outcome.Applied;
                Access = Access.Read;
                Health = Health.Degraded;
                device.Send(next);
                var actual = device.Read();
                if (!actual.AsSpan().SequenceEqual(next))
                {
                    var offset = actual.AsSpan().CommonPrefixLength(next);
                    string detail = offset < Math.Min(actual.Length, next.Length)
                        ? $"字节 {offset} 目标 0x{next[offset]:X2}，实际 0x{actual[offset]:X2}"
                        : $"目标 {next.Length} B，实际 {actual.Length} B";
                    Fail($"MSI 配置回读失配 · {detail}，已锁定只读");
                    return Outcome.ReadbackMismatch;
                }
                Current = MsiConfig.Decode(actual);
                expected = [.. actual];
                Health = Health.Healthy;
                Access = Access.ReadWrite;
                return Outcome.Applied;
            }
            catch (ArgumentException) when (Health == Health.Healthy) { return Outcome.Invalid; }
            catch (Exception e) when (e is Win32Exception or IOException or InvalidDataException)
            {
                bool sent = Health == Health.Degraded;
                Fail($"MSI 灯控通信失败 · {e.Message}");
                return sent ? Outcome.ReadbackMismatch : Outcome.Disconnected;
            }
        }
    }

    private bool Fail(string reason)
    {
        Health = Health.Degraded;
        Notice = reason;
        Close();
        return false;
    }

    private void Close()
    {
        sharingViolation = false;
        Access = Access.Read;
        expected = baseline = null;
        Current = [];
        device?.Dispose();
        device = null;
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
