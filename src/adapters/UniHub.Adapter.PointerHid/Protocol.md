# Viper V4 Pro · MI_03 协议与接入

适用于 1532:00E5 有线及 1532:00E6 接收器。核对日期 2026-12-21。下表列出产品配置、诊断和公开枚举抓包涉及的命令。未证明的功能不分配操作码。Host 通过 PointerBinding 将设置映射为共享能力。

## 2026-12-23 Reference 首次在线实测

[脱敏 GET 载荷和逐项恢复](fixtures/viper-v4-awake-live.json)。MI_03 应答状态均为 02，现有长度、事务号和校验规则匹配。两端扩展版本均为 1.2.1.0，序列字段均非空，鼠标 00/82 未命中白色 RZ01-05630200，不能推断为黑色。00/B8 已连接，链路绿，三灯为连接质量、电量、回报率。电量 43%，未充电。

04/86 的 80 字节载荷只声明两档，分别为 800×800 和 2000×2000，第二档活动，04/85 一致。单槽 ID 1。追踪关闭，智能距离 2，非对称未启用，抬起和落下存值为 2 和 1。动态灵敏度关闭，预设 Classic。普通层八键均可解码，后侧键和底部 DPI 键向上循环档位，其余为对应鼠标动作。第二层八项查询均返回层 0，保留原有拒绝归属和写入的规则。

按次保存配置、修改、独立 GET、恢复、再 GET。活动档双轴 2000 → 2001 → 2000，1000 → 2000 → 1000 Hz，旋转关闭 0° → 开启 1° → 关闭 0°，休眠 300 → 360 → 300 秒，低电 30 → 35 → 30%。每次复读全部设置载荷均与基线一致。未写按键、追踪或动态曲线。

## 证据与差异

- [Synapse Web 型号清单](https://synapse.razer.com/dashboard/AvailableDevices.json) 将 229、230 对应到该型号。[产品入口](https://synapse.razer.com/products/229/) 加载 [main.b495d925.js](https://synapse.razer.com/products/229/static/js/main.b495d925.js)、[控件 9596](https://synapse.razer.com/products/229/static/js/9596.60449b45.chunk.js) 和 [Orca5+ 标定引擎 8953](https://synapse.razer.com/products/229/static/js/8953.e2e93df3.chunk.js)。本次 synapseweb.razer.com TLS 连接失败，转查上述官方公开站点。只分析静态资源，未连接网页到真机。可检索模块 78193、5315、84799、74465 和方法 getDockExtendedFirmwareVersion、setProximitySensorAngleTune、setSingleButtonAssignment。
- [OpenRazer #2760](https://github.com/openrazer/openrazer/issues/2760#issuecomment-4933462400) 的 [七组脱敏 USBPcap](https://github.com/user-attachments/files/29881488/viper-v4-pro-openrazer-2760-2026-07-10.zip) 来自 Synapse 4.0.662、固件 1.1.1.0。复核 pcap 的 enumeration、reconnect、wireless-config 和其余场景。另见 [已合入的 #2751](https://github.com/openrazer/openrazer/pull/2751)、[鼠标驱动](https://github.com/openrazer/openrazer/blob/master/driver/razermouse_driver.c)、[命令构造器](https://github.com/openrazer/openrazer/blob/master/driver/razerchromacommon.c)、[OpenMouse V4](https://github.com/OpenMouse-Project/mouse-protocol/blob/main/src/razer/v4.ts)。
- Viper V3 Pro 无线、部分 DeathAdder V3 与 V4 Pro 同用 polling_rate2 分支。[V3 Pro #2988](https://github.com/openrazer/openrazer/pull/2988)、[V4 Pro #2657](https://github.com/openrazer/openrazer/pull/2657)、[三灯 #2656](https://github.com/openrazer/openrazer/pull/2656) 说明 PID、接口、回报率和灯控均有差异。V4 以同型号抓包的 01 参数和接口 3 为准，不移植旁系 00 参数或旧周期表。
- **实际边界**。Web 两种连接均仅列 125、500、1000、2000、4000、8000 Hz。没有 250 Hz 的 V4 实证，不按除法外推 20。Web 声明 OBMSlots=1，实包 05/8A、80 均返回 01，81 返回 01 01。五个 DPI 档不等于五个板载配置。旋转控件范围为 −44 至 +44，步长 1，负数解码从 D4 开始。±45 没有同型号证据。DPI 的两份 Web 配置分别列步长 1 和 50，抓包精确回读 1234、12345、50000，按 1 DPI 处理。

## 传输

仅使用一个匹配的 MI_03，Usage 000C/0001，Input/Output/Feature 为 0/0/91。MI_04 FF13 仅作描述符识别。HID Feature ID 0，USB wValue 0300、wIndex 0003。下表偏移从 0 起。

| 字段 | USB 90 B | Windows 91 B |
|---|---|---|
| Report ID | 无 | 0，固定 00 |
| 状态、事务 | 0、1 | 1、2 |
| 剩余包、协议 | 2–3、4 | 3–4、5，单包全 00 |
| 参数长度、类、命令 | 5、6、7 | 6、7、8 |
| 参数区，未用补 00 | 8–87 | 9–88 |
| XOR、保留 00 | 88、89 | 89、90 |

XOR 覆盖 USB 2–87，即 Windows 3–88，含填充。事务号不参与。GET 也经 HidD_SetFeature 送请求，经 HidD_GetFeature 取响应。请求状态 00，响应 01 忙、02 成功、04 超时。约 60 ms 后读，忙只补读，最多八次。事务、类、命令、长度、校验和各选择字段须匹配。除 05/81 可变回包外按请求长度解码。04 不证明休眠，关机、失联也会出现。无线电量、充电、回报率在首次匹配超时后分别有 1E、1D、02 备用事务，SET 从不重发。

## 命令表

类与命令、字节均为十六进制，长度、档位和百分比为十进制。GET 参数只列非零选择字段，其余补零。P 为已核实的板载配置 ID 01。Reference 指本机，抓包指 #2760，Web 指上述公开资源与合成测试。读通不等于写通。

| 功能 | GET / SET | 长度及参数 | 证据 |
|---|---|---|---|
| 鼠标版本 | 00/81、00/87 | 2 字节主次版、4 字节主次内部保留 | 抓包，Reference 唤醒后成功 |
| 鼠标标识 | 00/82 | 22 字节，只识别已知产品色码 | 抓包，醒后一次，不保存文本 |
| 接收器版本 | 00/91、00/93 | 2、4 字节，同上。驱动取扩展版 | Reference |
| 接收器序列号 | 00/92 | 22 字节，只返回是否可读 | Reference |
| 无线连接 | 00/B8 | 1 字节，00 断开，01 连接 | Reference 断开，持久配对未知 |
| 接收器质量 | 07/96 | 1 字节，01 红、02 橙、03 黄、04 绿 | Reference 断开仍返回绿，连接后才展示 |
| 三灯 | 07/95、07/15 | 3 字节，左中右。00 关、01 电量、02 连接质量、03 回报率、04 DPI 档 | Reference，历史右灯往返 |
| 电量、充电 | 07/80、07/84 | 2 字节，00 后跟 0–255 电量或 00/01 充电态 | 抓包 |
| 当前 XY | 04/85 | 7 字节，00 X16 Y16 00 00，大端 | OpenRazer，V4 以档表为准 |
| DPI 档位 | 04/86、04/06 | GET 80，SET 3+7N。01、活动档从 1 起、N、N 组序号 X16 Y16 00 00。GET 序号从 1 起，SET 从 0 起。X/Y 大端 100–50000 | 抓包，单档及 2–5 档，切档写整表 |
| 高速回报率 | 00/C0、00/40 | 2 字节，P 后跟 40/10/08/04/02/01，依次对应上列六档 | 抓包，当前链路，未证实两个永久硬件寄存器 |
| 休眠 | 07/83、07/03 | 2 字节大端秒，60–900 步长 60 | 抓包 |
| 低电阈值 | 07/81、07/01 | 1 字节，(百分比 × 255 + 50) 整除 100，5–100%。Web 步长 5，超过 1 kHz 时禁用控件 | 抓包，未见独立省电回报率 |
| 槽位 | 05/8A、05/80、05/81 | 上限 1 B、数量 1 B、ID 表请求 80 B，返回数量和各 ID | 抓包 |
| 活动配置 | 05/84 | 1 字节。单槽由唯一 ID 确认，多槽只诊断 | Web 通用命令，无切槽 SET |
| 按键 | 02/8C、02/0C | 10 字节，P、物理键、层、功能、数据长度、5 B 数据 | 抓包及 Web，详见下文 |
| 旋转 | 0B/94、0B/14 | 3 字节，P、启用、带符号角度 | Web，抓包仅见 01 00 00 SET |
| 追踪开关 | 0B/83、0B/03 | 3 字节，00 04、启用 | Web |
| 抬起模式 | 0B/8B、0B/0B | 4 字节，00 04、01 智能或 04 非对称、距离减一（1–3） | Web |
| 非对称配置 | 0B/85、0B/05 | 10 字节，00 04、抬起减一、落下减一、6 B 零。抬起 2–26，落下 1–25 且低于抬起 | Web，未知尾部不覆盖 |
| 动态灵敏度 | 0B/90、0B/10 和 0B/91、0B/11 | 各 2 字节，P、启用或模式。Classic 00、Natural 01、Jump 02、Custom 03 | Web，抓包仅见关闭 |
| 曲线数据 | 0B/93、0B/13 | 37 字节，P 03 FA、样本偏移、数量、32 字节 little-endian float32。每页 8 点，末页偏移 F8、2 点加 24 B 零 | Web，32 页，逐页回读 |
| 仅记录 | 00/84、00/04、00/86、00/B3、0B/92、0B/12 | 模式读写 2 B、版本地区 3 B、左右手信息 1 B、曲线设置 3 B | 枚举或 Web 通用定义，驱动不调用 |

## 板载按键与组合键

MR-1 对 Synapse Web 229 官方脚本模块 `92663`、`81438`、`56676` 的核对表明，Viper V4 Pro 型号配置未启用 `macroGroup`。板载映射只支持单个动作，包括单键、8 位修饰键组合、鼠标键、白名单多媒体键和 DPI 切档等。不开启板载多步序列宏、连发或未知动作。组合键已做离线报文和驱动回放验证，尚未在 Reference 写入实测。

物理键 B 为左 01、右 02、中 03、后侧 04、前侧 05、滚轮上 09、下 0A、底部 DPI 60。层 L 为普通层 00、HyperShift 01。功能 00 禁用，01 单鼠标键，02 键盘映射，06 DPI（01 加、02 减、05 临时 XY 大端、06/07 循环），0A 白名单媒体键，0C 01 01 为 HyperShift 层键。

| 键盘映射 | 10 字节参数 |
|---|---|
| GET 02/8C | `01 B L 00 00 00 00 00 00 00` |
| SET 02/0C 与预期 GET 回读 | `01 B L 02 02 M K 00 00 00` |

M 对应 `ButtonBinding.Modifiers`。按 Ctrl、Shift、Alt、Win 的顺序，左侧位为 01、02、04、08，右侧位为 10、20、40、80，按位或组合。M 为 00 时沿用单键格式。K 是一个非零 USB HID Keyboard Usage ID（01–FF）。例如普通层前侧键绑定左 Ctrl + 左 Shift + S 时，参数为 `01 05 00 02 02 03 16 00 00 00`，91 字节 SET 报告的 XOR 为 `15`。

写前复读配置和原映射，禁止移除最后一个普通层主点击。写后独立 GET 逐字节核对全部 10 字节，包含配置、物理键、层、功能、长度、掩码、键码和尾部零。失配即停写，不重发 SET。#2760 的第二层 GET 请求带 01，但默认空映射回包的层为 00 且有残留数据。无法确认归属时不加入可写集合，写前复读层号不符也拒写，仍需对实际第二层改键抓包。

## 初始化与实机诊断

1. #2760 无线枚举依次出现 00/81、重复 82、86、04、B3，07/84、80，灯、休眠、接收器版本、档表、低电、角度，00/C0、07/96、83、00/87、04/86、07/81、0B/10。第二轮同步后 05/8A、80、81 与两层各八次 02/8C。重连场景在 00/C0 超时后出现 00/40、00/84、07/84、00/C0、00/04、07/80、00/93、00/87 和后续电源及轮询查询。原厂包含写操作，不回放原厂初始化。
2. 执一先 Pull，按固件、电量、充电、当前 XY、高速回报率、档表、休眠、低电顺序 GET。接收器诊断独立。高级读取须先有档表、回报率且各基础项均成功，再读扩展版本、槽位、角度、标定、动态模式和逐键映射。自定义曲线仅在启用时读取。任一无线超时停止扩展流程并撤销授权。没有强制唤醒、配对、固件或设备模式写入。
3. [Reference 早期离线样本](fixtures/viper-reference-synapse.json) 于 07:22:25 UTC 采集。首轮四帧未关联，质量忙，07:22:34 UTC 仅复读接收器五项。00/91 为 01 02，93 为 01 02 01 00，92 成功且非空，B8 为 00，07/96 为 04，95 为 02 01 03。序列号不保留原帧。鼠标 00/81、87、07/80（两事务）、84、04/85、86、00/C0、07/83、81 均为状态 04。未见有线 00E5。**设置写入 0 次**，无 DPI 或频率往返。三灯历史往返见[前次记录](fixtures/viper-v4-live-unlocked.md)。
4. 帧同步、独立省电频率和持久配对状态为 NeedsCapture。需在已连接的同型号上单项切换并获取前后 GET、SET、ACK 和恢复回读。没有可靠的同型号定义前不尝试推断命令。00/B8 只能说明当前连接。下文所述接口的首次在线验收见文首 2026-12-23 记录。

## Stage 2 接入

- 能力查询用 ViperSupport.Evidence(ViperFeature)。证据不是权限。基础档位用 Driver.Pull(true)、Stages、WriteStages、SelectStage（从 0 起）、WriteDpiXY。电源用 Battery、SleepSeconds、WriteSleep、LowBatteryPercent、WriteThreshold。接收器用 ReadReceiver、Indicators、WriteIndicators。Release 释放句柄。
- 高级面板按需调用 ReadSynapse，快照缺失的字段或按键保持不可写。WriteRotation、WriteTracking、WriteSensitivity、WriteButton 只接受类型化目标。每次修改前在同一句柄复读配置和旧值，逐包独立回读，失配停写，返回 Outcome。多包修改可能部分生效，调用方保留目标，重新 Pull 和 ReadSynapse 显示实际值再决定是否手动重试。单次快照不跨轮询、重连或已执行的编辑复用。
- SynapseCodec.Template、Interpolate 生成本地曲线。按控件的 PCHIP 保形三次插值在 1000 点网格取每个整数速度桶首样本，末值延展至 250 点。SensitivityMatcher.Match 输入当前 DPI、同物理距离下的参考位移与实测位移，仅计算目标，不写设备。
- 有线和无线分别配置 PollingPolicy。用 ActiveLink 与 WritePolling 指定当前通道，不写离线另一端。每台设备一个 SmartPolling，串行调用 ForegroundChanged(fullScreenGame, monotonicTime)，按 Due 预约 Tick(driver, monotonicTime)，重复事件不重置计时。仅从约定桌面档升频，仅恢复自己升高的档。结果含目标、实读、Outcome。失败保留必要的 RestorePending，先复读、必要时执行 Recheck，再由显式 Retry 调度恢复。宿主退出前发送退出事件并完成恢复。此处不监听前台，不在后台注入输入。
