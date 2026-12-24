namespace UniHub.UI;

internal static partial class Loc
{
    internal static readonly Entry InputMenuOnly = new("执一只读，请用屏幕菜单切换", "Use monitor menu · Read only");
    internal static readonly Entry SizePreviewOnly = new("仅限 15 秒预览", "15-second preview only");
    internal static readonly Entry BoardSwatches = new("点选颜色立即应用到所选灯区。", "Colors apply to selected board zones immediately.");
    internal static readonly Entry RestoreAllRam = new("恢复全部内存灯光", "Restore all memory lights");
    internal static readonly Entry RestoreBoardRam = new("恢复主板与内存灯光", "Restore board and memory lights");
    internal static readonly Entry CheckVersion = new("未读到版本，请在设备或官方工具中核对", "Version unavailable. Check the device or official tool.");
    internal static readonly Entry FingerprintCounts = new("按接口、显示器和芯片特征分别统计，同一设备可计多次。规则数来自已加载的协议包。", "Counts include interface, display and chip matches. A device can appear more than once. Rules come from loaded packs.");
    internal static readonly Entry SystemFunctions = new("{0} 项系统功能", "{0} system functions");
    internal static readonly Entry KeyBatchConfirm = new("{0}\n共 {1} 项，批量写入后回读。停止后会核对已写入的设置。", "{0}\n{1} changes will be written as a batch. Stopping still verifies changes already sent.");
    internal static readonly Entry WritingKeys = new("正在应用并核对键盘设置", "Applying and verifying keyboard settings");
    internal static readonly Entry KeyBatchStopped = new("已停止，已核对写入的设置", "Stopped. Changes already sent were verified.");
    internal static readonly Entry ResetCurveDraft = new("还原草稿", "Reset draft");
    internal static readonly Entry HardwareAutoFans = new("风扇由硬件自动控制", "Fans under hardware control");
    internal static readonly Entry PartialUndo = new("已恢复 {0} 项，{1} 项未恢复", "Restored {0} · {1} not restored");
    internal static readonly Entry UndoChanged = new("刚才的设置已变化，请检查后再撤销", "The settings changed. Check them before undoing.");
    internal static readonly Entry ReadFailed = new("需重新读取", "Read again");
    internal static readonly Entry UnreadButton = new("该按键尚未读取", "This button has not been read yet");
    internal static readonly Entry ExampleDpi = new("示例 DPI", "Example DPI");
    internal static readonly Entry LayerUnread = new("标准层尚未读全，唤醒鼠标后再检查层键。", "Wake the mouse to finish checking the base layer for a layer key.");
    internal static readonly Entry ConnectKeyboard = new("请直连 USB-C 线缆或开启 2.4 GHz 接收器，连接后会自动识别。", "Connect via USB-C or turn on the 2.4 GHz receiver for automatic detection.");
    internal static readonly Entry PressIllustration = new("前台按键触发测试（示意动画，非实时磁轴深度）", "Foreground key test · Illustrative animation only. Switch depth is not measured.");
    internal static readonly Entry ReceiverSleeping = new("接收器已连 · 鼠标休眠（晃动唤醒）", "Receiver connected · Mouse asleep (move to wake)");
    internal static readonly Entry ReceiverWaiting = new("接收器已连 · 等待耳机开机", "Receiver connected · Waiting for headset power");
    internal static readonly Entry OnlineAndWaiting = new("{0}/{1} 在线 · {2} 待唤醒", "{0}/{1} online · {2} asleep");
    internal static readonly Entry DpiUnavailable = new("设备未提供 DPI 读数", "No DPI reading available");
    internal static readonly Entry LocalEqOnly = new("仅本地配置预览（暂未写入耳机 DSP）", "Local profile preview only · No changes sent to the headset DSP");
    internal static readonly Entry ProtectedAudio = new("监听设备受保护，请在 Windows 声音设置中切换", "Studio monitors are protected. Switch outputs in Windows Sound settings.");
    internal static readonly Entry SoundSettings = new("打开声音设置", "Sound settings");
    internal static readonly Entry SoundSettingsHint = new("请打开 Windows 设置 → 系统 → 声音，选择输出设备。", "Open Windows Settings → System → Sound and select an output.");
    internal static readonly Entry WindowsOnly = new("{0}（在系统中切换）", "{0} (switch in Windows)");
    internal static readonly Entry TvOnline = new("在线 · 已亮屏", "Online · Screen on");
    internal static readonly Entry WakeNeedsMac = new("填写 MAC 后支持远程开机", "Enter a MAC address to enable remote power-on");
    internal static readonly Entry KeyboardOff = new("熄灭键盘灯光", "Keyboard lights off");
    internal static readonly Entry ZoneOff = new("熄灭当前灯区", "Turn off this zone");
    internal static readonly Entry BoardOff = new("主板全熄", "All board zones off");
    internal static readonly Entry LightScope = new("全桌调色涉及 {0}。全桌熄灯涉及 {1}。恢复灯光涉及 {2}。接收器指示灯单独设置。", "Color applies to {0}. Blackout affects {1}. Restore affects {2}. Receiver LEDs are separate.");
    internal static readonly Entry FirmwareScope = new("每次仅释放所选设备。其他同品牌设备保持连接。", "Only the selected device is released. Other devices from the same vendor stay connected.");
    internal static readonly Entry ReleaseFailed = new("设备释放失败，请检查连接、维护锁和自动散热状态。", "Device release failed. Check the connection, maintenance lock and automatic cooling.");
    internal static readonly Entry ReadingVersionFailed = new("恢复接管或复读版本失败，请检查设备连接后重试。", "Could not resume control or read the version. Check the device connection and retry.");
    internal static readonly Entry VerificationFailed = new("文件校验或验签失败，请重新下载或改用官网。", "File or signature verification failed. Download again or use the official site.");
    internal static readonly Entry DownloadingFailed = new("下载失败，请检查网络或改用官网。", "Download failed. Check the connection or use the official site.");
    internal static readonly Entry Affects = new("涉及设备 · {0}", "Affected devices · {0}");
    internal static readonly Entry MissingDevice = new("缺少设备 · {0}", "Missing device · {0}");
    internal static readonly Entry CompetitiveScope = new("仅调整轮询与界面动效", "Changes polling and interface motion only");
    internal static readonly Entry ExitSceneFirst = new("请先退出当前场景", "Exit the current scene first");
    internal static readonly Entry AllFaults = new("查看全部（{0}）", "View all ({0})");
    internal static readonly Entry PendingChecks = new("有 {0} 项等待复验", "{0} awaiting verification");
    internal static readonly Entry VendorBusy = new("原厂软件正在占用设备", "Device in use by the vendor app");
    internal static readonly Entry PossibleOwner = new("原厂软件可能正在占用设备 · {0}", "Vendor software may be using this device · {0}");
    internal static readonly Entry DeviceReadOnly = new("设备当前仅支持读取", "Device currently allows reading only");
    internal static readonly Entry WaitSync = new("正在同步设备，请等读取结束后再关闭。", "Syncing device. Close the window after the read finishes.");
    internal static readonly Entry WaitFirmware = new("正在维护设备，请等维护操作完成后再关闭。", "Device maintenance in progress. Close the window when it finishes.");
    internal static readonly Entry WaitRestore = new("正在恢复设置，请等恢复完成后再关闭。", "Restoring settings. Close the window when restoration finishes.");
    internal static readonly Entry WaitWrite = new("正在应用并核验设置，请等操作结束后再关闭。", "Applying and verifying settings. Close the window when this finishes.");
    internal static readonly Entry WaitDisplay = new("正在恢复显示设置，完成后将关闭窗口。", "Restoring display settings. The window will close when done.");
    internal static readonly Entry CenteredResolution = new("24.5 英寸分辨率", "24.5 in resolution");
    internal static readonly Entry ColorSaturation = new("{0}饱和度", "{0} saturation");
    internal static readonly Entry BottomAligned = new("靠下", "Bottom aligned");

    internal static string DisplayOption(string label) => English ? label switch
    {
        "中性" => "Neutral", "暖" => "Warm", "冷" => "Cool", "居中" => "Centered", "靠下" => BottomAligned.En,
        "电影" => Cinema.En, "办公" => Office.En, "混合" => Mixed.En, _ => Reported(label)
    } : label;
}
