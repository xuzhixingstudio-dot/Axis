namespace UniHub.UI;

internal static partial class Loc
{
    internal static readonly Entry PickImage = new("换张图片…", "Choose image…");
    internal static readonly Entry RestoreImage = new("恢复默认图", "Restore default");
    internal static readonly Entry UndoImage = new("撤销", "Undo");
    internal static readonly Entry ImageRestored = new("自定义图片已移入回收站，可在本次会话中撤销。", "Custom image moved to the Recycle Bin. You can undo this during this session.");
    internal static readonly Entry ImageInvalid = new("无法读取图片。请选用 24 MiB 以内、最多 3200 万像素的 PNG 或 JPG。", "Choose a valid PNG or JPG up to 24 MiB and 32 megapixels.");
    internal static readonly Entry ImageFailed = new("无法更改图片，请检查本机图片目录和回收站。", "Couldn’t change the image. Check the local image folder and Recycle Bin.");
}
