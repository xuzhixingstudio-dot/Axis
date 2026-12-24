# 主板 USB HID 灯效 · RGB Fusion 2 / Aura

**离线报文验收完成、待真机实测验证。** development 使用合成报文与模拟通道，尚未在 Windows 主板上读写。默认只读发现。没有宿主提供的独立灯效读数就不能写入、熄灯或恢复。解决方案、宿主打包和设备矩阵已纳入本插件。尚未开放界面控制。

## 识别范围

依据 OpenRGB 公开源码 `a4d6ce27d8c031390cefa133e18d0257e3b898f2`（GPL-2.0-or-later）的[技嘉探测表](https://github.com/CalcProgrammer1/OpenRGB/blob/a4d6ce27d8c031390cefa133e18d0257e3b898f2/Controllers/GigabyteRGBFusion2USBController/GigabyteRGBFusion2USBControllerDetect.cpp)与[华硕探测表](https://github.com/CalcProgrammer1/OpenRGB/blob/a4d6ce27d8c031390cefa133e18d0257e3b898f2/Controllers/AsusAuraUSBController/AsusAuraUSBController/AsusAuraUSBControllerDetect.cpp)。本插件只使用下表中的集合。长度含报告 ID。

| VID | PID | 允许进入的通道 |
| --- | --- | --- |
| 048D | 5702、8297 | FF89:00CC，64 字节 Feature |
| 0B05 | 18F3、1939、1AA6、1BED | 厂商页 FF00–FFFF，输入输出均为 65 字节 |
| 0B05 | 19AF | 仅 FF72:00A1，输入输出均为 65 字节 |
| 048D | 5701 | 仅在已有元数据中标记 Unverified |
| 0B05 | 1A52、1B11、1B8C | 仅在已有元数据中标记 Unverified |

末两行没有在上述主板表中找到对应证据。`Probe.Identify` 可提示待核，`Matches` 拒绝，`Enumerate` 不交付设备对象，禁止向其发送查询或灯效。不能依据芯片名称接近或 USB 厂商相同推断兼容性。

## 宿主接线

1. 仅在 Windows 调用 `Probe.Enumerate()`，或在宿主已有的安全枚举中用 `Probe.Matches(vid, pid, page, usage, inputBytes, outputBytes, featureBytes)` 筛选。项目共用的 WindowsHidMetadata 先排除禁区和异常父设备，零访问读取集合属性。枚举不发送报文。多路匹配要先确认物理主板和唯一集合。宿主每个控制器只建一个驱动，避免并用原厂软件或 OpenRGB。
2. 按 `BoardDevice.Family` 调用 `OpenFusion()` 或 `OpenAura()`。重新枚举确认路径和集合后打开共享句柄。查询需要可收发的句柄，打开本身不发送报文。调用 `Pull()` 获取 `Snapshot<T>.Info`。没有真实观测时 `Zones` 为空引用，表示未知，不能当成黑色。调用在工作线程串行执行，Aura 每次交换限时 750 ms，Windows Feature 调用为同步。
3. 真机核准后才给 Open 传入 `WritePolicy<FusionInfo>` 或 `WritePolicy<AuraInfo>`。同一物理设备的 `Read(info)` 须独立采集所有受管区，返回以逻辑区域号为键的 `ImmutableSortedDictionary<byte, Light>`，无法独立读取则返回 null。设备信息、配置、命令成功、缓存和目标值均不能证明灯效。公开源码里的查询没有提供完整的当前灯效读回，本模块没有内置该观测来源。严禁用回显代替。宿主须核准主板映射、灯带长度和当前协议模式，排除不支持或无法无损恢复的区域。首次有效快照保留为本次接管基线。
4. `Authorize(freshSnapshot, changes)` 在每组写入前核验会话、权限、独占写入归属、维护状态和用户确认，拒绝即不发灯效。回调需快速完成，不能重入驱动。使用 `SetZone(zone, light)`、`SetAll(light)`、`Off()`、`Restore()`。全区限于已确认并纳入回读的区域。写前重查设备和整组状态，写后再次独立采样。检查 `WriteResult.Verified`、`Target`、`Actual` 和 `Warning`。发现外部变化、失配、断开或部分写入失败即停写，IO 异常交宿主显示，禁止自动重试或假定已回滚。
5. 普通 `Pull()` 不解除故障。用户明确重试后 `Retry()` 只重新读取和检查，不自动重发。设备标识、配置或区域集合变化时重新核准并接管。维护、拔出和退出时调用 `Release()` 或 `Dispose()`，等串行操作结束，关闭句柄并丢弃快照。重连必须重新 Open 和 Pull。释放不自动恢复灯光。

## 技嘉报文

依据[结构和区域选择](https://github.com/CalcProgrammer1/OpenRGB/blob/a4d6ce27d8c031390cefa133e18d0257e3b898f2/Controllers/GigabyteRGBFusion2USBController/GigabyteRGBFusion2USBController.h)、[信息读取、计时和提交](https://github.com/CalcProgrammer1/OpenRGB/blob/a4d6ce27d8c031390cefa133e18d0257e3b898f2/Controllers/GigabyteRGBFusion2USBController/GigabyteRGBFusion2USBController.cpp)、[区域编号](https://github.com/CalcProgrammer1/OpenRGB/blob/a4d6ce27d8c031390cefa133e18d0257e3b898f2/Controllers/GigabyteRGBFusion2USBController/GigabyteFusion2USB_Devices.h)及[亮度限制](https://github.com/CalcProgrammer1/OpenRGB/blob/a4d6ce27d8c031390cefa133e18d0257e3b898f2/Controllers/GigabyteRGBFusion2USBController/RGBController_GigabyteRGBFusion2USB.cpp)。以下位置从 0 开始。

- 查询只发送 `CC 60` 加零填充，再 GetFeature `CC`。产品号与设备号位于 1、2，版本按 4–7 顺序显示，12–39 为描述。44、48、52 起分别是两路 D_LED 和板载校准，56 起为小端芯片 ID。校准必须为 B/G/R 三个不同的 0、1、2 偏移，保留字节为零。未知校准禁止对应区写入。绝不重写校准、灯数、持久化设置，启动不复位控制器。
- 区号 0–7 对应 `CC 20` 至 `CC 27`，2 起为小端单区掩码。仅支持已验证的标准布局，5、6 对应 D_LED1、D_LED2，5V 灯带须已在内置效果模式。不发送会影响其他通道的模式切换。11 为模式，12 为亮度，14–16 为 BGR。静态 1、脉冲 2、闪烁 3、循环 4，熄灯用零亮度静态黑。常规亮度 0–255，脉冲上限 100。速度档 0–9 从快到慢，22、24、26 起为小端 16 位定时值，循环在 30 写 7。每批仅一次 `CC 28`，掩码仅含本次区域。

## 华硕报文

依据[USB 查询与直控](https://github.com/CalcProgrammer1/OpenRGB/blob/a4d6ce27d8c031390cefa133e18d0257e3b898f2/Controllers/AsusAuraUSBController/AsusAuraUSBController/AsusAuraUSBController.cpp)、[主板命令表](https://github.com/CalcProgrammer1/OpenRGB/blob/a4d6ce27d8c031390cefa133e18d0257e3b898f2/Controllers/AsusAuraUSBController/AsusAuraUSBController/AsusAuraMainboardController.h)、[主板实现](https://github.com/CalcProgrammer1/OpenRGB/blob/a4d6ce27d8c031390cefa133e18d0257e3b898f2/Controllers/AsusAuraUSBController/AsusAuraUSBController/AsusAuraMainboardController.cpp)和[手动保存路径](https://github.com/CalcProgrammer1/OpenRGB/blob/a4d6ce27d8c031390cefa133e18d0257e3b898f2/Controllers/AsusAuraUSBController/AsusAuraUSBController/RGBController_AsusAuraMainboard.cpp)。

- `EC 82` 应答 `EC 02`，2 起为 16 字节版本。`EC B0` 应答 `EC 30`，4 起为 60 字节配置表。表内 1B 是固定灯数，1D 是其中的 RGB 接口数，02 是可寻址接口数。固定灯合为一个逻辑区，后接各 ARGB 区。这里只实现上游的默认通道映射，AULA3-AR32 将 ARGB 效果通道从 0 起排、固定区排最后。上游也能查询特殊布局，未核实与此映射一致的设备必须保持只读。不自动切换 Gen1。
- `EC 35` 在 2 放效果通道、5 放模式，熄灯 0、静态 1、呼吸 2、循环 4、彩虹 5。`EC 36` 在 2–3 放大端 16 位灯掩码，5 起按全局灯位置写 RGB。超出掩码即拒绝。静态、呼吸和直控静态将亮度折算到 RGB，读回以折算后颜色及亮度字段 255 表示。其他模式无独立亮度或速度参数。
- 显式 `DirectStatic` 仅发送同色静态。先以 `EC 35` 选择 FF，再用 `EC 40`，固定直控通道 4、ARGB 0–3。3 为偏移、4 为本包灯数、5 起为 RGB，每包最多 20 灯，最后一包在 2 置位 80。本实现限制 1–255 灯，固定区必须与配置灯数相等。
- 在这版主板源码中没有用 `EC 3B` 设色的依据。`EC 3F 55` 由手动保存路径调用，涉及持久化，普通灯效不需要它。两者均被写入白名单拦截，禁止关机效果和保存。无通用原始指令入口。

## 复验

[fixtures/sample.json](fixtures/sample.json) 按上述源码字段独立构造，全为合成数据，不含真实标识或抓包。清单记录样本 SHA-256，不能代替宿主签名校验。测试覆盖完整报文、匹配反例、状态变化、失配、恢复和释放。真机仍需按具体主板验证 HID 集合、版本、布局、读取来源、颜色顺序和独占性，确认后分区小范围测试并记录恢复结果。

```sh
dotnet build src/adapters/UniHub.Adapter.BoardRgbVendors -c Release
dotnet build tests/UniHub.Adapter.BoardRgbVendors.Tests -c Release
dotnet test tests/UniHub.Adapter.BoardRgbVendors.Tests -c Release --no-build
```
