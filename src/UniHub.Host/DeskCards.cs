using UniHub.Adapter.LiveScreenGuard;
using UniHub.Shared;
using Pad = UniHub.Adapter.GamepadHid;

namespace UniHub.Host;

internal static class DeskCards
{
    internal static Device[] Screens(IEnumerable<DeskDevice> devices) => devices.Select(d =>
    {
        string label = d.Status switch { DeskStatus.Online => "接口在线", DeskStatus.Incomplete => "接口不完整", _ => "离线" };
        string[] details = d.Id switch
        {
            "lx800" => ["水冷副屏   /   前台 15 fps · 后台 2 fps · 32 MiB 上限", "休眠黑屏策略 · 禁止 Flash · 未启动推流"],
            "dashboard-iii" => ["主板副屏   /   64 B 输入 · 1024 B 输出", "上限 2 fps · 禁止 Flash · 未启动推流"],
            _ => ["MI_00 · MI_01   /   仅识别接口 · 未订阅按键", "场景触发未就绪 · 不注入输入 · 已屏蔽引导设备"]
        };
        return HardwareReads.Device(d.Id, d.Id == "dashboard-iii" ? "msi" : d.Id, DeviceCategory.Deck, label, d.Id == "lx800" ? d.Model + " 水冷副屏" : d.Model,
            new Slot(new HidSummary([.. d.Interfaces.Select(i => new HidCollection(i.Interface, i.Page, i.Usage,
                i.InputBytes, i.OutputBytes, i.FeatureBytes))]), Access.Read))
            with { Connected = d.Status == DeskStatus.Online, Details = [$"{d.Vid:X4}:{d.Pid:X4}   /   {d.Interfaces.Count} HID", .. details] };
    }).ToArray();

    internal static Device[] Controller(IEnumerable<Pad.Endpoint> devices)
    {
        var matches = devices.Where(Pad.Probe.Matches).ToArray();
        if (matches.Length == 0) return [];
        return [HardwareReads.Device("edge", "sony", DeviceCategory.Controller,
            matches.Any(e => e.InputBytes == 78) ? "蓝牙在线" : "USB 在线", "DualSense Edge 手柄")
            with { Details = ["054C:0DF2   /   只读识别 · 未接管扳机"] }];
    }
}
