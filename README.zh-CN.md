<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/brand/axis-mark-dark.svg">
  <img src="assets/brand/axis-mark-light.svg" width="64" height="64" alt="执一">
</picture>

# 执一 (Axis)

**用一个窗口调屏幕亮度、改音量、管外设。** 适用于 Windows 11 x64 · 0.1.0 预览版

[English](README.md) · **[图文使用说明](docs/USER_GUIDE.zh-CN.md)** · [设备支持](docs/SUPPORTED_DEVICES.md) · [参与开发](CONTRIBUTING.md) · [安全说明](SECURITY.md) · [更新记录](CHANGELOG.md) · [源码仓库](https://github.com/xuzhixingstudio-dot/Axis)

## 60 秒上手

1. **下载。** 在[官方发布页](https://github.com/xuzhixingstudio-dot/Axis/releases)展开 **Assets**，选 `Axis-Setup-*.exe`。如果还没有附件，请等正式发布。
2. **双击安装。** 核实来源后正常双击，按 Windows 提示授权。日常调亮度和音量，保留默认选项即可，无需安装热控服务。
3. **打开使用。** 从开始菜单打开 **Axis**，在工作台小幅拖动音量或亮度滑块。普通入口会读取真机，可调项目取决于你的设备。

**只想先玩 10 秒？** 安装完成页先别勾选打开程序。直接从开始菜单点 **执一（体验模式）**（英文安装为 **Axis (Demo Mode)**）。已经打开执一，就选 **工具 → 模拟桌台**。确认进入模拟桌台后，点鼠标，换一档 DPI，看看数字变化。不会改动真鼠标，也不需要驱动或服务。

「工具」里还可选 **我的电脑（控制）** 或 **只看不改**。1080p 屏幕开高缩放时，窗口会按可用空间调整布局。[查看模式和便携版说明](docs/USER_GUIDE.zh-CN.md#start)

> 预览版未签名。[SmartScreen 可能提示应用未被识别，智能应用控制（Smart App Control）可能直接拦截](docs/USER_GUIDE.zh-CN.md#windows)。遇到拦截请停下，不要关闭防护。若右键「以管理员身份运行」安装器，完成页可能无法恢复普通权限，请从开始菜单启动。

<details>
<summary>进阶校验与启动命令（可选）</summary>

**核对下载文件。** 从同一发布页下载 `SHA256SUMS.txt`，和安装器或 ZIP 放在一起。在下载文件夹地址栏输入 `powershell`，按回车。按实际文件名修改下方示例，选择对应的一行运行。

```powershell
(Get-FileHash -Algorithm SHA256 -LiteralPath '.\Axis-Setup-0.1.0.exe').Hash
(Get-FileHash -Algorithm SHA256 -LiteralPath '.\Axis-0.1.0-win-x64-portable.zip').Hash
```

用记事本打开清单，找到同名文件那一行。核对全部 **64 个十六进制字符**，字母大小写不限。找不到或对不上就不要运行。结果一致仅表示文件与清单相符，不能证明文件安全。[微软校验说明](https://learn.microsoft.com/zh-cn/powershell/module/microsoft.powershell.utility/get-filehash)

**直接指定启动模式。** 先退出已运行的执一。在 `%ProgramFiles%\UniHub` 或便携版解压目录打开普通权限 PowerShell，选一行执行。

| 模式 | 命令 |
| --- | --- |
| 我的电脑（控制） | `.\UniHub.Host.exe --mode=live-control` |
| 只看不改 | `.\UniHub.Host.exe --mode=live-readonly` |
| 模拟桌台 | `.\UniHub.Host.exe --mode=mock` |

</details>

![执一浅色工作台，集中查看设备状态与常用控制](docs/screenshots/03-desk-light-zh.png)

<details>
<summary>查看深色工作台（英文界面）</summary>

![执一英文版深色工作台](docs/screenshots/02-desk-dark-en.png)

</details>

> 「王者执一，而为万物正」——《吕氏春秋·执一》

执一使用 .NET 10、WinUI 3 和 Win2D，不使用 WebView2 或 WinRing0。设备识别协议包采用 [MIT 许可](protocols/LICENSE)。

## 哪些硬件能用

下面按实测证据分级。具体能做什么，请看对应控件和当前回读。

| 等级 | 例子 | 可用范围 |
| --- | --- | --- |
| Tier 1 · 真机验证 | Sony INZONE M10S、ROG Falchion Ace 75 HE 参考键盘、RTX 5090 D、MSI X870E GODLIKE | 已对部分显示器 VCP、键盘设置、显卡风扇与主板散热做过真机往返验证。不同固件、连接方式和驱动会影响结果。部分键盘数值会按硬件步进取整。 |
| Tier 1 · 部分真机验证 | Razer Viper V4 Pro、INZONE H9 II | 验证过接收器、连接或部分状态读取。外设休眠或无线链路断开时，部分操作不可用。写入能力逐项验证。 |
| Tier 2 · 通用协议族 | MCCS/DDC、NVML、PawnIO 传感器、LampArray、HID++、VIA Raw HID、USB 音频 | 可按特征匹配协议族，命中不会自动获得写权限。 |
| Tier 3 · 社区待扩展 | 未知型号、新传输方式、未经确认的固件 | 可先提交最小指纹。新增操作须开发适配器、审核并实机验证。 |

[设备支持矩阵](docs/SUPPORTED_DEVICES.md)列出了匹配规则与能力。受支持的 Logitech HID++ 2.0 鼠标和 QMK/VIA 键盘可提供只读状态，AMD 和 Intel 显卡可通过 D3DKMT 补充只读数据。技嘉 RGB Fusion 2 和华硕 Aura USB 主板灯效插件默认锁定写入。Nuvoton NCT679x 和部分 ITE Super I/O 芯片通过 PawnIO 只读采样。以上均仅经离线验证，待社区真机确认。

适配器编译进应用。[JSON 协议包](docs/OPEN_SOURCE_PACK_SPEC.md)提供识别规则、外观和能力提示，不能加载代码、任意发包或提升权限。[架构设计](docs/ARCHITECTURE_RFC.md)中的插件独立验签是后续目标。

## 反作弊与安全

| 方案 | 设备访问 | 兼容与恢复 |
| --- | --- | --- |
| 原厂全家桶 | 服务与固件工具因厂商而异 | 以厂商和游戏规定为准。切换软件前请先释放设备。 |
| 传统 WinRing0 工具 | 使用旧式内核驱动 | 能否运行取决于系统与游戏策略，恢复方式取决于具体工具。 |
| 执一 | 普通权限桌面程序、可选 Session 0 服务、独立安装的 PawnIO | 不使用 WinRing0，不模拟键鼠输入，不注入游戏叠加层。提供释放设备与归还硬件自动控制入口。 |

本项目没有承诺反作弊认证或零风险。**不要为加载驱动而关闭安全防护。** 建议先用只读模式，换用原厂软件前先释放设备。

需要更多传感器读数时，在安装版打开「工具 → 主板与处理器温度」，先看哪些读数可用。按提示核验并打开 [PawnIO](https://pawnio.eu/) 官方向导，选择 Official，再单独启用后台服务。可在「安全与诊断」检查状态。便携版不能在应用内提权安装，模拟模式无需服务。

安装器支持在受保护的原目录覆盖升级，先正常停服、关闭程序，再替换文件。已有服务默认保留，原先运行的会重新启动，原先停止的仍保持停止。只有明确勾选「移除已有的执一热控服务」或卸载应用时才移除服务。卸载会保留 `%LocalAppData%\UniHub` 下的自建协议包、设备图和其他设置。其他 Windows 账户的个人自启项需在对应账户下管理。

## 三步提交硬件指纹

1. 在真机桌台点「申请设备支持」，只勾选需要支持的未识别设备。也可以从「工具 → 安全与诊断 → 协议包与硬件识别」进入。
2. 核对「报告原文」，确认没有序列号、路径、地址或其他个人信息。点「复制原文」或「保存为文件…」，内容只在本机生成。
3. 点「打开 GitHub 提交页」，自行粘贴到空白表单，补充公开型号、连接方式和期望功能，再提交。执一不会自动上传。本地试配见[协议包指南](docs/OPEN_SOURCE_PACK_SPEC.md)。

开发者可用[脚手架](scripts/new-adapter.ps1)预演创建只读适配器及独立测试。在仓库根目录运行 `pwsh ./scripts/new-adapter.ps1 -Id SampleVendorHid -Category Pointer -VendorName Acme -WhatIf`，去掉 `-WhatIf` 后生成文件。

## 许可

执一采用 [GNU GPL 第 3 版或后续版本](LICENSE)（`GPL-3.0-or-later`），不提供担保。设备识别包 `protocols/packs/*.json` 和固件更新目录 `protocols/firmware/catalog.json` 采用 [MIT 许可](protocols/LICENSE)。第三方二进制条款与源码见[许可清单](THIRD_PARTY_NOTICES.md)。公开版本不含厂商商品图。
