using UniHub.Shared;

namespace UniHub.UI;

internal static partial class Loc
{
    // Some live cards append a localized device type to the model. Keep the model itself intact.
    internal static string UpdateDevice(string model)
    {
        if (!English) return model;
        var split = model.LastIndexOf(' ');
        if (split > 0)
        {
            var suffix = model[(split + 1)..];
            if (suffix == Controller.Zh || suffix == CoolerDisplay.Zh)
                return model[..(split + 1)] + Reported(suffix);
        }
        return Reported(model);
    }

    internal static string UpdateTitle(FirmwareChannel channel) => English ? channel.TitleEn : channel.TitleZh;
    internal static string UpdateSteps(FirmwareChannel channel) => English ? channel.StepsEn : channel.StepsZh;

    internal static readonly Entry UpdateMenu = new("固件更新 / 维护", "Firmware updates / maintenance");
    internal static readonly Entry UpdateInProgress = new("正在维护设备，完成后请恢复接管", "Maintenance active · Resume when done");
    internal static readonly Entry UpdateCenter = new("固件更新中心", "Firmware update center");
    internal static readonly Entry UpdateSafety = new("执一释放设备后可下载官方工具或打开官网，不自动运行工具，绝不刷写固件。请核对型号。", "Axis releases the device and downloads the official tool or opens the site. It never auto-runs tools or flashes firmware. Check the model.");
    internal static readonly Entry UpdateSimulation = new("演练中的下载和验签均为模拟，不联网、不保存文件、不启动程序。", "Simulated download and signature check only. No network, files or programs are used.");
    internal static readonly Entry UpdateManual = new("手动维护", "Manual maintenance");
    internal static readonly Entry UpdateWeb = new("网页直更", "Web updater");
    internal static readonly Entry UpdateTool = new("独立工具", "Standalone tool");
    internal static readonly Entry UpdateBios = new("主板 BIOS", "Motherboard BIOS");
    internal static readonly Entry UpdateSupport = new("官方支持", "Official support");
    internal static readonly Entry UpdateMissing = new("暂无匹配的官方入口", "No matching official channel");
    internal static readonly Entry UpdateStart = new("安全让位并前往官方更新 ↗", "Release and open official site ↗");
    internal static readonly Entry UpdatePractice = new("模拟安全让位", "Simulate release");
    internal static readonly Entry UpdateRelease = new("设备句柄已释放", "Device released");
    internal static readonly Entry UpdateAuto = new("已归还硬件自动控制", "Automatic cooling restored");
    internal static readonly Entry UpdateCheck = new("让位状态未确认，请检查设备", "Release unconfirmed. Check the device.");
    internal static readonly Entry UpdateResume = new("更新完成，重新读取并恢复接管", "Update finished · Read again and resume");
    internal static readonly Entry UpdateChanged = new("已更新", "Updated");
    internal static readonly Entry UpdateSame = new("版本未变化", "Version unchanged");
    internal static readonly Entry UpdatePending = new("缺少版本读数，暂时无法比较", "Missing version data. Comparison pending.");
    internal static readonly Entry UpdateLaunchFailed = new("未能打开官方入口。请恢复接管后重试。", "Could not open the official site. Resume control and try again.");
    internal static readonly Entry UpdateFailed = new("操作未确认，请检查设备连接、维护和热控状态后重试。", "Action unconfirmed. Check the connection, maintenance and cooling status, then retry.");

    internal static readonly Entry ToolStart = new("释放并下载官方工具", "Release & Download Official Tool");
    internal static readonly Entry ToolPage = new("官方网页", "Official Page");
    internal static readonly Entry ToolFallback = new("改用官方网页", "Open Official Page");
    internal static readonly Entry ToolCancel = new("取消下载", "Cancel");
    internal static readonly Entry ToolLaunch = new("启动官方工具", "Launch Official Tool");
    internal static readonly Entry ToolFolder = new("打开文件夹", "Open Folder");
    internal static readonly Entry ToolRead = new("更新后复读版本", "Re-check Version");
    internal static readonly Entry ToolSigned = new("已验签 · {0}", "Verified · {0}");
    internal static readonly Entry ToolMockPublisher = new("执一演示", "Axis Demo");
    internal static string SignerBadge(string signer, bool live) => live
        ? ToolSigned.Format(signer)
        : ToolMockSigned.Format(signer == ToolMockPublisher.En ? ToolMockPublisher.Text : signer);
    internal static readonly Entry ToolMockSigned = new("模拟验签通过 · {0}", "Simulated verification · {0}");
    internal static readonly Entry ToolArchive = new("压缩包未验签，请核对后再解压", "Unsigned archive · Check before extracting");
    internal static readonly Entry ToolReused = new("已复用本地文件", "Reused local file");
    internal static readonly Entry ToolReleasing = new("正在释放设备…", "Releasing device…");
    internal static readonly Entry ToolConnecting = new("正在连接官网…", "Connecting to official site…");
    internal static readonly Entry ToolVerifying = new("正在校验文件…", "Verifying file…");
    internal static readonly Entry ToolProgress = new("{0} / {1} MB · {2} · {3} MB/秒", "{0} / {1} MB · {2} · {3} MB/s");
    internal static readonly Entry ToolStreaming = new("已下载 {0} MB · {1} MB/秒", "Downloaded {0} MB · {1} MB/s");
    internal static readonly Entry ToolOpenFailed = new("文件复验或打开失败，请检查文件或改用官网。", "Reverification or opening failed. Check the file or use the official site.");

    internal static string DownloadStatus(FirmwareDownloadProgress value)
    {
        const double mb = 1024 * 1024;
        return value.Phase switch
        {
            FirmwareDownloadPhase.Releasing => ToolReleasing.Text,
            FirmwareDownloadPhase.Verifying => ToolVerifying.Text,
            FirmwareDownloadPhase.Downloading when value.TotalBytes is > 0 and long total =>
                ToolProgress.Format((value.ReceivedBytes / mb).ToString("F1"), (total / mb).ToString("F1"),
                    ((double)value.ReceivedBytes / total).ToString("P0"), (value.BytesPerSecond / mb).ToString("F1")),
            FirmwareDownloadPhase.Downloading => ToolStreaming.Format((value.ReceivedBytes / mb).ToString("F1"), (value.BytesPerSecond / mb).ToString("F1")),
            _ => ToolConnecting.Text
        };
    }

    internal static string DownloadError(string? code) => (code switch
    {
        "Cancelled" => new Entry("下载已取消，可恢复接管。", "Download cancelled. You can resume control."),
        "NotFound" => new Entry("官网找不到该文件（404）。", "File not found on the official site (404)."),
        "RedirectBlocked" => new Entry("下载跳转不安全或次数过多。", "Unsafe redirect or too many redirects."),
        "InvalidMetadata" => new Entry("下载信息未通过检查。", "Download details failed validation."),
        "Html" => new Entry("官网返回了网页，未收到工具。", "The site returned a web page instead of a tool."),
        "WrongFormat" => new Entry("文件格式与预期不符。", "Unexpected file format."),
        "TooLarge" => new Entry("文件超出下载大小限制。", "File exceeds the download limit."),
        "Incomplete" => new Entry("文件下载不完整。", "Incomplete download."),
        "HashMismatch" => new Entry("文件 SHA-256 校验失败。", "SHA-256 check failed."),
        "SignatureVerificationFailed" => new Entry("数字签名无效或发布者不符，已拒绝此文件。", "Invalid signature or unexpected publisher. File rejected."),
        "UnsafePath" => new Entry("下载路径不安全，请检查文件夹。", "Unsafe download path. Check the folder."),
        "FileUnavailable" => new Entry("文件被占用或无法写入，请关闭旧工具并检查下载目录。", "File in use or inaccessible. Close the old tool and check the download folder."),
        _ => new Entry("下载失败，请检查网络或改用官网。", "Download failed. Check the connection or use the official site.")
    }).Text;
}
