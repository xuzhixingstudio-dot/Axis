<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/brand/axis-mark-dark.svg">
  <img src="assets/brand/axis-mark-light.svg" width="64" height="64" alt="执一">
</picture>

# 执一 (Axis)

**[图文使用说明](docs/USER_GUIDE.zh-CN.md)** · 3 分钟上手，跟着截图调屏幕、换耳机、管灯光。

> 「王者执一，而为万物正」——《吕氏春秋·执一》

**一个原生 Windows 11 控制中心，管理桌面上的硬件。**

用执一调节鼠标灵敏度和显示器亮度、切换音频输出，或将风扇控制交还硬件。桌面界面使用 WinUI 3 和 Win2D，不使用 WebView2 或 WinRing0。设备识别协议包采用 [MIT 许可](protocols/LICENSE)。

[English](README.md) · 简体中文 · [参与开发](CONTRIBUTING.md) · [安全说明](SECURITY.md) · [更新记录](CHANGELOG.md) · [源码仓库](https://github.com/xuzhixingstudio-dot/Axis)

**0.1.0 预览版 · Windows 11 x64 · .NET 10 · WinUI 3 / Win2D**

![执一浅色工作台，集中查看设备状态与常用控制](docs/screenshots/03-desk-light-zh.png)

<details>
<summary>查看深色工作台（英文界面）</summary>

![执一英文版深色工作台](docs/screenshots/02-desk-dark-en.png)

</details>

## 10 秒体验

下载便携包 `Axis-<版本>-win-x64-portable.zip` 或安装器 `Axis-Setup-*.exe`，先用 `SHA256SUMS.txt` 核对下载文件。解压或安装后，在程序目录打开普通权限 PowerShell，运行

```powershell
.\UniHub.Host.exe --mode=mock
```

点开鼠标，换一个 DPI 档位，查看模拟读数。体验无需安装驱动、服务或连接指定设备。模拟模式单独保存本地界面偏好。源码编译见[贡献指南](CONTRIBUTING.md)。

| 启动方式 | 实际行为 |
| --- | --- |
| 双击或 `--mode=live-control` | 读取真机状态，允许操作已支持的控件。首次双击就可能接触真实设备。 |
| `--mode=live-readonly` | 查看硬件、重载识别包、导出本地报告，禁止写入硬件。 |
| `--mode=mock` | 在模拟设备上体验界面。 |

## 哪些硬件能用

下面按实测证据分级。具体能做什么，请看对应控件和当前回读。

| 等级 | 例子 | 可用范围 |
| --- | --- | --- |
| Tier 1 · 真机验证 | Sony INZONE M10S、ROG Falchion Ace 75 HE 参考键盘、RTX 5090 D、MSI X870E GODLIKE | 已对部分显示器 VCP、键盘设置、显卡风扇与主板散热做过真机往返验证。不同固件、连接方式和驱动会影响结果。部分键盘数值会按硬件步进取整。 |
| Tier 1 · 部分真机验证 | Razer Viper V4 Pro、INZONE H9 II | 验证过接收器、连接或部分状态读取。外设休眠或无线链路断开时，部分操作不可用。写入能力逐项验证。 |
| Tier 2 · 通用协议族 | MCCS/DDC、NVML、PawnIO 传感器、LampArray、HID++、VIA Raw HID、USB 音频 | 可按特征匹配协议族，命中不会自动获得写权限。 |
| Tier 3 · 社区待扩展 | 未知型号、新传输方式、未经确认的固件 | 可先提交最小指纹。新增操作须开发适配器、审核并实机验证。 |

[设备支持矩阵](docs/SUPPORTED_DEVICES.md)列出了匹配规则与能力。Logitech HID++ 2.0 鼠标和 QMK/VIA 键盘目前只按 HID 接口信息识别，技嘉 RGB Fusion 2 和华硕 Aura USB 主板灯效插件默认锁定写入。Nuvoton NCT679x 和部分 ITE Super I/O 芯片通过 PawnIO 只读采样。以上均仅经离线验证，待社区真机确认。

适配器编译进应用。[JSON 协议包](docs/OPEN_SOURCE_PACK_SPEC.md)提供识别规则、外观和能力提示，不能加载代码、任意发包或提升权限。[架构设计](docs/ARCHITECTURE_RFC.md)中的插件独立验签是后续目标。

## 反作弊与安全

| 方案 | 设备访问 | 兼容与恢复 |
| --- | --- | --- |
| 原厂全家桶 | 服务与固件工具因厂商而异 | 以厂商和游戏规定为准。切换软件前请先释放设备。 |
| 传统 WinRing0 工具 | 使用旧式内核驱动 | 能否运行取决于系统与游戏策略，恢复方式取决于具体工具。 |
| 执一 | 普通权限桌面程序、可选 Session 0 服务、独立安装的 PawnIO | 不使用 WinRing0，不模拟键鼠输入，不注入游戏叠加层。提供释放设备与归还硬件自动控制入口。 |

本项目没有承诺反作弊认证或零风险。**不要为加载驱动而关闭安全防护。** 建议先用只读模式，换用原厂软件前先释放设备。

需要主板底层能力时，请从 [PawnIO 官网](https://pawnio.eu/)单独下载安装签名驱动，核对 Windows 显示的发布者。在安装向导中勾选后台服务，再用普通权限运行执一，到「安全」页检查驱动与服务状态。缺少前置条件时部分功能不可用。模拟模式无需服务。

安装器支持在受保护的原目录覆盖升级，先正常停服、关闭程序，再替换文件。勾选服务会重新启动，取消勾选会移除服务。卸载会保留 `%LocalAppData%\UniHub` 下的自建协议包、设备图和其他设置。其他 Windows 账户的个人自启项需在对应账户下管理。

## 三步提交硬件指纹

1. 以只读模式打开「安全 → 协议包与硬件识别」，点「导出脱敏硬件报告」。
2. 打开 `%LocalAppData%\UniHub\reports`，只保留目标设备的一条记录。检查并去掉序列号、路径、地址、原始 EDID 和个人信息。
3. 新建「设备指纹」Issue，附上这条记录、公开型号、连接方式和期望能力。本地试配见[协议包指南](docs/OPEN_SOURCE_PACK_SPEC.md)。

开发者可用[脚手架](scripts/new-adapter.ps1)预演创建只读适配器及独立测试。在仓库根目录运行 `pwsh ./scripts/new-adapter.ps1 -Id SampleVendorHid -Category Pointer -VendorName Acme -WhatIf`，去掉 `-WhatIf` 后生成文件。

## 许可

执一采用 [GNU GPL 第 3 版或后续版本](LICENSE)（`GPL-3.0-or-later`），不提供担保。设备识别包 `protocols/packs/*.json` 和固件更新目录 `protocols/firmware/catalog.json` 采用 [MIT 许可](protocols/LICENSE)。第三方二进制条款与源码见[许可清单](THIRD_PARTY_NOTICES.md)。公开版本不含厂商商品图。
