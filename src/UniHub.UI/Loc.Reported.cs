using UniHub.Shared;

namespace UniHub.UI;

internal static partial class Loc
{
    // Legacy snapshots carry some built-in captions as plain text. Translate exact known labels
    // for presentation only. Device IDs, profile names, custom labels and command values stay intact.
    internal static readonly Entry DataMaxPerformance = new("极致性能", "Max performance");
    internal static readonly Entry DataBalancedDualCCD = new("日常平衡 · 双 CCD 推荐", "Balanced · Dual CCD");
    internal static readonly Entry DataQuiet = new("静音暗室", "Quiet");
    internal static readonly Entry DataDay = new("日常桌面", "Day");
    internal static readonly Entry DataNight = new("暗室护眼", "Night");
    internal static readonly Entry DataCinema = new("影院客厅", "Cinema");
    internal static readonly Entry DataShooterFPS = new("竞技射击 · FPS", "Shooter · FPS");
    internal static readonly Entry DataMixingStudio = new("监听混音 · Studio", "Mixing · Studio");
    internal static readonly Entry DataCinemaOLED = new("客厅影院 · OLED", "Cinema · OLED");
    internal static readonly Entry DataStreamingStealth = new("远程串流 · Stealth", "Streaming · Stealth");
    internal static readonly Entry DataWhite = new("白", "White");
    internal static readonly Entry DataBlack = new("黑", "Black");
    internal static readonly Entry DataLavaRed = new("熔岩红", "Lava red");
    internal static readonly Entry DataBlackAndGold = new("黑金", "Black and gold");
    internal static readonly Entry Data245InMode = new("24.5 英寸模式", "24.5 in mode");
    internal static readonly Entry Data75WiredMagneticKeyboard = new("75% 有线磁轴键盘", "75% wired magnetic keyboard");
    internal static readonly Entry DataKeepBalancedSchedulingForThisProcessor = new("建议保留「平衡」调度", "Keep balanced scheduling for this processor");
    internal static readonly Entry DataARGBStrip = new("ARGB 扩展灯带", "ARGB strip");
    internal static readonly Entry DataCPUVSOCSafeVoltage = new("CPU VSOC 安全电压", "CPU VSOC safe voltage");
    internal static readonly Entry DataCPUPackagePower = new("CPU 封装功耗", "CPU package power");
    internal static readonly Entry DataPeakDDR5Temperature = new("DDR5 192GB 最高温度", "Peak DDR5 temperature");
    internal static readonly Entry DataDDR5Modules14 = new("DDR5 内存条 1–4", "DDR5 modules 1–4");
    internal static readonly Entry DataLHMSignedPawnIO = new("LHM + 正规签名 PawnIO", "LHM + signed PawnIO");
    internal static readonly Entry DataNVMeSSDTemperature = new("NVMe SSD 温度", "NVMe SSD temperature");
    internal static readonly Entry DataSMARTLifetimeRemaining = new("SMART 剩余寿命", "SMART lifetime remaining");
    internal static readonly Entry DataVRMMOSTemperature = new("VRM MOS 温度", "VRM MOS temperature");
    internal static readonly Entry DataWindowsLayoutAndHDR = new("Windows 显示拓扑与 HDR", "Windows layout and HDR");
    internal static readonly Entry DataWindowsAudioRouting = new("Windows 音频跳线盘", "Windows audio routing");
    internal static readonly Entry DataPrimaryDisplayDDCCI = new("主显示器 · DDC/CI", "Primary display · DDC/CI");
    internal static readonly Entry DataMotherboardAndCooling = new("主板与散热平台", "Motherboard and cooling");
    internal static readonly Entry DataBoardDisplay = new("主板副屏", "Board display");
    internal static readonly Entry DataVocals = new("人声", "Vocals");
    internal static readonly Entry DataSleepLighting = new("休眠灯效", "Sleep lighting");
    internal static readonly Entry DataFourModulesOnline = new("四条在线", "Four modules online");
    internal static readonly Entry DataDisconnectFallback = new("失联回退", "Disconnect fallback");
    internal static readonly Entry DataLivingRoomTVWoL = new("客厅 OLED TV · WoL", "Living room TV · WoL");
    internal static readonly Entry DataLivingRoom = new("客厅", "Living room");
    internal static readonly Entry DataDockChargingLED = new("底座充电指示灯", "Dock charging LED");
    internal static readonly Entry DataMovie = new("影院", "Movie");
    internal static readonly Entry DataRestoreAutomaticControl = new("恢复自动控制", "Restore automatic control");
    internal static readonly Entry DataLEDBrightness = new("指示灯亮度", "LED brightness");
    internal static readonly Entry DataLEDMode = new("指示灯模式", "LED mode");
    internal static readonly Entry DataLEDColor = new("指示灯颜色", "LED color");
    internal static readonly Entry DataKeyDeckMayBeBusy = new("控制台按键可能被占用", "Key deck may be busy");
    internal static readonly Entry DataWirelessANCHeadset = new("无线降噪耳机", "Wireless ANC headset");
    internal static readonly Entry DataGPUControlServiceRunning = new("显卡控制服务运行中", "GPU control service running");
    internal static readonly Entry Data75MechanicalKeyboard = new("标准 75% 机械键盘", "75% mechanical keyboard");
    internal static readonly Entry DataNormal = new("正常", "Normal");
    internal static readonly Entry DataCoolantFlow = new("水冷流速", "Coolant flow");
    internal static readonly Entry DataPump40Minimum = new("水泵 · 40% 下限", "Pump · 40% minimum");
    internal static readonly Entry DataTemperatureValid = new("温度有效", "Temperature valid");
    internal static readonly Entry DataLightingAndSensorsMayBeBusy = new("灯效与传感器可能被占用", "Lighting and sensors may be busy");
    internal static readonly Entry DataVersionOKReleaseBeforeMaintenance = new("版本正常 · 维护前请交还给原厂软件", "Version OK · Hand back to the vendor app before maintenance");
    internal static readonly Entry DataGpuUnknown = new("GPU 型号不可用", "GPU model unavailable");
    internal static readonly Entry DataWindowsLighting = new("Windows 动态光效", "Windows Dynamic Lighting");
    internal static readonly Entry DataDiscreteGPU = new("独立显卡", "Discrete GPU");
    internal static readonly Entry DataCheckCompetitionRulesOnboardSOCDCan = new("竞技预警 · 请核对赛事要求，板载 SOCD 仅允许关闭", "Check competition rules. Onboard SOCD can only be disabled.");
    internal static readonly Entry DataWirelessController = new("精英无线手柄", "Wireless controller");
    internal static readonly Entry DataRedGain = new("红增益", "Red gain");
    internal static readonly Entry DataGreenGain = new("绿增益", "Green gain");
    internal static readonly Entry DataHeadsetAndDisplayConflict = new("耳机与显示器控制冲突", "Headset and display conflict");
    internal static readonly Entry DataHeadsetMicrophone = new("耳机麦克风", "Headset microphone");
    internal static readonly Entry DataFootsteps = new("脚步", "Footsteps");
    internal static readonly Entry ReceiverOnline = new("接收器在线", "Receiver connected");
    internal static readonly Entry MouseSleeping = new("鼠标休眠", "Mouse asleep");
    internal static readonly Entry HeadsetWaiting = new("耳机未连接，等待耳机开机", "Waiting for headset power");
    internal static readonly Entry RadioPending = new("链路待读取", "Waiting for link status");
    internal static readonly Entry DaemonStale = new("后台数据已过期", "Background data is out of date");
    internal static readonly Entry DataExpired = new("上次设备状态已过期", "Last device data expired");
    internal static readonly Entry DaemonMissing = new("暂时无法连接后台服务", "Can't reach background service");
    internal static readonly Entry DaemonDenied = new("无法访问后台服务，请检查登录账户和应用权限", "Access denied. Check your signed-in account and app permissions.");
    internal static readonly Entry DaemonProtocol = new("后台服务与应用版本不兼容", "The background service and app are incompatible");
    internal static readonly Entry DaemonTimeout = new("连接后台服务超时", "Background service connection timed out");
    internal static readonly Entry DaemonLost = new("与后台服务的连接已中断", "Lost connection to the background service");
    internal static readonly Entry ThermalExpired = new("热控读数已过期，请重新连接", "Cooling readings expired. Reconnect to continue.");
    internal static readonly Entry ManualRunning = new("手动 · 运行", "Manual · Running");
    internal static readonly Entry ManualStopped = new("手动 · 未检测到转速", "Manual · No speed detected");
    internal static readonly Entry ManualUnknown = new("手动 · 转速未知", "Manual · Speed unknown");
    internal static readonly Entry AutoUnknown = new("自动 · 转速未知", "Auto · Speed unknown");
    internal static readonly Entry DataAutoRunning = new("自动 · 运行", "Auto · Running");
    internal static readonly Entry DataAutoZeroRPM = new("自动 · 零转速", "Auto · Zero RPM");
    internal static readonly Entry DataChipsetHeatsink = new("芯片组散热装甲", "Chipset heatsink");
    internal static readonly Entry DataBlueGain = new("蓝增益", "Blue gain");
    internal static readonly Entry DataSurfaceCalibration = new("表面校准度", "Surface calibration");
    internal static readonly Entry DataOverheatProtection = new("超温接管", "Overheat protection");
    internal static readonly Entry DataSpeedFeedback = new("转速反馈", "Speed feedback");
    internal static readonly Entry DataLightweightGamingMouse = new("轻量竞技鼠标", "Lightweight gaming mouse");
    internal static readonly Entry DataHeartbeat = new("进程心跳", "Heartbeat");
    internal static readonly Entry DataAudioAgentRunning = new("音频控制代理运行中", "Audio agent running");
    internal static readonly Entry DataFanSpeed = new("风扇转速", "Fan speed");
    internal static readonly Entry DataBoardLightingHID = new("主板灯光 · HID", "Board lighting · HID");
    internal static readonly Entry DataBoardSensorsAndLights = new("主板 · 传感器与灯光", "Board · Sensors and lights");
    internal static readonly Entry DataHeadsetAndMonitor = new("耳机与显示器", "Headset and monitor");
    internal static readonly Entry DataBoardAndRAMLighting = new("主板与内存灯光", "Board and RAM lighting");
    internal static readonly Entry DataKeyboardAndReceiver = new("键盘与接收器", "Keyboard and receiver");
    internal static readonly Entry DataMouseAndReceiver = new("鼠标与接收器", "Mouse and receiver");
    internal static readonly Entry DataPacksReloadedCheckTheMatches = new("已重新加载协议包，请核对识别结果。", "Packs reloaded. Check the matches.");
    internal static readonly Entry DataCheckPermissionsOnThePackAnd = new("协议包或报告目录不可用，请检查文件与权限。", "Check permissions on the pack and report folders.");
    internal static readonly Entry IgnoreSaveFailed = new("未能保存忽略列表，请检查文件后重试。", "Could not save the ignore list. Check the file and try again.");
    internal static readonly Entry DataCouldNotSaveFinishCheckFile = new("外观配色未能保存，请检查配置文件权限", "Could not save finish. Check file permissions.");
    internal static readonly Entry DataGameRulesSaved = new("游戏规则已保存", "Game rules saved");
    internal static readonly Entry DataCheckTheProcessNameAndFile = new("请检查进程名及配置文件权限", "Check the process name and file permissions");
    internal static readonly Entry DataLightingAcquiredAndRead = new("已接管并读取当前灯效", "Lighting acquired and read");
    internal static readonly Entry DataCheckForLightingConflictsAndRetry = new("灯控未接管，请检查冲突进程并重试", "Check for lighting conflicts and retry");
    internal static readonly Entry DataBalancedPowerIsRecommendedForDual = new("双 CCD 调度建议使用「平衡」电源计划。", "Balanced power is recommended for dual-CCD scheduling.");
    internal static readonly Entry DataSafetyStateUnavailableWritesLocked = new("安全状态不可用，写入已锁定", "Safety state unavailable. Writes locked.");
    internal static readonly Entry DataReadAgainCheckActualValuesBefore = new("已重新读取，请核对实际值后手动应用。", "Read again. Check actual values before applying.");
    internal static readonly Entry DataDisplayRollbackFailedRetryNow = new("显示回退失败，请重试立即回退。", "Display rollback failed. Retry now.");
    internal static readonly Entry DataLocalEQUpdatedAudioProcessorsUnchanged = new("已更新本地 EQ 配置，未写入音频处理器。", "Local EQ updated. Audio processors unchanged.");
    internal static readonly Entry DataTheTVAcknowledgedTheNotification = new("电视已应答通知请求。", "The TV acknowledged the notification.");
    internal static readonly Entry DataWakePacketSentPowerStateUnverified = new("已发送唤醒包，未验证设备是否开机。", "Wake packet sent. Power state unverified.");
    internal static readonly Entry DataWriteOrReadbackFailedAffectedSettings = new("暂时无法确认更改，相关设置已暂停调节，请重新读取。", "Couldn't verify the changes. Affected controls are paused. Tap Re-read.");
    internal static readonly Entry DataWaitingForPermission = new("待授权", "Waiting for permission");
    internal static readonly Entry DataIncompleteInterface = new("接口不完整", "Incomplete interface");
    internal static readonly Entry DataAvailable = new("可用", "Available");
    internal static readonly Entry DataLightingInterfaceMissing = new("未检测到灯光接口", "Lighting interface missing");
    internal static readonly Entry DataNoKeyboardDetected = new("未检测到键盘", "No keyboard detected");
    internal static readonly Entry DataPhysicalSwitchesAndDeadZonesAre = new("实体开关与死区只读", "Physical switches and dead zones are read only");
    internal static readonly Entry DataStudioMonitors = new("监听音箱", "Studio monitors");
    internal static readonly Entry DataRemoteDisplay = new("远程虚拟屏", "Remote display");
    internal static readonly Entry DataUSBConnected = new("USB 在线", "USB connected");
    internal static readonly Entry DataBluetoothConnected = new("蓝牙在线", "Bluetooth connected");
    internal static readonly Entry DataMotherboardCover = new("主板装甲", "Motherboard cover");
    internal static readonly Entry DataFan1Policy = new("风扇 1 策略", "Fan 1 policy");
    internal static readonly Entry DataFan2Policy = new("风扇 2 策略", "Fan 2 policy");
    internal static readonly Entry DataFan3Policy = new("风扇 3 策略", "Fan 3 policy");
    internal static readonly Entry DataFan2 = new("风扇 2", "Fan 2");
    internal static readonly Entry DataFan3 = new("风扇 3", "Fan 3");
    internal static readonly Entry DataTemperature = new("温度", "Temperature");
    internal static readonly Entry DataPeakTemperature = new("最高温度", "Peak temperature");
    internal static readonly Entry DataLinkStatus = new("协商状态", "Link status");
    internal static readonly Entry DataCPUPending = new("CPU 待读取", "CPU pending");
    internal static readonly Entry DataBalanced = new("日常平衡", "Balanced");
    internal static readonly Entry DataShooter = new("竞技射击", "Shooter");
    internal static readonly Entry DataMixing = new("监听混音", "Mixing");
    internal static readonly Entry DataLivingRoomCinema = new("客厅影院", "Cinema");
    internal static readonly Entry DataStreaming = new("远程串流", "Streaming");
    internal static readonly Entry DataPeripheral = new("外设", "peripheral");
    internal static readonly Entry DataAudioDevice = new("音频设备", "audio device");
    internal static readonly Entry DataLightingController = new("灯光控制器", "Lighting controller");
    internal static readonly Entry DataAddNetworkTv = new("添加网络电视", "Add a network TV");
    internal static readonly Entry DataUnconfiguredTv = new("网络电视 · 未配置", "Network TV · Not set up");
    internal static readonly Entry DataUnpairedTv = new("网络电视 · 待配对", "Network TV · Pairing pending");

    internal static readonly Entry ReportSavedTo = new("脱敏硬件报告已导出至", "Redacted hardware report saved to");

    static readonly Lazy<Dictionary<string, string>> Labels = new(() =>
    {
        Entry[] known =
        [
            DataLightingController, DataAddNetworkTv, DataUnconfiguredTv, DataUnpairedTv,
            DataMaxPerformance, DataBalancedDualCCD, DataQuiet, DataDay, DataNight,
            DataCinema, DataShooterFPS, DataMixingStudio, DataCinemaOLED, DataStreamingStealth,
            DataWhite, DataBlack, DataLavaRed, DataBlackAndGold, Data245InMode,
            Data75WiredMagneticKeyboard, DataKeepBalancedSchedulingForThisProcessor, DataARGBStrip, DataCPUVSOCSafeVoltage, DataCPUPackagePower,
            DataPeakDDR5Temperature, DataDDR5Modules14, DataLHMSignedPawnIO, DataNVMeSSDTemperature, DataSMARTLifetimeRemaining,
            DataVRMMOSTemperature, DataWindowsLayoutAndHDR, DataWindowsAudioRouting, DataPrimaryDisplayDDCCI, DataMotherboardAndCooling,
            DataBoardDisplay, DataVocals, DataSleepLighting, DataFourModulesOnline, DataDisconnectFallback,
            DataLivingRoomTVWoL, DataLivingRoom, DataDockChargingLED, DataMovie, DataRestoreAutomaticControl,
            DataLEDBrightness, DataLEDMode, DataLEDColor, DataKeyDeckMayBeBusy, DataWirelessANCHeadset,
            DataGPUControlServiceRunning, Data75MechanicalKeyboard, DataNormal, DataCoolantFlow, DataPump40Minimum,
            DataTemperatureValid, DataLightingAndSensorsMayBeBusy, DataVersionOKReleaseBeforeMaintenance, DataGpuUnknown, DataWindowsLighting, DataDiscreteGPU, DataCheckCompetitionRulesOnboardSOCDCan,
            DataWirelessController, DataRedGain, DataGreenGain, DataHeadsetAndDisplayConflict, DataHeadsetMicrophone,
            ReceiverOnline, MouseSleeping, HeadsetWaiting, RadioPending,
            DaemonStale, DataExpired, DaemonDenied, DaemonProtocol, DaemonTimeout, DaemonLost,
            ThermalExpired, ManualRunning, ManualStopped, ManualUnknown, AutoUnknown,
            DataFootsteps, DataAutoRunning, DataAutoZeroRPM, DataChipsetHeatsink, DataBlueGain,
            DataSurfaceCalibration, DataOverheatProtection, DataSpeedFeedback, DataLightweightGamingMouse, DataHeartbeat,
            DataAudioAgentRunning, DataFanSpeed, DataBoardLightingHID, DataBoardSensorsAndLights, DataHeadsetAndMonitor,
            DataBoardAndRAMLighting, DataKeyboardAndReceiver, DataMouseAndReceiver, DataPacksReloadedCheckTheMatches, DataCheckPermissionsOnThePackAnd,
            IgnoreSaveFailed, ReportStale, DataCouldNotSaveFinishCheckFile, DataGameRulesSaved, DataCheckTheProcessNameAndFile, DataLightingAcquiredAndRead, DataCheckForLightingConflictsAndRetry,
            DataBalancedPowerIsRecommendedForDual, DataSafetyStateUnavailableWritesLocked, DataReadAgainCheckActualValuesBefore, DataDisplayRollbackFailedRetryNow, DataLocalEQUpdatedAudioProcessorsUnchanged,
            DataTheTVAcknowledgedTheNotification, DataWakePacketSentPowerStateUnverified, DataWriteOrReadbackFailedAffectedSettings, DataWaitingForPermission, DataIncompleteInterface,
            DataAvailable, DataLightingInterfaceMissing, DataNoKeyboardDetected, DataPhysicalSwitchesAndDeadZonesAre, DataStudioMonitors,
            DataRemoteDisplay, DataUSBConnected, DataBluetoothConnected, Controller, DataMotherboardCover,
            DataFan1Policy, DataFan2Policy, DataFan3Policy, DataFan2, DataFan3,
            DataTemperature, DataPeakTemperature, DataLinkStatus, DataCPUPending, Competitive,
            DataBalanced, DataShooter, DataMixing, DataLivingRoomCinema, DataStreaming, Static,
            Breathing, Rainbow, ColorCycle, LightsOff, Off,
            On, DisplayConsoleBrightness, Contrast, Flat, Disconnected,
            KeyDeck, VRAMUsed, VRAMClock, ThermalPanelBoardPower, CoreTemp,
            CoreClock, Coolant, CoolerDisplay, Power, PicturePreset,
            ColorTemp, DisplayConsoleInput, Volume, Fan1, Fans,
            Pump, InterfaceOnline, DisplayConsoleReadOnly, NotRead, Offline,
            ConsolesOnline, DisplayConsoleUnknown, Auto, Standard, Custom,
            MainWindowUnavailable, SafetyUnavailable, DaemonDisconnected, BoardAuxiliary, Unknown,
            Low, Medium, High, DisplayConsoleOff, DisplayMenuOn,
            LowLatency, Game, PowerSaver, DynamicSensitivity, Balanced,
            StudioStandby, Inactive, ANC, Ambient, InstrumentsOff,
        ];
        return known.ToDictionary(e => e.Zh, e => e.En, StringComparer.Ordinal);
    });

    internal static string FinishLabel(ColorwayOption option) =>
        English && option.LabelEn is { } english ? english : Reported(option.Label);

    // Host fallback names combine a product prefix with a generic device type.
    internal static string DeviceLabel(string name)
    {
        if (!English) return name;
        if (Labels.Value.TryGetValue(name, out var label)) return label;
        var space = name.LastIndexOf(' ');
        if (space <= 0) return name;
        var suffix = name[(space + 1)..];
        if (suffix == TV.Zh) return name[..(space + 1)] + TV.En;
        if (space != name.IndexOf(' ')) return name;
        var kind = suffix == DataPeripheral.Zh ? DataPeripheral.En : suffix == DataAudioDevice.Zh ? DataAudioDevice.En :
            suffix == Mouse.Zh ? Mouse.En : suffix == KeyboardRail.Zh ? KeyboardRail.En : null;
        return kind == null ? name : name[..(space + 1)] + kind;
    }

    internal static string Reported(string text)
    {
        if (HumanMessage(text) is { } message) return message.Text;
        if (!English || !text.Any(c => c is >= '\u3400' and <= '\u9fff')) return text;
        if (Labels.Value.TryGetValue(text, out var label)) return label;
        var parts = text.Split(' ', 2);
        if (parts.Length == 2)
        {
            if (parts[0] == ReportSavedTo.Zh) return ReportSavedTo.En + " " + parts[1];
            if (parts[0].All(char.IsAsciiLetterOrDigit) && Labels.Value.TryGetValue(parts[1], out var suffix))
                return parts[0] + " " + suffix;
        }
        return string.Join("·", text.Split('·').Select(part =>
        {
            var key = part.Trim();
            return Labels.Value.TryGetValue(key, out var value) ? part.Replace(key, value, StringComparison.Ordinal) : part;
        }));
    }

    internal static string Onboard(SetOnboard setting) => setting.Field switch
    {
        OnboardField.Color => KeyboardColor.Text + $"  #{setting.Value:X6}",
        OnboardField.Actuation => GlobalActuation.Text + $"  {setting.Value / 100m:F2} mm",
        OnboardField.Sensitivity => SharedSensitivity.Text + $"  {setting.Value / 100m:F2} mm",
        _ => FnMode.Text + "  " + (setting.Value == 1 ? On.Text : Off.Text)
    };
}
