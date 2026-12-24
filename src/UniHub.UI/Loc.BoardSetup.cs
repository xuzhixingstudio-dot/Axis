using UniHub.Shared;

namespace UniHub.UI;

internal static partial class Loc
{
    internal static readonly Entry SetupTitle = new("主板与处理器温度", "Board and CPU sensors");
    internal static readonly Entry SetupOff = new("主板温度未开启", "Board temperature is off");
    internal static readonly Entry SetupPortable = new("主板温度需要安装版。请使用安装版执一，也可查看 PawnIO 官网。", "Board sensors require an installed copy of Axis. You can also visit PawnIO’s website.");
    internal static readonly Entry SetupNone = new("未发现可增加的读数，无需安装。", "No additional readings expected. No installation needed.");
    internal static readonly Entry SetupOffer = new("安装 PawnIO 后可启用后台服务。其他功能可以照常使用。", "Install PawnIO, then enable the service. Other features work independently.");
    internal static readonly Entry SetupServiceOffer = new("驱动已运行，还需启用后台服务。", "The driver is running. Enable the background service next.");
    internal static readonly Entry SetupDownloading = new("正在下载并验证官方安装包", "Downloading and verifying the official installer");
    internal static readonly Entry SetupReady = new("安装包已验证。确认后将打开官方安装向导。", "Installer verified. Continue to the official setup wizard.");
    internal static readonly Entry SetupInstalling = new("请在官方向导中完成安装", "Complete installation in the official wizard");
    internal static readonly Entry SetupChecking = new("正在检查驱动、服务、连接与读数", "Checking the driver, service, connection and readings");
    internal static readonly Entry SetupRunning = new("已收到新的传感器读数", "Fresh sensor readings received");
    internal static readonly Entry SetupNoReadings = new("服务已连接，暂未读到预期传感器。如需卸载 PawnIO，请打开已安装的应用。", "Connected, but no expected sensor readings yet. To remove PawnIO, open Installed apps.");
    internal static readonly Entry SetupRestart = new("驱动尚未就绪。请重启电脑后刷新状态。", "Driver not ready. Restart your PC, then refresh.");
    internal static readonly Entry SetupUntrusted = new("无法验证安装包或驱动，已停止。请查看官网。", "Could not verify the installer or driver. Setup stopped. Visit the official site.");
    internal static readonly Entry SetupCancelled = new("已取消，可稍后重试。", "Cancelled. You can retry later.");
    internal static readonly Entry SetupFailed = new("未能完成设置，请刷新状态或查看官网。", "Setup did not complete. Refresh or visit the official site.");
    internal static readonly Entry SetupRisk = new("保持 Official，不要选 Unrestricted。个别游戏平台可能要求更新或停用它。", "Keep Official selected. Do not choose Unrestricted. Some gaming platforms may require updating or disabling this driver.");
    internal static readonly Entry SetupServiceInfo = new("后台服务使用 LocalSystem 权限，启用后将随系统启动。", "The service runs as LocalSystem and starts automatically with Windows.");
    internal static readonly Entry SetupDownload = new("下载官方安装包", "Download official installer");
    internal static readonly Entry SetupInstall = new("打开官方安装向导", "Open official installer");
    internal static readonly Entry SetupEnable = new("启用后台服务", "Enable service");
    internal static readonly Entry SetupStart = new("启动后台服务", "Start service");
    internal static readonly Entry SetupWebsite = new("PawnIO 官网", "PawnIO website");
    internal static readonly Entry SetupApps = new("打开已安装的应用", "Open Installed apps");
    internal static readonly Entry SetupClose = new("关闭", "Close");
    internal static readonly Entry SetupLikely = new("可能增加", "Possible readings");
    internal static readonly Entry SetupConfirmed = new("支持读取", "Supported readings");
    internal static readonly Entry SetupNoGain = new("无新增读数", "No additional readings");
    internal static readonly Entry SetupCpuTemp = new("处理器温度", "CPU temperature");
    internal static readonly Entry SetupSpeed = new("风扇转速", "Fan speed");
    internal static readonly Entry SetupChipset = new("芯片组温度", "Chipset temperature");

    internal static bool SetupAttention(DaemonServiceState state, bool connected) =>
        state == DaemonServiceState.Stopped || state != DaemonServiceState.NotInstalled && !connected;

    internal static Entry SetupMessage(BoardSetupStatus status) => status.Phase switch
    {
        BoardSetupPhase.NoBenefit => SetupNone,
        BoardSetupPhase.Offer => status.Detail == nameof(DaemonServiceState.Running) ? SetupServiceOffer : SetupOffer,
        BoardSetupPhase.Downloading => SetupDownloading,
        BoardSetupPhase.ReadyToInstall => SetupReady,
        BoardSetupPhase.Installing => SetupInstalling,
        BoardSetupPhase.Starting => SetupChecking,
        BoardSetupPhase.Running => SetupRunning,
        BoardSetupPhase.NoReadings => SetupNoReadings,
        BoardSetupPhase.RestartRequired => SetupRestart,
        BoardSetupPhase.Untrusted => SetupUntrusted,
        BoardSetupPhase.Cancelled => SetupCancelled,
        _ => status.ErrorCode == "Pipe" ? ServiceOffline : SetupFailed
    };

    internal static string SetupGain(BoardBenefit benefit, IEnumerable<string> keys)
    {
        if (benefit == BoardBenefit.None) return SetupNoGain.Text;
        string Label(string key) => key switch
        {
            "cpu.power" or "package" => CPUPower.Text,
            "cpu.tctl" or "tctl" => SetupCpuTemp.Text,
            "vrm" => VRM.Text,
            "pch" => SetupChipset.Text,
            _ when key.StartsWith("fan.", StringComparison.Ordinal) => SetupSpeed.Text,
            _ when key.StartsWith("pump.", StringComparison.Ordinal) => Pump.Text,
            _ when key.StartsWith("board.", StringComparison.Ordinal) => BoardTemperatures.Text,
            _ => key
        };
        var title = benefit == BoardBenefit.Confirmed ? SetupConfirmed.Text : SetupLikely.Text;
        return string.Join(" · ", keys.Select(Label).Distinct().Prepend(title));
    }
}
