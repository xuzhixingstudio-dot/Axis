# 自定义设备插图 / Custom device art

## 推荐在应用内选图 / Choose an image in Axis

在本机桌台选中设备，点「换张图片…」，选择你有权使用的本地 PNG、JPG 或 JPEG。原文件保持不变。执一按设备 ID 单独保存副本，即使没有配色或型号全是中文也可以用。自定义图优先显示，不增加可选配色。透明图保留轮廓，不透明照片使用圆角画框。模拟桌台和服务视图没有换图入口。

图片最多 24 MiB、3200 万像素，单边最多 16384 像素，解码像素预算 192 MiB。执一按拍摄方向转正，等比缩至长边不超过 1600 像素，仅将像素重新编码为 PNG，不复制 EXIF、GPS 或缩略图。请保留本机 NTFS 目录中的 `custom_<设备 ID 摘要>.png` 及其校验数据流，不要手动替换。校验失败时应用拒绝覆盖或回收该文件。

「恢复默认图」将应用保存的副本移入 Windows 回收站，重新显示下方手动配色图或内置矢量图。可在本次会话中点「撤销」恢复最近一次移除的图片。下一次成功换图、恢复默认或退出应用后，旧撤销操作失效。撤销使用内存中的副本，不会清空回收站。

On the local dashboard, select a device and choose **Choose image…**. Use a local PNG or JPEG you own or have permission to use. Axis leaves the original intact and saves a separate copy per device ID, independent of finish availability. Transparent cutouts keep their outline. Opaque photos get rounded corners. These actions are unavailable in simulation and service views.

Limits are 24 MiB, 32 megapixels, 16384 pixels per side and a 192 MiB decoded pixel budget. Axis applies orientation and fits the image within 1600 × 1600 without upscaling. Only pixels are re-encoded as PNG. EXIF, GPS and thumbnails are discarded. Keep the reserved `custom_<device ID digest>.png` files and their NTFS verification streams intact. Axis refuses to replace or recycle a copy that fails verification.

**Restore default** moves the app copy to the Windows Recycle Bin and reveals any matching manual artwork or the built-in vector. **Undo** restores the latest removal from memory until the next successful change or app exit. It leaves the Recycle Bin intact.

## 兼容手动配色图 / Manual finish artwork

仓库不附带厂商商品照片。没有图片时，执一自动绘制矢量图。请使用自拍、CC0 或已获得相应授权的透明 PNG，放入本机目录，无须修改安装包或提交 Git。

Axis ships with original vector art. Place your own photos or licensed transparent PNGs (e.g. CC0) in the local folder below. No rebuild or Git changes are needed.

```text
%LocalAppData%\UniHub\assets\devices\
```

1. 只有设备或匹配协议包已提供配色时才查图。优先使用 `<modelKey>-<colorway>.png`。型号键取设备的 Model，转小写，将连续的非 ASCII 字母数字替换为一个短横线，去掉首尾短横线。例如 `Studio Mouse 2` 和 `black` 对应 `studio-mouse-2-black.png`。
2. 其次查同目录的 `<slot>-<colorway>.png`，例如 `pointer-black.png`。槽位取设备 ID，DDC 显示器用 `monitor`。槽位图会在同槽位、同配色的已识别设备间共享，建议首选型号图。无配色或文件无效时使用矢量图。
3. 每张图片用 RGBA 格式，宽高各不超过 4096 像素，文件不超过 8 MiB。显示器专注页可配同名 JSON 标记屏幕区域，如 `{"screen":[0.05,0.04,0.95,0.80]}`，按左、上、右、下的相对坐标填写。请使用普通文件，勿使用符号链接。工作台或专注页会在下一轮读取时自动检测替换。

Use `<modelKey>-<colorway>.png` first. Lowercase the device Model, replace runs outside a–z and 0–9 with a single hyphen, then trim outer hyphens. For example, use `studio-mouse-2-black.png` for Studio Mouse 2 in black. A local `<slot>-<colorway>.png` is shared by matched devices in that slot (device ID, or `monitor` for DDC). Unknown finishes keep the vector. Use regular RGBA files up to 4096 × 4096 and 8 MiB. An optional matching JSON sidecar describes the display glass in normalized left, top, right, bottom coordinates. The next dashboard or focus poll picks up file changes.
