# 自定义设备插图 / Custom device art

仓库不附带厂商商品照片。没有图片时，执一自动绘制矢量图。请使用自拍、CC0 或已获得相应授权的透明 PNG，放入本机目录，无须修改安装包或提交 Git。

Axis ships with original vector art. Place your own photos or licensed transparent PNGs (e.g. CC0) in the local folder below. No rebuild or Git changes are needed.

```text
%LocalAppData%\UniHub\assets\devices\
```

1. 只有设备或匹配协议包已提供配色时才查图。优先使用 `<modelKey>-<colorway>.png`。型号键取设备的 Model，转小写，将连续的非 ASCII 字母数字替换为一个短横线，去掉首尾短横线。例如 `Studio Mouse 2` 和 `black` 对应 `studio-mouse-2-black.png`。
2. 其次查同目录的 `<slot>-<colorway>.png`，例如 `pointer-black.png`。槽位取设备 ID，DDC 显示器用 `monitor`。槽位图会在同槽位、同配色的已识别设备间共享，建议首选型号图。无配色或文件无效时使用矢量图。
3. 每张图片用 RGBA 格式，宽高各不超过 4096 像素，文件不超过 8 MiB。显示器专注页可配同名 JSON 标记屏幕区域，如 `{"screen":[0.05,0.04,0.95,0.80]}`，按左、上、右、下的相对坐标填写。请使用普通文件，勿使用符号链接。工作台或专注页会在下一轮读取时自动检测替换。

Use `<modelKey>-<colorway>.png` first. Lowercase the device Model, replace runs outside a–z and 0–9 with a single hyphen, then trim outer hyphens. For example, use `studio-mouse-2-black.png` for Studio Mouse 2 in black. A local `<slot>-<colorway>.png` is shared by matched devices in that slot (device ID, or `monitor` for DDC). Unknown finishes keep the vector. Use regular RGBA files up to 4096 × 4096 and 8 MiB. An optional matching JSON sidecar describes the display glass in normalized left, top, right, bottom coordinates. The next dashboard or focus poll picks up file changes.
