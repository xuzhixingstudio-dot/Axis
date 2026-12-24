using UniHub.Shared;

namespace UniHub.UI;

internal static partial class Loc
{
    internal static readonly Entry MacroSettings = new("设备设置", "Settings");
    internal static readonly Entry MacroTab = new("板载宏", "Macros");
    internal static readonly Entry MacroCombo = new("组合键", "Shortcut");
    internal static readonly Entry MacroTitle = new("板载宏工作室", "Onboard Macro Studio");
    internal static readonly Entry MacroSafety = new("纯硬件板载存储 · 零软件注入", "Hardware playback only · No input injection");
    internal static readonly Entry MacroStorage = new("已用 {0} / {1} 字节", "{0} / {1} bytes used");
    internal static readonly Entry MacroSlots = new("已用 {0} / {1} 个槽位", "{0} / {1} slots used");
    internal static readonly Entry MacroSlot = new("槽位 {0} · {1}", "Slot {0} · {1}");
    internal static string MacroSize(int steps, int bytes) => English
        ? $"{steps} {(steps == 1 ? "step" : "steps")} · {bytes} {(bytes == 1 ? "byte" : "bytes")}"
        : $"{steps} 步 · {bytes} 字节";
    internal static readonly Entry MacroUnbound = new("未绑定", "Unassigned");
    internal static readonly Entry MacroClear = new("清空", "Clear");
    internal static readonly Entry MacroStart = new("开始录制", "Start recording");
    internal static readonly Entry MacroStop = new("停止录制 · {0}", "Stop recording · {0}");
    internal static readonly Entry MacroHint = new("仅录制按钮聚焦时采集，失焦即停。只追加完整按键，最多 {0} 步。", "Only the focused button records. Leaving it stops recording. Complete presses only, up to {0} steps.");
    internal static readonly Entry MacroLimit = new("已到录制上限，未完成的按键已舍弃。", "Recording limit reached. Incomplete presses were discarded.");
    internal static readonly Entry MacroDropped = new("未完成的按键已舍弃。", "Incomplete presses discarded.");
    internal static readonly Entry MacroUnsupported = new("此按键无法录制，已停止。", "Unsupported key. Recording stopped.");
    internal static readonly Entry MacroReal = new("真实延迟", "Real timing");
    internal static readonly Entry MacroFixed = new("固定延迟", "Fixed timing");
    internal static readonly Entry MacroNone = new("无延迟", "No delay");
    internal static readonly Entry MacroDelay = new("延迟毫秒", "Delay in ms");
    internal static readonly Entry MacroAddDelay = new("插入延迟", "Insert delay");
    internal static readonly Entry MacroAddKey = new("插入按键", "Insert key");
    internal static readonly Entry MacroAddCombo = new("添加组合键", "Add shortcut");
    internal static readonly Entry MacroSetCombo = new("替换组合键", "Replace shortcut");
    internal static readonly Entry ShortcutModifiers = new("修饰键（可多选）", "Modifiers (select any)");
    internal static readonly Entry ShortcutLeft = new("左 {0}", "L {0}");
    internal static readonly Entry ShortcutRight = new("右 {0}", "R {0}");
    internal static readonly Entry ShortcutLastClick = new("请先将标准层的另一个按键设为左键单击。", "Assign left click to another base-layer button first.");
    internal static readonly Entry MacroPrimary = new("主键", "Main key");
    internal static readonly Entry MacroRepeat = new("循环模式", "Repeat mode");
    internal static readonly Entry MacroOnce = new("执行一次", "Once");
    internal static readonly Entry MacroHeld = new("按住循环", "While held");
    internal static readonly Entry MacroToggle = new("切换循环", "Toggle");
    internal static readonly Entry MacroSteps = new("步骤时间轴 · {0} / {1}", "Timeline · {0} / {1}");
    internal static readonly Entry MacroEmpty = new("空草稿 · 可添加组合键或录制按键", "Empty draft · Add a shortcut or record keys");
    internal static readonly Entry MacroEmptyCombo = new("请选择主键和修饰键", "Choose a key and modifiers");
    internal static readonly Entry MacroUp = new("上移", "Move up");
    internal static readonly Entry MacroDown = new("下移", "Move down");
    internal static readonly Entry MacroPress = new("按下", "Press");
    internal static readonly Entry MacroRelease = new("抬起", "Release");
    internal static readonly Entry MacroTap = new("轻按", "Tap");
    internal static readonly Entry MacroWait = new("延迟", "Delay");
    internal static readonly Entry MacroPointer = new("鼠标键 {0}", "Mouse button {0}");
    internal static readonly Entry MacroAddText = new("插入文本", "Insert text");
    internal static readonly Entry MacroText = new("文本", "Text");
    internal static readonly Entry MacroImport = new("导入 JSON", "Import JSON");
    internal static readonly Entry MacroExport = new("导出 JSON", "Export JSON");
    internal static readonly Entry MacroFileError = new("无法读写宏文件，请检查格式、大小及设备支持的步骤。", "Cannot load or save the macro. Check file format, size and device support.");
    internal static readonly Entry MacroRestore = new("还原草稿", "Revert draft");
    internal static readonly Entry MacroSave = new("写入设备板载（写后回读校验）", "Write to device & verify");
    internal static readonly Entry MacroConfirm = new("将覆盖 {0} 的槽位 {1}，共 {2} 步。空草稿会清空该槽位。", "Overwrite slot {1} on {0} with {2} steps? An empty draft clears this slot.");
    internal static readonly Entry MacroInvalid = new("请检查按键配对、步数、延迟和设备容量。", "Check balanced presses, step count, delays and device capacity.");
    internal static readonly Entry MacroVerified = new("已写入并通过回读校验", "Written and verified");
    internal static readonly Entry MacroMismatch = new("回读失配，已停止写入。请核对槽位后重试。", "Readback mismatch. Write stopped. Check the slot before retrying.");
    internal static readonly Entry MacroFailed = new("写入未确认，请重新读取设备并核对草稿。", "Write unconfirmed. Read the device again and review the draft.");
    internal static readonly Entry MacroDirty = new("未写入", "Unsaved");
    internal static readonly Entry MacroChanged = new("板载内容已改变。请先导出草稿，再还原并核对。", "Device data changed. Export your draft, then revert and review it.");

    internal static string MacroMode(OnboardMacroRepeatMode mode) => (mode switch
    {
        OnboardMacroRepeatMode.Once => MacroOnce,
        OnboardMacroRepeatMode.WhileHeld => MacroHeld,
        _ => MacroToggle
    }).Text;

    internal static string MacroAction(OnboardMacroStepKind kind) => (kind switch
    {
        OnboardMacroStepKind.KeyDown or OnboardMacroStepKind.MouseButtonDown => MacroPress,
        OnboardMacroStepKind.KeyUp or OnboardMacroStepKind.MouseButtonUp => MacroRelease,
        OnboardMacroStepKind.DelayMs => MacroWait,
        OnboardMacroStepKind.Text => MacroText,
        _ => MacroTap
    }).Text;
}
