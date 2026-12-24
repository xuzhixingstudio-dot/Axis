namespace UniHub.UI;

internal static partial class Loc
{
    internal static readonly Entry TryControl = new("试试控制它（试验）", "Try controls (experimental)");
    internal static readonly Entry Trial = new("试验", "Experimental");
    internal static readonly Entry TrialExit = new("退出试验", "Exit experiment");
    internal static readonly Entry TrialConsent = new("同意开启试验", "Allow experimental controls");
    internal static readonly Entry TrialScope = new("只调整这只鼠标的{0}。改动后有 15 秒保留或撤销。超时会先检查当前值，确认没有其他改动才会恢复。", "Adjust only {0} on this mouse. Keep or undo each change within 15 seconds. On timeout, Axis checks for other changes before restoring.");
    internal static readonly Entry TrialStop = new("关闭其他鼠标管理软件后再试。当前只能查看。", "Close other mouse utilities to try again. Controls are paused.");
    internal static readonly Entry TrialRead = new("无法确认当前设备或设置，暂时只能查看。", "The device or its settings could not be verified. Controls are paused.");
    internal static readonly Entry TrialMode = new("鼠标未处于电脑控制模式，执一不会替你切换模式。", "The mouse is outside host mode. Axis will leave its mode unchanged.");
    internal static readonly Entry TrialAgain = new("设备、连接或版本已变化，需要重新同意。", "The device, connection or version changed. Please allow controls again.");
    internal static readonly Entry TrialFault = new("未能核实设置，已暂停调整。请重新读取后再手动尝试。", "Could not verify the setting. Read it again before trying another change.");
    internal static readonly Entry TrialStorage = new("试验记录不可用，已暂停调整。", "Experimental records are unavailable. Controls are paused.");
    internal static readonly Entry TrialResult = new("目标 {0} · 实际 {1}", "Target {0} · Actual {1}");
    internal static readonly Entry TrialUndo = new("撤销", "Undo");
    internal static readonly Entry TrialKeep = new("保留", "Keep");
    internal static readonly Entry TrialUnconfirmed = new("尚未确认恢复，已停止调整。", "Restoration unconfirmed. No further changes will be made.");
    internal static readonly Entry TrialRecover = new("上次试验改过 {0} 的{1}（{2} → {3}），要恢复吗？", "The last experiment changed {1} on {0} ({2} → {3}). Restore it?");
    internal static readonly Entry TrialRestoreIdentity = new("无法核实原来的鼠标、固件或应用版本，暂时无法恢复。", "The original mouse, firmware or app version could not be verified. Restore is unavailable.");
    internal static readonly Entry TrialRestore = new("恢复为之前设置", "Restore previous setting");
    internal static readonly Entry TrialDismiss = new("保留现状（不再提示）", "Keep current setting and dismiss");
    internal static readonly Entry TrialInvalid = new("请选择鼠标支持的新数值。", "Choose a different value supported by the mouse.");
    internal static readonly Entry TrialBusy = new("正在核对上一次改动，请稍后再试。", "Checking the last change. Try again shortly.");
    internal static readonly Entry TrialFailure = new("操作未完成，请检查设备状态。", "Could not complete the action. Check the mouse status.");
    internal static readonly Entry TrialDpi = new("鼠标 DPI", "DPI");
}
