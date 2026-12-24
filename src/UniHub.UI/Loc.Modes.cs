using UniHub.Shared;

namespace UniHub.UI;

public static class StartupLabels
{
    public static SafeLeaveResult Pending() => new(false, null, [new(Loc.LeavePending.Text, false, Loc.LeaveTimeout.Text)]);

    public static string PrivilegeWarning(bool unknown)
    {
        Loc.Select(UiSettings.Load(UiSettings.FilePath));
        return (unknown ? Loc.TokenUnknown : Loc.Elevated).Text;
    }
}

internal static partial class Loc
{
    internal static readonly Entry Elevated = new("检测到管理员权限。为保护设备，控制台未启动。请从开始菜单以普通用户身份重新打开。", "Administrator privileges detected. The console did not start. Open it from Start as a standard user.");
    internal static readonly Entry TokenUnknown = new("无法确认当前权限，控制台未启动。请以普通用户身份重试。", "Unable to verify privileges. The console did not start. Retry as a standard user.");
    internal static readonly Entry ControlMode = new("我的电脑（控制）", "This PC");
    internal static readonly Entry ViewMode = new("只看不改", "Read-Only");
    internal static readonly Entry MockMode = new("模拟桌台", "Mock Desk");
    internal static readonly Entry ReadingDesk = new("正在读取设备状态…", "Reading device status…");
    internal static readonly Entry PreparingDesk = new("正在准备模拟桌台…", "Preparing the mock desk…");
    internal static readonly Entry PausedDesk = new("当前由其他会话接管，已暂停真机控制。仍可切换到模拟桌台。", "Another session controls this PC. Hardware access is paused. You can still use Mock Desk.");
    internal static readonly Entry InactiveDesk = new("会话已锁定或断开，已暂停真机控制。解锁后可重试，或切换到模拟桌台。", "Session locked or disconnected. Hardware access is paused. Retry after unlocking or use Mock Desk.");
    internal static readonly Entry UnavailableDesk = new("无法安全连接设备。请重试，或切换到模拟桌台。", "Unable to connect to devices safely. Retry or use Mock Desk.");
    internal static readonly Entry LeaveCheck = new("安全检查", "Safety check");
    internal static readonly Entry LeavingDesk = new("正在等待操作结束并归还控制权…", "Waiting for operations and returning control…");
    internal static readonly Entry LeaveBlocked = new("安全检查未通过，已阻止离开", "Cannot leave safely");
    internal static readonly Entry LeavePending = new("等待设备操作", "Pending device operations");
    internal static readonly Entry LeaveRollback = new("显示回滚", "Display rollback");
    internal static readonly Entry LeaveExperiment = new("试验恢复", "Experiment restore");
    internal static readonly Entry LeaveExperimentFailed = new("鼠标试验尚未确认恢复，已停止写入。再次退出将保留恢复提示。",
        "Mouse settings could not be verified after restore. Writes stopped. Exiting again keeps the recovery prompt.");
    internal static readonly Entry LeaveProfile = new("恢复游戏配置", "Restore game profile");
    internal static readonly Entry LeaveCooling = new("归还自动控制", "Restore automatic cooling and power");
    internal static readonly Entry LeaveRelease = new("释放资源", "Release device resources");
    internal static readonly Entry LeaveNotVerified = new("未确认完成，请重试", "Completion unverified. Retry.");
    internal static readonly Entry LeaveTimeout = new("超时，未确认完成，请重试", "Timed out. Retry to verify completion.");

    internal static readonly Entry LeaveSize = new("显示尺寸回滚未确认，请重试", "Screen size rollback unverified. Retry.");
    internal static readonly Entry LeaveTopology = new("显示拓扑或 HDR 回滚未确认，请重试", "Display layout or HDR rollback unverified. Retry.");
    internal static readonly Entry LeaveGame = new("游戏配置未完整恢复，请检查设备连接和读写权限后重试", "Check device connections and permissions, then retry restoring the game profile.");
    internal static readonly Entry LeaveAuto = new("RestoreAuto 未确认", "RestoreAuto not confirmed");
    internal static readonly Entry LeaveListener = new("显示监听", "Display listener");
    internal static readonly Entry LeaveLedger = new("安全记录", "Safety record");
    internal static readonly Entry LeaveSave = new("安全记录未保存", "Safety record not saved");
    internal static readonly Entry LeavePrevious = new("上次安全操作仍未完成，请重试", "Previous safety check still running. Retry.");

    internal static Entry ModeName(AppRunMode mode) => mode switch
    {
        AppRunMode.LiveControl => ControlMode,
        AppRunMode.LiveReadOnly => ViewMode,
        _ => MockMode
    };

    internal static string LeaveFailure(SafeLeaveResult receipt)
    {
        string Translate(string text, Entry fallback)
        {
            if (!English || !text.Any(c => c is >= '\u3400' and <= '\u9fff')) return text;
            Entry[] labels = [LeavePending, LeaveRollback, LeaveProfile, LeaveCooling, LeaveRelease, LeaveTimeout, LeaveCheck,
                LeaveExperiment, LeaveExperimentFailed, LeaveSize, LeaveTopology, LeaveGame, LeaveAuto, LeaveListener,
                LeaveLedger, LeaveSave, LeavePrevious];
            return string.Join(" · ", text.Split(" · ").Select(part =>
                labels.FirstOrDefault(e => e.Zh == part).En ??
                (part.Any(c => c is >= '\u3400' and <= '\u9fff') ? fallback.En : part)));
        }
        var failures = receipt.Steps.IsDefault ? [] : receipt.Steps.Where(step => !step.Succeeded).ToArray();
        if (failures.Length == 0) return Translate(receipt.BlockedReason ?? LeaveNotVerified.Text, LeaveNotVerified);
        return string.Join("\n", failures.Select(step =>
            $"{Translate(step.Name, LeaveCheck)} · {Translate(step.Detail, LeaveNotVerified)}"));
    }
}
