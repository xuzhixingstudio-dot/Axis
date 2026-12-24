# QMK / VIA Raw HID 键盘

此插件对接 VIA v9–v12。development 的验证使用合成报文和有状态的模拟键盘。尚未对 Windows HID、具体型号、真实亮度量化或断电持久性作出验证。不要从品牌或 VID/PID 推断该设备已经实测。

## 协议和禁区

以 QMK 的 [v9](https://github.com/qmk/qmk_firmware/blob/0.17.0/quantum/via.h)、[v10](https://github.com/qmk/qmk_firmware/blob/0.18.0/quantum/via.h)、[v11](https://github.com/qmk/qmk_firmware/blob/0.19.0/quantum/via.h)、[v12](https://github.com/qmk/qmk_firmware/blob/0.21.0/quantum/via.h) 和 [v12 收发实现](https://github.com/qmk/qmk_firmware/blob/0.21.0/quantum/via.c) 为准。所有数字命令均为十六进制。

**07 写灯，08 读灯，0A 重置 EEPROM，0B 跳入 Bootloader。** 用 07 探测会误写。通用构造器禁止 07、08。只有显式声明灯光类型且版本匹配的键盘才能走专用灯光路径。裸 08、错误通道、未知字段、读取夹带值均拒绝。0A、0B、重置键位或宏、保存灯效、整块改键及其他未列入白名单的操作在构造和发送前均拒绝。没有任意原始包写入口。

[标准 Raw HID](https://docs.qmk.fm/features/rawhid) 使用 FF60/0061，32 字节零填充。Windows 输入输出各 33 字节，前缀为 Report ID 0。以下按去掉前缀的载荷描述，多字节整数均为大端序。

| 命令 | 参数和应答 |
| --- | --- |
| 01 / 11 | 分别返回两字节版本、单字节动态层数。版本越界或层数为零立即停止。 |
| 04 / 05 | 层、行、列各一字节，随后是两字节键码。05 必须回显请求，另发 04 验证。 |
| 12 | 两字节字节偏移、单字节长度，每次最多 28 字节。按层、行、列顺序读满矩阵。 |
| 08 / 07，v9–v10 | 亮度、模式、速度、颜色分别为 80、81、82、83。 |
| 08 / 07，v11–v12 | 通道 02 为 RGBLight，03 为 RGB Matrix，随后字段 01–04 依次为亮度、模式、速度、颜色。 |

颜色字段仅含 H、S，V 来自亮度。亮度 0–255 双向四舍五入到 0–100%。设置 HSV 按需先写 H、S，再写 V，每次都独立读回全组，第一步失配即停。固件量化也会按实值报告差异，不自动重试或补偿。模式和速度保留固件原值，模式上限取自可信定义。要显示静态色，按该板已核实的静态模式单独调用 `SetMode`，再调用 `SetHsv`，调色本身保留模式。未发送灯光保存命令，单键改键可能由固件直接持久化。

[常用键码](https://github.com/qmk/qmk_firmware/blob/0.21.0/quantum/keycodes.h)和[单修饰键](https://github.com/qmk/qmk_firmware/blob/0.21.0/quantum/quantum_keycodes.h)通过 `Codec.KeyName` 展示。未识别的 16 位值原样显示为十六进制。写入仅允许常用基础键、单修饰组合、透明和禁用。宿主选择可编辑的物理键时应保留未支持的层切换和其他特殊键，避免无法恢复。

## 宿主接线与验收

P1 宿主在安全枚举后按物理设备匹配唯一 Raw HID 集合。通过 `ReadOnlyKeyboard` 只查 01 版本和 11 层数，两条查询共用 750 毫秒预算，完成后立即关闭流。友好名称来自清理后的系统产品描述。VIA、Vial 或已知配置助手运行时仅识别，不打开协议流。每次发送前复核会话、维护、释放、冲突和连接代次，断连、错包或超时即停止。以下是独立 Driver 的用法，P1 宿主不接入矩阵、灯光、宏或写入接口。

1. 适配器随宿主编译发布，独立插件验签仍是后续目标。工程仅引用 UniHub.Shared，链接仓库的 WindowsHidMetadata.cs，在本程序集内复用只读枚举与设备祖先过滤。不要从用户包导入写权限。
2. Windows 后台线程遍历 `Probe.Enumerate()`。为每个候选分别创建 `new Driver(device)`，先调用 `Pull()` 核对版本和层数。该接口也可能属于非 VIA 设备，单个设备超时、拒绝访问或应答不合法时隔离该候选。不要按 VID/PID 选第一把同型号键盘。
3. 从经过核实的 [VIA 键盘定义](https://caniusevia.com/docs/specification/)提供 VID、PID、版本、矩阵行列和灯光类型，调用 `Pull(boardDefinition)`。协议无法直接返回矩阵形状，缺少定义时只返回版本和层数。仅使用主机批准的定义，初次让 `AllowRemap`、`AllowLighting` 保持默认关闭。按 `Snapshot.KeyAt(new Position(layer, row, column))` 读取缓存，`ReadKey` 发独立查询，坐标从零开始。
4. 按明确的设备授权和实机验收分别启用写入。每次操作确认后调用 `SetKey`、`SetBrightness`、`SetMode`、`SetSpeed` 或 `SetHsv`，传 `confirmed: true`。先比对基线，失配显示返回的 `Target`、`Actual` 和 `Outcome`，对应组降为只读。用户主动重试时重新 `Pull(boardDefinition)`。超时、断连、应答错误会清空状态、释放句柄并抛出异常，写入结果未知时必须重新读取，禁止补发。
5. 维护或让出设备调用 `Release()`，重新接管须再次 Pull。移除设备时 `Dispose()`。每次 Windows 交换超时为 750 毫秒。实机验收应记录初始值、单次变更、独立回读、恢复原值与再次回读，并验证原厂软件能在释放后重新接管。

独立回归入口为 `dotnet test tests/UniHub.Adapter.QmkVia.Tests -c Release`。fixtures/via.json 为独立合成的报文前缀，未包含设备路径、序列号或真人键位。

## 板载宏工作室

`Pull(definition)` 完成版本握手后，调用 `PullMacros(deviceId)` 读取槽位数（0C）、缓冲区长度（0D）和全部分块（0E）。0E 与 0F 均为两字节大端偏移、单字节长度和最多 28 字节的内容。槽位以零结尾，显示占用含每槽一个终止字节。绑定由已读矩阵解析，名称为槽号，写宏不修改键位。没有定义时可在 `Pull()` 后查询，不能写入或推断键位。

| VIA | 对应 QMK | 首个宏触发键码 | 槽内动作 |
| --- | --- | --- | --- |
| 9 / 10 | [0.17.0](https://github.com/qmk/qmk_firmware/blob/0.17.0/quantum/via.h) / [0.18.0](https://github.com/qmk/qmk_firmware/blob/0.18.0/quantum/dynamic_keymap.c) | 5F12，16 个 | 01 / 02 / 03 后跟键码，无延迟指令 |
| 11 | [0.19.0](https://github.com/qmk/qmk_firmware/blob/0.19.0/quantum/via.h) | 7702，16 个。前两个留给 FN_MO13 和 FN_MO23 | 01 前缀 + TAP / DOWN / UP + 键码，或延迟 |
| 12 | [0.21.0](https://github.com/qmk/qmk_firmware/blob/0.21.0/quantum/via.c) | 7700 到 777F，受实际槽数限制 | 同上 |

[标准延迟](https://github.com/qmk/qmk_firmware/blob/0.21.0/quantum/dynamic_keymap.c)是 01 04、1 至 4 位 ASCII 十进制毫秒和竖线。更长时分段。仅确认固件使用单字节延迟时，可信定义可显式选择 `MacroDelayEncoding.SegmentedByte`，此时每段为 01 04 加 1 至 255 毫秒。不会尝试自动猜测。标准模式只声明执行一次，编辑器仅写配对的按下与抬起、轻按、受支持的延迟及 ASCII 文本。

`AllowMacros` 默认关闭。开启后，`WriteMacroSlot(command)` 校验确认标志、设备、同步时间、范围和编码。独立读取全缓冲并比对编辑前基线，仅替换目标槽位。原始备份保存在该驱动实例内。先设置并读回末字节 FF 以阻止 MCU 执行未完成的内容，分块写入并整块校验，最后清零末字节并再读全缓冲。任何失配停止操作，`MacroResult` 报告可用的偏移、目标和实值。未完成时固件可能暂停全部宏。恢复需同一设备、相同可信定义和明确确认，调用 `RestoreMacros(deviceId, confirmed: true)` 并核对回读。传输异常先重新 `Pull(definition)`。释放句柄保留本次备份，成功恢复、下一次有效写入或销毁实例时清除或替换。未提供 10 整库重置入口。

### 宿主与后续设备

- 每个键盘或鼠标的 `LivePeripheral.Read` 在 `Device.OnboardMacroBank` 返回当前已读快照。日常轮询复用已校验缓存。首次接管、重连或显式同步时重读。无证据则留空，不按品牌猜测。
- `LivePeripheral.PullMacros` 对接独立读取。`LivePeripheral.WriteMacroSlot` 接收已确认的 `WriteMacroSlot`，返回 `(result.Outcome, result.Bank)`。设备通道负责协议、容量和独立回读。禁止以请求内容代替回读。写入共享配置块时必须同步原有键位和配置的回读与停写。
- 只支持组合键的设备设置 `SupportsComboOnly = true`，每个物理目标映射一个槽位，在 `AssignedTargets` 标出目标。用修饰键按下、单主键轻按、修饰键逆序抬起表达组合。空步骤表示清空。禁止使用主机回放补足不支持的类型或循环。
- 当前正式宿主只读取 VIA 版本和层数。没有为未知键盘启用主动写入。development 测试为内存设备和合成报文。Windows 可运行 `UniHub.Host.exe --mode=mock --page=focus:3 --device=he` 查看工作室，`--mode=mock --page=focus:4 --device=mouse` 查看组合键。验证录制时切换窗口，确认返回后不会自动继续。清空仅修改草稿，确认写入后再同步检查。
