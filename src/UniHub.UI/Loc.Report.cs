namespace UniHub.UI;

internal static partial class Loc
{
    internal static readonly Entry Ignore = new("忽略", "Ignore");
    internal static readonly Entry IgnoreSelected = new("忽略所选", "Ignore selected");
    internal static readonly Entry IgnoreHint = new("同型号设备将一起忽略。可在「安全与诊断」中恢复。", "All devices of the same model will be ignored. Restore them in Safety & diagnostics.");
    internal static readonly Entry IgnoredCount = new("已忽略 {0} 种型号", "Models ignored · {0}");
    internal static readonly Entry IgnoredTitle = new("已忽略设备", "Ignored devices");
    internal static readonly Entry RestoreIgnored = new("恢复", "Restore");
    internal static readonly Entry RestoreIgnoredAll = new("全部恢复", "Restore all");
    internal static readonly Entry IgnoreLoadFailed = new("未能读取忽略列表，请检查文件后重新加载。", "Could not read the ignore list. Check the file and reload.");
    internal static readonly Entry ReportCount = new("还有 {0} 个设备没认出来", "{0} devices not recognized yet");
    internal static readonly Entry ReportOne = new("还有 1 个设备没认出来", "1 device not recognized yet");
    internal static readonly Entry ReportTitle = new("申请设备支持", "Request device support");
    internal static readonly Entry ReportHint = new("勾选需要支持的设备。名称只在本机显示。请核对下方原文，再自行粘贴到 GitHub 空白表单。", "Select devices. Names stay on this PC. Review the exact text below before pasting it into the blank GitHub form.");
    internal static readonly Entry ReportInterfaces = new("{0} 个接口", "Interfaces · {0}");
    internal static readonly Entry ReportModel = new("公开型号（选填，请勿填写姓名或序列号）", "Public model (optional, no names or serial numbers)");
    internal static readonly Entry ReportPreview = new("报告原文", "Report preview");
    internal static readonly Entry ReportChoose = new("请先勾选设备", "Select a device first");
    internal static readonly Entry ReportStale = new("设备列表已变化，请关闭后重新选择。", "The device list changed. Close and select again.");
    internal static readonly Entry ReportCopy = new("复制原文", "Copy text");
    internal static readonly Entry ReportSave = new("保存为文件…", "Save to file…");
    internal static readonly Entry ReportOpen = new("打开 GitHub 提交页", "Open GitHub form");
    internal static readonly Entry ReportClose = new("关闭", "Close");
    internal static readonly Entry ReportCopied = new("已复制", "Copied");
    internal static readonly Entry ReportSaved = new("已保存", "Saved");
    internal static readonly Entry ReportError = new("操作未完成，请重试。", "Could not complete this action. Try again.");
    internal static readonly Entry PackPick = new("导入识别包…", "Import recognition pack…");
    internal static readonly Entry PackOnly = new("仅用于识别设备，不会获得任何写入或控制权限。", "For identification only. No write or control permissions are granted.");
    internal static readonly Entry PackRecognizes = new("会识别以下设备", "Devices this pack recognizes");
    internal static readonly Entry PackConfirm = new("确认导入", "Import");
    internal static readonly Entry PackInvalid = new("请选择不超过 128 KB 的有效 UTF-8 JSON 只读识别包。", "Choose a valid read-only UTF-8 JSON pack up to 128 KB.");
    internal static readonly Entry PackFailed = new("未能导入，请检查是否已存在同名包或文件夹不可写。", "Import failed. Check for an existing pack or folder permissions.");
}
