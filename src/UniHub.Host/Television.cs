using System.Text.Json;
using UniHub.Shared;
using UniHub.Transport;
using Tv = UniHub.Adapter.WebOsTv;

namespace UniHub.Host;

internal sealed class Television
{
    private readonly Tv.WebOsConfigStore store;
    private Tv.Settings? config;
    internal string? Mac => config?.Mac;
    private Tv.Driver? driver;
    private bool pairing;
    private Tv.AudioState? audio;
    private IReadOnlyList<Tv.ExternalInput>? inputs;
    private string status = "未配置 · 仅在指定私有 IP 后连接";

    internal static LivePeripheral Create(string? address, string? file = null) => new Television(address, file).Binding();

    internal LivePeripheral Binding(Dictionary<string, Func<Device, Patch, Device>>? readbacks = null)
    {
        if (readbacks != null) readbacks["tv"] = (prior, patch) =>
            patch is ControlScreen { Action: ScreenAction.Pair } ? Read(prior) : Project();
        return new("tv", "lg", Read, Apply, () => driver?.Release(), () => driver?.Dispose())
        {
            Configure = Configure,
            Recheck = id =>
            {
                if (id != CapabilityId.DisplayNetworkControl || config is not { Paired: true }) return false;
                Load(config);
                return driver!.PullAsync().GetAwaiter().GetResult() && driver.Access == Access.ReadWrite;
            }
        };
    }

    internal Television(string? address, string? file = null)
    {
        store = file == null ? new() : Tv.WebOsConfigStore.AtFile(file);
        try
        {
            if ((address == null ? store.Read() : new Tv.Settings(address)) is { } settings) Load(settings);
        }
        catch (Exception e) when (ConfigError(e)) { status = "配置无效 · 未连接"; }
    }

    static bool ConfigError(Exception e) => e is ArgumentException or FormatException or JsonException
        or IOException or InvalidDataException or UnauthorizedAccessException;

    private void Load(Tv.Settings settings)
    {
        driver?.Dispose();
        driver = new(settings);
        audio = null;
        inputs = null;
        config = settings;
        pairing = !settings.Paired;
        status = pairing ? "待配对 · 请在电视上确认" : "已配对";
    }

    private Outcome Configure(ConfigureScreen edit)
    {
        try
        {
            var next = config != null && config.Endpoint.Host == edit.Ip && config.Endpoint.Port == edit.Port
                ? config.WithMac(edit.Mac) : new Tv.Settings(edit.Ip, edit.Port, mac: edit.Mac);
            store.Save(next);
            Load(next);
            return Outcome.Applied;
        }
        catch (Exception e) when (ConfigError(e)) { return Outcome.Invalid; }
    }

    private Device Read(Device? prior)
    {
        if (driver != null)
        {
            driver.Resume();
            if (!pairing)
                status = driver.PullAsync().GetAwaiter().GetResult() && driver.Current is { } state
                    ? state.Power + (state.Hdmi is int hdmi ? $" · HDMI {hdmi}" : "")
                    : driver.Notice ?? "未连接";
        }
        return Project();
    }

    private Device Project()
    {
        if (driver?.Current is { } state)
            status = state.Power + (state.Hdmi is int hdmi ? $" · HDMI {hdmi}" : "");
        bool awake = driver?.Current?.Power is "Active" or "Screen Off";
        if (driver is { Health: Health.Degraded, Notice: { } notice }) status = notice;
        if (!awake) { audio = null; inputs = null; }
        bool wakeable = config is { Paired: true, Mac: not null };
        var control = new DisplayNetworkControl(status, pairing, driver?.Current?.Hdmi)
            { Volume = audio?.Volume, Muted = audio?.Muted,
                Inputs = [.. inputs?.Select(i => new ScreenInput(i.Id, i.Label, i.AppId)) ?? []], Ip = config?.Endpoint.Host, Port = config?.Endpoint.Port ?? 3001, Mac = config?.Mac };
        // Keep the setup form reachable via ConfigureScreen without advertising an online TV.
        // Only an explicit private address enables the Pair command, guarded separately in Apply.
        if (config == null)
            return HardwareReads.Device("tv", "lg", DeviceCategory.Display, status, "网络电视 · 未配置",
                new Slot(control, Access.Read)) with { FriendlyName = "添加网络电视", Connected = false };
        return HardwareReads.Device("tv", "lg", DeviceCategory.Display, status, "LG OLED TV · webOS",
            new Slot(control, pairing || wakeable ? Access.ReadWrite : driver?.Access ?? Access.Read, driver?.Health ?? Health.Healthy))
            with
            {
                FriendlyName = pairing ? "网络电视 · 待配对" : "LG webOS 电视",
                Connected = pairing || wakeable || driver?.Current != null
            };
    }

    private Outcome Apply(Patch patch)
    {
        if (driver == null || config == null || patch is not ControlScreen command) return Outcome.Locked;
        if (pairing)
        {
            if (command.Action != ScreenAction.Pair) return Outcome.Locked;
            try
            {
                if (driver.PairAndSaveAsync(store).GetAwaiter().GetResult() is not { } paired)
                {
                    status = "配对未完成 · 请检查授权与证书";
                    return Outcome.Unapproved;
                }
                Load(paired);
            }
            catch (Exception e) when (ConfigError(e)) { status = "配对配置未保存"; return Outcome.Invalid; }
            return Outcome.Applied;
        }
        try
        {
            if (command.Action == ScreenAction.Wake)
                return driver.SendWakeAsync().GetAwaiter().GetResult() ? Outcome.Applied : Outcome.Locked;
            if (driver.Access != Access.ReadWrite) return Outcome.Locked;
            if (command.Action == ScreenAction.Refresh)
            {
                inputs = driver.GetInputsAsync().GetAwaiter().GetResult();
                audio = driver.GetVolumeAsync().GetAwaiter().GetResult();
                return inputs != null && audio != null ? Outcome.Applied : Outcome.Partial;
            }
            var task = command switch
            {
                { Action: ScreenAction.Volume, Input: int volume } => driver.SetVolumeAsync(volume),
                { Action: ScreenAction.Mute, Input: 0 or 1 } => driver.SetMuteAsync(command.Input == 1),
                { Action: ScreenAction.SwitchInput, Text: string input } => driver.SwitchInputAsync(input),
                { Action: ScreenAction.Launch, Text: string app } => driver.LaunchAsync(app),
                { Action: ScreenAction.Toast, Text: string message } => driver.ToastAsync(message),
                _ => null
            };
            if (task != null)
            {
                bool ok = task.GetAwaiter().GetResult();
                if (command.Action is ScreenAction.Volume or ScreenAction.Mute)
                    audio = driver.GetVolumeAsync().GetAwaiter().GetResult();
                return ok ? Outcome.Applied : driver.Health == Health.Degraded ? Outcome.ReadbackMismatch : Outcome.Locked;
            }
        }
        catch (ArgumentException) { return Outcome.Invalid; }
        var operation = command switch
        {
            { Action: ScreenAction.Off, Input: null } => Tv.Command.ScreenOff,
            { Action: ScreenAction.On, Input: null } => Tv.Command.ScreenOn,
            { Action: ScreenAction.Standby, Input: null } => Tv.Command.Standby,
            { Action: ScreenAction.Hdmi, Input: >= 1 and <= 4 } => Tv.Command.SwitchInput,
            _ => (Tv.Command?)null
        };
        if (operation == null) return Outcome.Invalid;
        if (driver.ApplyAsync(operation.Value, command.Input).GetAwaiter().GetResult()) return Outcome.Applied;
        return driver.Health == Health.Degraded ? Outcome.ReadbackMismatch : Outcome.Locked;
    }
}
