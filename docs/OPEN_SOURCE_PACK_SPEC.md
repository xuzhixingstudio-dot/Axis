# 用 JSON 为执一 (Axis) 增加设备识别

设备使用已有协议族时，一份 JSON 就能增加型号识别和能力映射，无需编译 C#、安装抓包软件或运行脚本。协议包只描述已枚举的集合。新传输协议、读写命令和设备授权仍需独立审核的适配器。便携版和安装版随附内置协议包和 Schema。

## 从一个型号开始

1. 在安全页点击「导出脱敏硬件报告」，从 %LocalAppData%\UniHub\reports 中找到生成的 JSON，分享前仅保留要适配的条目。检查 JSON 后附到 GitHub Issue，另写公开型号、连接方式、期望能力和复现步骤。请勿附完整枚举日志、原始 EDID、硬件路径或带账号的截图。
2. 在 [内置包](../protocols/packs/) 找相近规则，按 [Schema](../protocols/schema/device-pack.schema.json) 新建小写文件名的 UTF-8 JSON。下例用虚构 PID 演示为已有 HID++ 族增加一个只读型号。替换为实测值，尚未验证的能力不要加入。
3. 保存为 `%LocalAppData%\UniHub\packs\example-pointer.json`。在安全页点击「重新加载协议包」，检查诊断和命中结果。确认匹配正确后，把文件提交到 `protocols/packs/`，PR 附档案、证据来源、许可和测试范围。只读、写后回读及恢复须分开记录。

```json
{
  "version": 1,
  "id": "example-pointer",
  "license": "MIT",
  "verifiedOnHardware": false,
  "forbiddenOpcodes": ["firmware", "bootloader", "flash", "ota", "bios", "vbios"],
  "rules": [
    {
      "model": "Example Pointer",
      "protocolFamily": "hidpp2",
      "vid": "046D",
      "pid": "BEEF",
      "usagePage": "FF00",
      "reportLength": 20,
      "permission": "read",
      "capabilities": ["battery"]
    }
  ]
}
```

## 匹配约定

每条规则独立描述一个集合或系统提供方。VID、PID、Usage Page、Usage 和芯片 ID 写四位十六进制，不带 `0x`。接口号、报告 ID 和长度用十进制整数。HID 长度包含 Windows 的报告 ID 字节。声明的匹配字段须同时满足，`reportId` 在枚举器提供时校验。一个物理设备的不同集合分开提交。

| 协议族 | 识别依据与限制 |
| --- | --- |
| `hid-feature-90`、`hid-io-65` | Viper 的 90 字节载荷对应 91 字节 Feature。Falchion 使用 MI_01 的 65 字节输入输出。接收器在线不代表外设已唤醒。 |
| `hid-ff04-64`、`usb-audio` | H9 II 以 FF04/0001、MI_05、64 字节识别。[H9/H7](https://github.com/penguinwokrs/openinzone/blob/main/docs/PROTOCOL.md) 和 [H5](https://github.com/ferloom/Wireless-Device-Battery-Monitor) 仅映射音频端点，不套用 H9 II 控制命令。 |
| `hid-ff00-761`、`lamp-array` | 主板 761 字节 Feature 预期 ID 为 80（0x50）。LampArray 使用 0059/0001，Omni 的 51 字节集合单独匹配。 |
| `hidpp2`、`via-raw` | [HID++](https://github.com/Logitech/cpg-docs/blob/master/hidpp20/README.rst) 短/长报告为 7/20 字节。[QMK Raw HID](https://docs.qmk.fm/features/rawhid) 默认 FF60/0061，32 字节载荷对应 Windows 33 字节。族命中不能证明协议版本或 VIA 已启用。 |
| `mccs` | 只传 EDID 产品标识，如 SNY0838。M10S 列出亮度、对比度、色温、RGB 增益等标准 VCP。列表用于发现，每项写入须由宿主另行核验，电源、显示模式保持只读。 |
| `nvml`、`pawnio` | NVML 枚举结果设 `Nvml = true` 并使用 PCI VID/PID。Super I/O 传数值芯片 ID，NCT6687-R 匹配 D592，[NCT679x](https://github.com/torvalds/linux/blob/master/drivers/hwmon/nct6775-platform.c) 用 FFF8 掩码忽略修订位。仅提供识别与能力线索。 |

- `Exact` 需要 VID/PID、EDID 产品标识或无掩码芯片 ID。其次是 `Family`，其余为 `Unknown`。同档先选约束更多的规则，再优先用户包，最后按包 ID 序和文件内规则顺序选取。
- 首次使用新 ID 可与内置包并存。同 ID 的合法用户包整体替换内置包，缺失或损坏时恢复内置版本。同目录按文件名序保留第一个合法同 ID 包。单文件最多 128 KiB、128 条规则。拒绝重复键、未知字段、路径穿越和重解析点，不递归读取。
- Track 1 的 `capabilities` 使用 Shared 标准能力名。Track 2 的可选 `declarativeControls` 仅接受 `surface.quality`、`dock.indicator`、`lighting.sleep`、`lighting.intensity`、`lighting.accent`、`lighting.mode`。只读规则只能绑定第一项。宿主决定控件类型、参数、限流和回读，不能覆盖标准 RGB 设置。
- `verifiedOnHardware` 记录基准设备的实测证据，不代表整个协议族都实测过。`controlled-write` 只是权限上限。用户包、族命中、未验证包均不可据此开放写入。禁止原始报文、任意操作、固件升级和访问 0451:ACE1、3679:0001、18D1:D002。

## 产品外观配色

规则可以声明这款产品有哪些颜色。它只决定界面显示哪张产品图，不发给设备，也不影响任何权限。

```json
"defaultColorway": "white",
"colorways": [
  { "key": "white", "label": "白", "swatch": "#F2F2F2" },
  { "key": "black", "label": "黑", "swatch": "#1F1F1F" }
]
```

- 只能写在有 `pid` 或 `displayEdid` 的规则里，族规则无法判断颜色。`key` 用小写字母、数字和连字符，最多 32 字符。`label` 最多 16 字。可选 `labelEn` 填写同一颜色的英文名，长度为 1–16 字符。一条规则最多 8 种颜色。`defaultColorway` 必须是其中之一，省略则显示该类设备的通用图。
- 生效顺序是用户手动选择、硬件识别、包默认。硬件报告了未声明的颜色时按包默认显示。更具体的规则没有声明颜色时，沿用下一条匹配规则的声明。
- 产品图命名为 `<槽位>-<key>.png`，放在 `%LocalAppData%\UniHub\assets\devices` 或应用目录的 `assets\devices`。槽位有 `pointer`、`he`、`headset`、`gpu`、`monitor`、`board`。找不到该颜色时用 `<槽位>.png`，再退到内置默认颜色，最后用矢量图。用户目录里只放一张 `<槽位>.png` 会替换全部颜色。
- 没有对应图片的颜色不会出现在切换控件里。图片须为 RGBA PNG，单边不超过 4096 px，文件不超过 8 MB，背景透明。
- 用户的选择存于 `%LocalAppData%\UniHub\device-colorways.json`，点「恢复自动」即删除该条。

## 宿主接入与脱敏

非提权宿主将受保护的内置包部署于应用目录下的 `protocols/packs`，也可显式传入可信绝对目录。刷新时用新快照替换匹配器，旧快照保持不变。不得由提权服务热加载用户代码或将匹配结果直接当作硬件命令。

```csharp
var report = new DevicePackLoader().Load();
var matcher = new ProtocolMatcher(report);
var result = matcher.Match(fingerprint);
var json = HardwareFingerprintExporter.Export(selectedFingerprints, matcher);
```

诊断 `report.Diagnostics` 仅在本机展示。导出器只返回 JSON 字符串，不访问硬件、不写文件、不上传。每条仅含 `vid`、`pid`、`interface`、`usagePage`、`reportLength`、`matchStatus` 和 `suggestedProtocolFamily`。建议族取自固定词表。序列号、用户名、路径、IP、EDID、包名和机型原文均不导出。硬件组合仍可能有辨识度，分享前只选必要设备。

## 净室贡献与许可

优先使用公开规格、自己有权取得的实测事实和脱敏样本。PR 记录出处、版本和独立验证方法。需要净室实现时，由记录者提炼行为规格，独立实现者依据规格编写并用样本验收。不要粘贴厂商程序、固件、密钥或第三方源码。包的 SPDX 标识仅覆盖有权授权的内容。仓库收录的 JSON 包统一采用 [MIT](../protocols/LICENSE)，本地扩展仍按各自声明处理。

- [MIT](https://opensource.org/license/mit) 要求在分发副本或实质部分时保留版权和许可声明。
- [MPL-2.0](https://www.mozilla.org/en-US/MPL/2.0/FAQ/) 按文件适用。分发时保留声明，按条款提供受覆盖文件及其修改的源码。独立新文件可另行许可。
- [GPL](https://opensource.org/license/GPL-3.0) 须核对具体版本。分发基于 GPL 代码形成的组合作品可能要求整体按 GPL 授权并提供相应源码。独立聚合与派生作品应分别判断。许可不明先提交事实和来源，暂不引入代码。
