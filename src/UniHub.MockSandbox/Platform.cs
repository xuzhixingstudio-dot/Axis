using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.MockSandbox;

internal static partial class Catalog
{
    private static FanCurve Fans(bool pump)
    {
        ImmutableArray<FanPoint> curve = [new(30, 30), new(55, 45), new(70, 70), new(85, 100)];
        List<FanChannel> channels = [new("风扇", pump ? "max(CPU, GPU)" : "GPU", 30, curve)];
        if (pump) channels.Add(new("水泵 · 40% 下限", "CPU Tctl", 40, curve.SetItem(0, new(30, 40))) { ZeroForbidden = true });
        for (int i = channels.Count; i < (pump ? 9 : 3); i++)
            channels.Add(new(pump ? $"SYS{i - 1}" : $"风扇 {i + 1}", pump ? "VRM MOS" : "GPU", 30, curve)
                { Timing = pump ? new FanTiming() : null });
        return new([.. channels], ["温度有效", "转速反馈", "超温接管", "进程心跳", "失联回退", "恢复自动控制"],
            "升速阻尼 2 秒 · 降速阻尼 8 秒 · 迟滞 3°C · 需满足全部 6 项看门狗条件")
            { TemperatureSources = pump ? ["CPU", "System", "VRM MOS", "PCH", "CPU Tctl", "GPU"] : ["GPU"] };
    }

    private static Device Gpu() => Device("gpu", "gigabyte", DeviceCategory.Gpu, "独立显卡",
        "GIGABYTE AORUS RTX 5090 D", Read(new Telemetry("NVML / NVAPI", [
            new("core", "核心温度", 54.2m, "°C", 1),
            new("board", "板卡功耗", 182.4m, "W", 1),
            new("clock", "核心频率", 2655, "MHz", 0),
            new("vram", "显存占用", 9.24m, "GB", 2),
            new("memoryClock", "显存频率", 14000, "MHz", 0),
            new("fanPolicy1", "风扇 1 策略", 0, "", 0, "自动 · 运行"),
            new("fanPolicy2", "风扇 2 策略", 0, "", 0, "自动 · 运行"),
            new("fanPolicy3", "风扇 3 策略", 0, "", 0, "自动 · 零转速"),
            new("fan2", "风扇 2", 1100, "RPM", 0), new("fan3", "风扇 3", 0, "RPM", 0),
            new("fan", "风扇转速", 1080, "RPM", 0)
        ])), Preview(Fans(false)), Preview(new GpuPowerLimit(575, new(400, 600, 1))));

    private static Device Platform() => Device("system", "msi", DeviceCategory.System, "主板与散热平台",
        "MSI MEG X870E GODLIKE + 9950X3D", Read(new Telemetry("LHM + 正规签名 PawnIO", [
            new("tctl", "9950X3D Tctl", 61.5m, "°C", 1),
            new("package", "CPU 封装功耗", 92.3m, "W", 1),
            new("vrm", "VRM MOS 温度", 46, "°C", 0),
            new("pch", "X870E PCH 温度", 51, "°C", 0),
            new("T_SENSOR", "外接水温", 31.6m, "°C", 1),
            new("W_FLOW", "水冷流速", 132, "L/h", 0),
            new("ddr5", "DDR5 192GB 最高温度", 43.5m, "°C", 1),
            new("vsoc", "CPU VSOC 安全电压", 1.205m, "V", 3),
            new("nvme", "NVMe SSD 温度", 41, "°C", 0),
            new("smart", "SMART 剩余寿命", 99, "%", 0, "正常"),
            new("pcie", "RTX 5090 D 协商状态", 16, "lanes", 0, "PCIe 5.0 x16")
        ])), Preview(Fans(true)),
        Writeable(new PowerPlan(Plan.Balanced, true, "9950X3D 建议保留「平衡」调度")),
        Writeable(new PlatformNetwork(10000, 5000, true, true, "客厅 OLED TV · WoL")),
        Read(Lighting("OpenRGB SDK · MSI Center 可能冲突") with
        {
            ZoneLabels = new Dictionary<Zone, string>
            {
                [Zone.Main] = "主板装甲 · Mystic Light", [Zone.Function] = "DDR5 内存条 1–4",
                [Zone.Navigation] = "芯片组散热装甲", [Zone.Arrows] = "ARGB 扩展灯带"
            }.ToImmutableDictionary()
        }));
}
