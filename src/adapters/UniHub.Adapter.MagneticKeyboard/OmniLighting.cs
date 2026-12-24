using UniHub.Shared;
#if WINDOWS
using Windows.Devices.Enumeration;
using Windows.Devices.Lights;
using Windows.UI;
#endif

namespace UniHub.Adapter.MagneticKeyboard;

public sealed record LampState(int LampCount, bool IsAvailable, bool IsEnabled, string LampArrayKind, bool IsConnected)
{
    internal bool Eligible => IsConnected && IsAvailable && LampCount > 0;
}

internal interface IOmniLamp
{
    LampState Read();
    bool Enabled { set; }
    void SetColor(uint rgb);
}

public sealed class OmniLighting : IDisposable
{
    private const string Guidance = "请到 Windows 设置 → 个性化 → 动态光效 中开启后台/前台应用控制权";
    private readonly Lock gate = new();
    private IOmniLamp? lamp;
    private bool claimed;
    public bool Claimed => claimed;
    private bool maintenance;
    private bool disposed;
    private int generation;
    public LampState? Current { get; private set; }
    public Health Health { get; private set; }
    public Access Access => !maintenance && Health == Health.Healthy && Current is { Eligible: true }
        ? Access.ReadWrite : Access.Read;
    public string Notice { get; private set; } = "尚未连接";

    public static bool Matches(string id) =>
        !string.IsNullOrWhiteSpace(id) && !WindowsHid.Forbidden(id);

    public static bool IsOmni(string id) =>
        id.StartsWith(@"\\?\HID#VID_0B05&PID_1ACE&MI_04#", StringComparison.OrdinalIgnoreCase);

#if WINDOWS
    private sealed class WindowsLamp(LampArray device) : IOmniLamp
    {
        public LampState Read() => new(device.LampCount, device.IsAvailable, device.IsEnabled,
            device.LampArrayKind.ToString(), device.IsConnected);
        public bool Enabled { set => device.IsEnabled = value; }
        public void SetColor(uint rgb) => device.SetColor(Color.FromArgb(255,
            (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
    }

    public static async Task<string[]> DiscoverAsync(CancellationToken token)
    {
        var devices = await DeviceInformation.FindAllAsync(LampArray.GetDeviceSelector()).AsTask(token);
        return [.. devices.Where(d => d.IsEnabled && Matches(d.Id)).Select(d => d.Id).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    public Task<LampState?> PullDeviceAsync(string id, CancellationToken token) => PullAsync(async () =>
    {
        if (!Matches(id)) return null;
        var array = await LampArray.FromIdAsync(id).AsTask(token);
        return array is null ? null : new WindowsLamp(array);
    });

    public Task<LampState?> PullAsync(CancellationToken token = default) => PullAsync(async () =>
    {
        var devices = await DeviceInformation.FindAllAsync(LampArray.GetDeviceSelector()).AsTask(token);
        var matches = devices.Where(d => Matches(d.Id)).Take(2).ToArray();
        if (matches.Length != 1) return null;
        var array = await LampArray.FromIdAsync(matches[0].Id).AsTask(token);
        return array is null ? null : new WindowsLamp(array);
    });
#endif

    internal async Task<LampState?> PullAsync(Func<Task<IOmniLamp?>> open)
    {
        int attempt = 0;
        try
        {
            Task<IOmniLamp?> opening;
            lock (gate)
            {
                if (disposed || maintenance) return null;
                attempt = ++generation;
                if (lamp != null) return Refresh();
                opening = open();
            }
            var found = await opening.ConfigureAwait(false);
            lock (gate)
            {
                if (generation != attempt) return null;
                lamp = found;
                return Refresh();
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            lock (gate)
            {
                if (generation == attempt)
                {
                    Release();
                    Notice = Guidance;
                }
                return null;
            }
        }
    }

    private LampState? Refresh()
    {
        Current = lamp?.Read();
        Notice = Current switch
        {
            null or { IsConnected: false } => "未连接对应的动态光效设备",
            { IsAvailable: false } => Guidance,
            { LampCount: <= 0 } => "未检测到灯珠",
            _ when Health == Health.Degraded => "控制状态回读失败，已锁定只读",
            _ => "Windows 可用，仅能核实控制状态，无法回读物理灯色"
        };
        return Current;
    }

    public bool Blackout() => SetColor(0);

    public bool SetColor(uint rgb)
    {
        if (rgb > 0xFFFFFF) throw new ArgumentOutOfRangeException(nameof(rgb));
        lock (gate)
        {
            if (lamp is null || maintenance || disposed || Health == Health.Degraded) return false;
            try
            {
                if (Refresh() is not { Eligible: true }) return false;
                claimed = true;
                // Stage while disabled so re-enabling never flushes an old color first.
                lamp.SetColor(rgb);
                if (!Current!.IsEnabled) lamp.Enabled = true;
                if (Refresh() is { Eligible: true, IsEnabled: true }) return true;
            }
            catch (Exception) { Notice = Guidance; }
            Health = Health.Degraded;
            var reason = Notice;
            Release();
            Notice = reason + "。控制状态回读失败，已锁定只读";
            return false;
        }
    }

    public void SetMaintenance(bool locked)
    {
        lock (gate)
        {
            maintenance = locked;
            if (locked) Release();
        }
    }

    public void Pause() => Release();

    public void Release()
    {
        lock (gate)
        {
            generation++;
            Notice = "已释放，灯效由 Windows 仲裁";
            // LampArray has no Close or reset-to-default API. Stop sending and drop ownership.
            try
            {
                if (claimed && lamp != null)
                {
                    lamp.Enabled = false;
                    if (lamp.Read().IsEnabled)
                    {
                        Health = Health.Degraded;
                        Notice = "Windows 未确认停用灯光控制，已锁定只读";
                    }
                }
            }
            catch (Exception) { Health = Health.Degraded; Notice = "设备已断开或无法确认释放"; }
            lamp = null;
            claimed = false;
            Current = null;
        }
    }

    public void Dispose()
    {
        lock (gate) { disposed = true; Release(); }
    }
}
