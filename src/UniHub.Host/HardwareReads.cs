using System.Collections.Immutable;
using UniHub.Shared;
using Gpu = UniHub.Adapter.NvidiaGpu;
using Mouse = UniHub.Adapter.PointerHid;
using Headset = UniHub.Adapter.HeadsetHid;

namespace UniHub.Host;

internal static class HardwareReads
{
    internal static Device Device(string id, string vendor, DeviceCategory category, string label, string model,
        params Slot[] slots) => new(id, vendor, category, label, model, slots.ToImmutableDictionary(s => s.Value.Id));

    internal static AudioRouting ProtectOutputs(AudioRouting audio) => audio with
    {
        Endpoints = audio.Endpoints.ToImmutableDictionary(p => p.Key, p =>
            p.Value is { Capture: false, SoftLimit: 80 } port ? port with
            {
                DefaultSwitchRestriction = "监听设备默认输出保护 · 请在 Windows 中切换默认输出。80% 仅为高音量确认阈值。"
            } : p.Value)
    };

    internal static Slot GraphicsSlot(Gpu.Sample sample)
    {
        var slot = Gpu.Codec.Decode(sample);
        var telemetry = (Telemetry)slot.Value;
        if (sample is not { FanRpm: 0, Policy1: Gpu.FanPolicy.Automatic }) return slot;
        return slot with { Value = telemetry with
        {
            Metrics = [.. telemetry.Metrics.Where(m => m.Key != "fanPercent")]
        } };
    }

    internal static Device[] Graphics()
    {
        return [.. Gpu.Probe.CaptureAll().Select(pair =>
            Device(pair.Index == 0 ? "gpu" : $"gpu/{pair.Index}", "nvidia", DeviceCategory.Gpu,
                "NVML", pair.Sample.Name ?? "GPU 型号不可用", GraphicsSlot(pair.Sample)))];
    }

    internal static Device[] Pointer()
    {
        var presence = Mouse.Probe.Classify(Mouse.Probe.Enumerate());
        if (!presence.WiredOnline && !presence.ReceiverOnline) return [];
        var status = presence.WiredOnline ? "有线接口在线" : "接收器在线 · 无线状态未知";
        return [Device("pointer", "razer", DeviceCategory.Pointer, status, "Razer Viper V4 Pro")];
    }

    internal static bool ValidGameChat(int mix) => Headset.Codec.IsBalanceValue(mix);

    internal static Device HeadsetDevice(bool found, Headset.H9Status? status, Access anc, Access tone, Health health,
        Access balance = Access.Read, Access timer = Access.Read)
    {
        List<Slot> slots = [];
        var label = !found ? "未检测到接收器" : status == null ? "接收器在线 · 链路待读取" :
            !status.Connected ? "接收器在线 · 耳机未连接，等待耳机开机" : "已连接";
        if (status is { Connected: true })
        {
            if (status.Battery is { } battery)
            {
                slots.Add(new(battery, Access.Read));
                label += $" · {battery.Percent}%" + (battery.Charging ? " 充电中" : "");
            }
            if (status.Anc != null) slots.Add(new(status.Anc, anc, health));
            if (status.GameChatRaw is int mix) slots.Add(new(new AudioBalance(mix, Headset.Codec.BalanceStep), balance, health));
            if (status.AutoPowerOffMinutes is int minutes) slots.Add(new(new AutoPowerOff(minutes), timer, health));
            if (status.Sidetone is int level) slots.Add(new(new Sidetone(level), tone, health));
        }
        // Core Audio endpoints belong to the receiver, even with the radio link down.
        return Device("headset", "sony", DeviceCategory.Audio, label, "Sony INZONE H9 II", [.. slots])
            with { Connected = found, HeadsetConnected = status?.Connected, Details = ["MI_05  ·  FF04   /   2.4 GHz"] };
    }

    internal static Device[] Headphones()
    {
        var inventory = Headset.Probe.Inventory();
        var present = inventory.Any(Headset.Probe.Matches);
        if (!present) return [];
        return [Device("headset", "sony", DeviceCategory.Audio,
            "HID 接口在线 · MI_05", "Sony INZONE H9 II") with { Details = [.. inventory.Select(e => $"MI_05  ·  {e.Page:X4}  /  {e.InputBytes} B"), "此处仅枚举接收器，链路状态由交互会话读取"] }];
    }
}
