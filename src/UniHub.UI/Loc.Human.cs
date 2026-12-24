namespace UniHub.UI;

internal static partial class Loc
{
    internal static readonly Entry ConnectedDevices = new("可用设备", "Available devices");
    internal static readonly Entry Discovered = new("已发现，暂仅支持查看", "Discovered (View-Only)");
    internal static readonly Entry DiscoveryHint = new("已识别设备 · 暂无可调设置", "Devices found · No settings available yet");
    internal static readonly Entry OtherEquipment = new("其他设备", "Other devices");
    internal static readonly Entry AddTv = new("添加或连接电视", "Add or connect a TV");
    internal static readonly Entry TrySimulation = new("模拟桌台 · 可试用各项调节，不会改变真实设备", "Simulation · Try controls without changing your devices");
    internal static readonly Entry TryDemoDesk = new("先用模拟桌台试试", "Try Demo Desk");
    internal static readonly Entry ViewingOnly = new("只读模式 · 仅查看设备状态，不会更改设置", "Read-only mode · View device status without changing settings");
    internal static readonly Entry ReadyToAdjust = new("已就绪：{0}可直接调节", "Ready · Adjust {0} now");
    internal static readonly Entry VolumeAndBrightness = new("音量与屏幕亮度", "volume and screen brightness");
    internal static readonly Entry ReadySettings = new("已就绪 · 选择设备即可调节可用设置", "Ready · Choose a device to adjust its settings");
    internal static readonly Entry ReadyReadings = new("已就绪 · 可查看设备状态", "Ready · View device status");
    internal static readonly Entry NoDeviceSettings = new("连接设备后，这里会显示可用设置", "Connect a device to see its settings here");
    internal static readonly Entry LightingOwnerDetected = new("检测到 {0} 正在占用灯光，关闭后即可接管", "{0} is using the lights. Close it to take control.");
    internal static readonly Entry ExternalBrightnessOff = new("显示器未开启外部调光（请在显示器菜单打开 DDC/CI）", "External brightness is off (enable DDC/CI in monitor menu)");
    internal static readonly Entry CheckBrightness = new("暂时读不到亮度，请检查显示器菜单中的 DDC/CI", "Brightness unavailable. Check DDC/CI in the monitor menu.");
    internal static readonly Entry ReadCurrentFirst = new("先读取设备当前设置", "Read current settings first");
    internal static readonly Entry StandardAccess = new("普通用户权限", "Standard user access");
    internal static readonly Entry BackgroundService = new("后台服务", "Background service");
    internal static readonly Entry MicrosoftCertified = new("微软认证", "Microsoft certified");
    internal static readonly Entry DisplaySetting = new("显示器设置", "Monitor setting");
    internal static readonly Entry PartialData = new("部分数据暂不可用，详情见安全与诊断", "Some data is unavailable. See Safety & diagnostics.");

    // Match complete messages from the service. Do not rewrite user labels containing technical words.
    static Entry? HumanMessage(string text) => text switch
    {
        "回读待复验" => VerifyReadback,
        "未连 Daemon" or "SessionAgent  /  未连 Daemon" or "未检测到执一后台服务" => DaemonDisconnected,
        "Daemon 已过期" => DaemonStale,
        "Daemon 拒绝访问，请检查会话和程序权限" => DaemonDenied,
        "Daemon 协议或版本不匹配" => DaemonProtocol,
        "Daemon 连接超时" => DaemonTimeout,
        "Daemon 连接中断" => DaemonLost,
        "释放句柄" => HardwareSessionRelease,
        "版本正常 · 维护前请释放句柄" => DataVersionOKReleaseBeforeMaintenance,
        "写入或回读失败，已锁定受影响项目。" => DataWriteOrReadbackFailedAffectedSettings,
        "DDC/CI 读取失败" => ExternalBrightnessOff,
        "LEDKeeper2 冲突" or "检测到 LEDKeeper2.exe 占用灯控，可确认接管或自行退出灯光进程后重试" => LightingBusy,
        "Pull-First" => ReadCurrentFirst,
        "Medium IL" => StandardAccess,
        "Session 0" => BackgroundService,
        "WHCP" => MicrosoftCertified,
        "VCP" => DisplaySetting,
        _ => null
    };

    internal static string ConflictMessage(string processes, IEnumerable<Conflict> conflicts)
    {
        var names = processes.Split(',', StringSplitOptions.TrimEntries);
        var owner = conflicts.FirstOrDefault(c => names.Contains(c.Process, StringComparer.OrdinalIgnoreCase) &&
            (c.Process.Equals("LEDKeeper2.exe", StringComparison.OrdinalIgnoreCase) ||
             c.Process.Equals("LEDKeeper2", StringComparison.OrdinalIgnoreCase)));
        return owner != null && !string.IsNullOrWhiteSpace(owner.VendorKey)
            ? LightingOwnerDetected.Format(owner.VendorKey.ToUpperInvariant() + " Center")
            : SomeControlsAreReadOnlyMayBe.Format(processes);
    }
}
