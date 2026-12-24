# Reference 键盘协议核查

## Falchion Ace 75 HE · 0B05:1C7D

### Gear Link 7293 对照与 Reference 往返

**适用范围**　[机型清单](https://gearlink.asus.com/view/7293/manifest.json) 指向 m705、USB、1.00.25、构建 7293-1794792507-8420ef。静态核对 [main 设置页](https://gearlink.asus.com/view/7293/main-1.00.25-7293-1794792507-8420ef.js)、[命令与键表](https://gearlink.asus.com/view/7293/chunk-1.00.25-7293-1794792507-8420ef-qSs6sZ_M.js)、[公共常量](https://gearlink.asus.com/view/7293/chunk-1.00.25-7293-1794792507-8420ef-EyAEYd6l.js) 和 [preload](https://gearlink.asus.com/view/7293/preload-1.00.25-7293-1794792507-8420ef.js)。设备工厂选择 M705 → Zv，继承旧版磁轴协议。共用包也含其他设备的新版协议，不据此推定本机支持。本文是用户配置与诊断协议，排除升级、擦除、重置、宏和持久化操作。历史记录以各次当时结论为准。

**[实测证据](fixtures/falchion-gearlink-1to1-live.json)**　每项前单独扫描当前槽，备份普通层 83 键、Fn 82 项、逐键 AP/DZ/RT 各 83 项、十种灯效共 15 页、三个模拟灯效标志和 22 项其余状态，共 454 份不同 GET。每步先检查完整基线与槽位，再写一项、独立 GET、恢复、独立 GET、完整复扫。32 次中 28 次目标匹配，另 4 次复现非整档死区取整。32 次恢复均有完整 ACK，454 份复读逐字节相等。未跨槽、未保存、未改系统设置，未记录按键事件。未验证断电持久性。

相同的 32 份前置备份和 32 份恢复扫描在入库时逐份与 baseline 对比后去重。baseline 的键为省略报告 ID 及末尾填充的请求，左补一个 00 再右补零至 65 B，值为完整回复。runs 的 get 指向同一表，set / ack / readback 和 restore / restoreAck / restored 均为完整 65 B。多包以 packets 为准。changed 仅在另做写后全扫描时存在，列出相对基线的全部变化。差异为空仅表示这些可读配置零漂移。

| 真机项目 | 新值与独立 GET | 恢复值 |
| --- | --- | --- |
| End 触发点 | 1.50、1.41、1.51 mm。最后一次同时查到触发绑定内的 AP 跟随 | 1.40 mm |
| A 独立 RT、共用 RT、连续 RT | 按下/抬起 0.55/0.45 mm、共用 0.50 mm、连续开。连续位同时影响全局 | 独立 0.50/0.50 mm、连续关、逐键启用 |
| End 上/下死区 | 0.30/0.20、0.20/0.30、0.40/0.30 mm | 0.20/0.20 mm |
| End 非整档 | 下 0.25、上 0.25、上 0.29 均读回 0.20，上 0.31 读回 0.30 mm | 0.20/0.20 mm |
| 全局上/下死区 | 0.30/0.30、0.30/0.20 mm。第二次全局和 83 键共同变化 | 0.20/0.20 mm |
| End / Fn+End | 分别改为 Home，目标码 80 | 81 / 0 |
| 触控条模式、模式 1 启用位、后滑 | 1、关、滚轮上 488 | 2、开、滚轮下 489 |
| 拨杆模式、模式 1 启用位 | 1、关 | 0、开 |
| 灯效选择 | 分别选择呼吸、色彩循环、触发、彩虹、涟漪、星空、流沙、电流、雨滴，用各自已有灯效参数。查槽内当前模式和目标灯效页 | 每次回到静态 #A9C9FF 100% |
| 静态模拟灯效 | 开，25 03 与 25 0E 静态页偏移 19 同步为 1 | 两处均为 0 |

**死区根因**　相同指令、相同作用域下 29 → 20，30 → 30，31 → 30，符合向下取整到 0.10 mm。官方输入处理对 AP 用 Math.round(value × 100)，对上下死区用 Math.round(value × 10) / 10 × 100。0.25 mm 的旧实验确实有 ACK，设备按整档回读。新驱动拒绝非整档，保留 0.01 mm 的触发点精度。

#### 控制集合和设置表

唯一 MI_01、FF00/1、无 Feature，Windows 报告偏移 0 为 00，1–2 为命令，3–4 为小端索引 I，5 起为载荷 D，尾补零到 65 B。表内命令为十六进制，未写 I 时为零。K、T、AP、灵敏度、时间均为小端 u16，K/T 是 ROG 源/目标，距离为 0.01 mm，时间为 ms。标志和死区各 u8。旧版逐键回复不回显源键，一次只允许一个在途请求。25 02、25 06、25 22 的回复会覆盖 I。SET 回显本身不能证明已应用。

| 功能 | GET 与回复 | SET 与限制 |
| --- | --- | --- |
| 当前槽、连接、配列、SKU | 12 00 偏移 9/10/11 为槽数、灯效、当前槽。12 03、12 12、12 19 依次读连接、配列与地区、颜色 | 51 00 D=槽 1–6。主页面 changeProfile 直接传数值，槽 6 与早期取模假设不同。离线编码，未切槽 |
| Fn、轮询、WT、Aura 接管 | 25 28、12 15、25 3A、27 00 | 51 62、51 31、51 63、74 00。仅 Fn 有此前真机写证据，轮询索引 0/1/2/3 为 1/2/4/8 kHz |
| 触发点 | 25 05 全局，25 04 D=K，回复 AP | 51 50 D=AP，51 4F D=K AP。0.10–3.50 mm，须落在有效行程 |
| 死区 | 25 0A 全局，25 09 D=K。回复下、上 | 51 58 全局，51 59 逐键，D=[K] 下 上。0–0.50 mm，步进 0.10 mm。存在逐键覆盖时不开放整组写 |
| RT 总开关 | 25 00 | 51 5C 返回拒绝，保持只读 |
| RT 全局 | 25 22 I=独立位，D=页数、键数 u16、按下、抬起、连续、启用。25 23 I=页号左移 8，每页至多 8 键 | 51 5A I=独立位，D=页数、键数、连续、启用、灵敏度一或两项。51 5B I=本包键数，D=键列表。仅空表共用预设可写 |
| RT 逐键 | 25 06 D=K，回复 I=独立位，D=按下、抬起、连续、启用 | 51 54 I=独立位，D=K 连续 启用 按下 [抬起]。0.01–2.50 mm。连续位联动 25 22，仅允许无全局覆盖且唯一启用键手动切换 |
| Speed Tap | 25 01 开关，25 08 I=0/1，分别三对、两对 u16，0 或 FFFF 为空 | 51 55 D=K1 K2 启用，51 57 D=总开关。离线可构造多对，现场为空且关闭。仅提供手动关闭入口。未发现 m705 优先级选择字段 |
| 触控条 | 25 10 当前、25 11 四项开关、25 12 D=03 K → T | 75 02 D=模式，75 00 D=模式 开关，75 01 D=03 K T。K 为 C1 前滑、C2 后滑、C6 中部双击。无单点或长按独立设置证据 |
| 拨杆 | 22 01 当前、25 0B 状态。通用 25 0C D=03 K → T | 71 02 / 71 00 同触控条。通用 71 01 D=03 K T，A4/A5/A6 上中下。m705 页面仅开放模式 0 和 1，未使用通用自定义拨杆键 |
| WDL | 12 16 D=设备标志 | 73 00 D=开关。设备端接口仅离线检查，要求宿主明确未被 Windows 占用。不调整 Windows 设置 |
| 灯效 | 25 0E I=模式低字节与倒序页高字节，当前模式另查 12 00 | 51 2C I 同 GET。25 03 D=模式查模拟开关，51 2D D=模式 开关。仅静态模拟做过往返 |

设备上的快捷键 Fn+Win 处理 Win 锁，WindowLock 目标码 209。Alt+Tab、Alt+F4 通过服务 getGamingModeInfoType1 / setGamingModeType1 和 alt_tab、alt_f4 字段处理。页面从 localStorage 和翻译项生成配置槽标签。未找到独立 HID 槽名、非当前槽安全摘要或禁用组合键接口。无法预检 SOCD/DKS 的槽不切换。通用新版 25 A2/A4/A6/A9/AA 在本机未收到匹配回复。

#### 普通层、Fn 和高级触发

25 02 D=K，回复 I=类型。普通层使用物理索引，Fn 使用表中完整 16 位索引。写入 I=源索引。禁止把 USB Usage 或 JS 枚举当作 ROG 索引。

| 类型 | GET 载荷 | SET 载荷 |
| --- | --- | --- |
| 0 普通 | T AP | 51 21 T AP，保留同层 AP。普通与 Fn 两层已实测 |
| 1 Toggle | T AP，时长未返回，页面默认 200 ms | 51 22 T AP 时长 |
| 2 DKS | 起点 终点，随后 4 组 T 与 1 B 位置 | 51 23 起点 350 T 位置 序号，分别 1–4。位置由高到低每两位表示一段，保留原码 |
| 3 Mod Tap | 时长 按住目标 点按目标 | 51 24 分支 T 时长，先 0 按住后 1 点按，空目标 FFFF |

后三项只做解码和离线构帧。Toggle 不能验证时长，Mod Tap 涉及两个分包，DKS 与 SOCD 受项目单向关闭限制。未在用户配置上试写。宏、组合、服务动作与未知目标不能作为普通改键写入。

#### 灯效页与输入通知

模式 0 静态、1 呼吸、2 色彩循环、3 触发、4 彩虹、5 涟漪、6 星空、7 流沙、8 电流、9 雨滴。速度码见 FalchionLight.SpeedCodes。首包 D 起始为速度、亮度 0–100、标志（位 4 双颜色、位 0 随机）、方向、宽度。方向 0–7 从向右开始顺时针，8/10/11 中心扩散，12–15 中心收缩。FF 表示不适用。颜色为 R G B。

- 单页用 FF FF，随后主色、副色、背景色。全页保存和比较，包括零色。
- 彩虹和涟漪按 2、1、0 三页。首包追加色标数与两组位置/RGB，中包四组，尾包最后一组和背景。未用位置通常 FF，随机模式保留设备原始颜色。
- 流沙按 1、0 两页，每页三个 RGB，末页追加背景。
- 共用新版服务另有 C1 00 帧数与矩阵尺寸、C1 01 帧序号与每包至多 19 个 RGB、C1 02 交互层、C1 03 亮度、C1 04 通道值累加和 u32。25 34/35/36/37 分别查交互层开关、数据、亮度、校验结果。仅实现离线基础帧，m705 旧版页面没有对应的灯珠顺序与逐区原色 GET，不能安全备份或下发。键位索引不等于灯珠序号。
- 实时行程为 51 61 D=K，页面无参调用也会**开启**全键通知，不能把全零当成停止。界面每 30 秒续订，退出清理定时器和前端状态，未找到明确停止帧或主动轮询 GET。事件集合为 MI_02 FFC0/1，21 B 含报告 ID。去掉 ID 后首字节 7E，偏移 1–2 为 K，3–4 为行程。另有 73 DKS 序号、74 Mod Tap 类型、75/77 触发点、76 RT 开关、7C/7D RT 参数、82 游戏模式。仅提供选中键解码和可取消事件过滤，未打开 MI_02、未发送订阅，也未采样或落盘用户击键。
- 校准模式 80 27 D=K 开关，80 26 D=K 执行，回复 D=K 成功位。未找到独立状态 GET，无法备份传感器校准数据，仅离线编码和校验应答。

#### Stage 2 接入

宿主显式调用 Driver.ReadConfiguration()，返回 FalchionConfiguration，含 Status、Keys、GlobalRapidKeys、Lights、Analog。Keys 区分 Primary、Fn、ActuationMm、TopMm、BottomMm、Rapid。Driver.ApplyConfiguration(baseline, edit, confirmed) 接受 FalchionEdit 的 Actuation、Zones（空索引为全局）、Rapid、Remap、Mode、Enable、Gesture、Lighting、StaticAnalog、DeviceDynamicLighting、DisableSpeedTap。灯控须确认所有权，所有写入须显式确认。返回 FalchionEditResult 的 Outcome、Target 和 Actual。快照陈旧时拒写，回显或独立读取失配停写，禁止自动重放。请在后台按需调用，勿在渲染循环中全扫。沿用 Driver.SetActuation、SetRapidSensitivity、SetFnMode、SetStaticBrightness、SetStaticColor、Release、Reconnect。FalchionTravel.Decode 和 ObserveAsync 只消费宿主交付的无 ID 事件体。前台失焦、锁屏或离开页面须取消，最长 30 秒。UI 仍经共享契约与 IPC 接入。

#### Windows 物理索引表

命令包 Gs.NORMAL 与主页面 U2 对应 Reference 的布局码 1、地区 6，83 个键。USB 列为键盘页 Usage 十进制。Fn 与 Copilot 不假定单一 Usage。🔒 为页面 Z2 禁止修改的 Fn 键。X 和宽为官方画布坐标，标准键距 46，键帽高度 38。显示标签和宽度比例见 FalchionLayout。布局码 2 的 $2 为 84 键，在第 2 行以跨行 Enter（X 612，宽 72，高 86，索引 43）替换 Backslash，第 3 行原 Enter 改为 UK_HashTilde（USB 50，索引 42，Fn 40746），左 Shift 宽 51，后加 IntlBackslash（X 59，USB 100，索引 45，Fn 40749）。ISO 仅核对静态表。

| 行.列 | 键 | USB | ROG | Fn | X | 宽 |
| --- | --- | --- | --- | --- | --- | --- |
| 0.0 | Escape | 41 | 110 | 40814 🔒 | 0 | 38 |
| 0.1 | F1 | 58 | 112 | 40816 | 56 | 38 |
| 0.2 | F2 | 59 | 113 | 40817 | 102 | 38 |
| 0.3 | F3 | 60 | 114 | 40818 | 148 | 38 |
| 0.4 | F4 | 61 | 115 | 40819 | 194 | 38 |
| 0.5 | F5 | 62 | 116 | 40820 🔒 | 252 | 38 |
| 0.6 | F6 | 63 | 117 | 40821 🔒 | 298 | 38 |
| 0.7 | F7 | 64 | 118 | 40822 🔒 | 344 | 38 |
| 0.8 | F8 | 65 | 119 | 40823 🔒 | 390 | 38 |
| 0.9 | F9 | 66 | 120 | 40824 🔒 | 448 | 38 |
| 0.10 | F10 | 67 | 121 | 40825 🔒 | 494 | 38 |
| 0.11 | F11 | 68 | 122 | 40826 🔒 | 540 | 38 |
| 0.12 | F12 | 69 | 123 | 40827 🔒 | 586 | 38 |
| 0.13 | Home | 74 | 80 | 40784 | 644 | 38 |
| 0.14 | End | 77 | 81 | 40785 | 690 | 38 |
| 1.0 | Backquote | 53 | 1 | 40705 | 0 | 38 |
| 1.1 | Digit1 | 30 | 2 | 40706 🔒 | 46 | 38 |
| 1.2 | Digit2 | 31 | 3 | 40707 🔒 | 92 | 38 |
| 1.3 | Digit3 | 32 | 4 | 40708 🔒 | 138 | 38 |
| 1.4 | Digit4 | 33 | 5 | 40709 🔒 | 184 | 38 |
| 1.5 | Digit5 | 34 | 6 | 40710 🔒 | 230 | 38 |
| 1.6 | Digit6 | 35 | 7 | 40711 🔒 | 276 | 38 |
| 1.7 | Digit7 | 36 | 8 | 40712 | 322 | 38 |
| 1.8 | Digit8 | 37 | 9 | 40713 | 368 | 38 |
| 1.9 | Digit9 | 38 | 10 | 40714 | 414 | 38 |
| 1.10 | Digit0 | 39 | 11 | 40715 | 460 | 38 |
| 1.11 | Minus | 45 | 12 | 40716 | 506 | 38 |
| 1.12 | Equal | 46 | 13 | 40717 | 552 | 38 |
| 1.13 | Backspace | 42 | 15 | 40719 | 598 | 84 |
| 1.14 | Insert | 73 | 75 | 40779 🔒 | 690 | 38 |
| 2.0 | Tab | 43 | 16 | 40720 | 0 | 54 |
| 2.1 | KeyQ | 20 | 17 | 40721 | 62 | 38 |
| 2.2 | KeyW | 26 | 18 | 40722 | 108 | 38 |
| 2.3 | KeyE | 8 | 19 | 40723 | 154 | 38 |
| 2.4 | KeyR | 21 | 20 | 40724 | 200 | 38 |
| 2.5 | KeyT | 23 | 21 | 40725 | 246 | 38 |
| 2.6 | KeyY | 28 | 22 | 40726 | 292 | 38 |
| 2.7 | KeyU | 24 | 23 | 40727 | 338 | 38 |
| 2.8 | KeyI | 12 | 24 | 40728 | 384 | 38 |
| 2.9 | KeyO | 18 | 25 | 40729 | 430 | 38 |
| 2.10 | KeyP | 19 | 26 | 40730 🔒 | 476 | 38 |
| 2.11 | BracketLeft | 47 | 27 | 40731 🔒 | 522 | 38 |
| 2.12 | BracketRight | 48 | 28 | 40732 🔒 | 568 | 38 |
| 2.13 | Backslash | 49 | 29 | 40733 | 614 | 68 |
| 2.14 | Delete | 76 | 76 | 40780 🔒 | 690 | 38 |
| 3.0 | CapsLock | 57 | 30 | 40734 🔒 | 0 | 74 |
| 3.1 | KeyA | 4 | 31 | 40735 | 82 | 38 |
| 3.2 | KeyS | 22 | 32 | 40736 | 128 | 38 |
| 3.3 | KeyD | 7 | 33 | 40737 | 174 | 38 |
| 3.4 | KeyF | 9 | 34 | 40738 | 220 | 38 |
| 3.5 | KeyG | 10 | 35 | 40739 | 266 | 38 |
| 3.6 | KeyH | 11 | 36 | 40740 | 312 | 38 |
| 3.7 | KeyJ | 13 | 37 | 40741 | 358 | 38 |
| 3.8 | KeyK | 14 | 38 | 40742 | 404 | 38 |
| 3.9 | KeyL | 15 | 39 | 40743 | 450 | 38 |
| 3.10 | Semicolon | 51 | 40 | 40744 | 496 | 38 |
| 3.11 | Quote | 52 | 41 | 40745 | 542 | 38 |
| 3.12 | Enter | 40 | 43 | 40747 | 588 | 94 |
| 3.13 | PageUp | 75 | 85 | 40789 | 690 | 38 |
| 4.0 | ShiftLeft | 225 | 44 | 40748 🔒 | 0 | 97 |
| 4.1 | KeyZ | 29 | 46 | 40750 | 105 | 38 |
| 4.2 | KeyX | 27 | 47 | 40751 | 151 | 38 |
| 4.3 | KeyC | 6 | 48 | 40752 | 197 | 38 |
| 4.4 | KeyV | 25 | 49 | 40753 | 243 | 38 |
| 4.5 | KeyB | 5 | 50 | 40754 | 289 | 38 |
| 4.6 | KeyN | 17 | 51 | 40755 | 335 | 38 |
| 4.7 | KeyM | 16 | 52 | 40756 | 381 | 38 |
| 4.8 | Comma | 54 | 53 | 40757 | 427 | 38 |
| 4.9 | Period | 55 | 54 | 40758 | 473 | 38 |
| 4.10 | Slash | 56 | 55 | 40759 | 519 | 38 |
| 4.11 | ShiftRight | 229 | 57 | 40761 🔒 | 565 | 71 |
| 4.12 | ArrowUp | 82 | 83 | 40787 🔒 | 644 | 38 |
| 4.13 | PageDown | 78 | 86 | 40790 | 690 | 38 |
| 5.0 | ControlLeft | 224 | 58 | 40762 🔒 | 0 | 51 |
| 5.1 | MetaLeft | 227 | 59 | 40763 🔒 | 59 | 51 |
| 5.2 | AltLeft | 226 | 60 | 40764 🔒 | 118 | 51 |
| 5.3 | Space | 44 | 61 | 40765 | 177 | 275 |
| 5.4 | AltRight | 230 | 62 | 40766 🔒 | 460 | 38 |
| 5.5 | FN | — | 159 | 40863 🔒 | 506 | 38 |
| 5.6 | Copilot | — | 211 | — | 552 | 38 |
| 5.7 | ArrowLeft | 80 | 79 | 40783 🔒 | 598 | 38 |
| 5.8 | ArrowDown | 81 | 84 | 40788 🔒 | 644 | 38 |
| 5.9 | ArrowRight | 79 | 89 | 40793 🔒 | 690 | 38 |

### 历史记录


### 外观颜色 `12 19`（协议已核对，本机待实读）

- 官方 [m705 命令定义](https://gearlink.asus.com/view/7293/chunk-1.00.25-7293-1794792507-8420ef-qSs6sZ_M.js) 的 `getKeyboardSkuId` 发送 `12 19`（十进制 18、25），取回复数据第 4 字节，含报告 ID 时为偏移 5。只读，无写入对应项。
- 颜色表见 Gear Link [公共常量](https://gearlink.asus.com/view/7293/chunk-1.00.25-7293-1794792507-8420ef-EyAEYd6l.js)：`00` BLACK、`01` WHITE、`02` PINK、`03` RED、`04` BLUE、`F0` SPECIAL_EDITION。m705 自己的日志表只列出 00 和 01，因此熔岩红是否返回 `03` 须以实读为准。
- **`12 12` 末尾的 `06` 不是颜色**。官方代码把两个字节解析为 `{type, nation}`，即配列和地区，`06` 是中国区。国行的黑、白、红三色都会返回 `06`，不能据此判断颜色。
- 适配器采信 `01`–`04`。`00` 与固件未填写该字段无法区分，`F0` 不指明颜色，两者都交给用户选择或协议包默认。读到的原始码显示在键盘页「硬件与协议细节」的「外观色码」，便于核对。黑色样机实读为 `00` 后可放开该映射。
- 每次连接最多读两次，在参数读取成功之后进行。无回复不影响其他设置。

### Reference 单项写入与恢复

[脱敏 65 B 往返记录](fixtures/falchion-live-write-roundtrip.json)包含每项 SET、ACK、独立 GET 及恢复帧。唯一 MI_01 FF00/1，槽 6/6。每次从 [28 项读取基线](fixtures/falchion-75he-live.json) 开始，恢复并逐字节复核后才进行下一项。磁轴及 Fn 另比对 83 键的三组配置 GET（`25 04/09/06`），共 277 份。仅读取配置，无按键事件。未发送保存命令。

| 参数 | SET / GET | 实测 | 适配器 |
| --- | --- | --- | --- |
| 本体静态色 | `51 2C / 25 0E` | #A9C9FF → #10B981 → #A9C9FF | `SetStaticColor`，整数 0xRRGGBB |
| 本体亮度 | `51 2C / 25 0E` | 100 → 0 → 100% | `SetStaticBrightness` |
| 全局触发点 | `51 50 / 25 05` | 140 → 145 → 140，76 键跟随，7 个独立值未变 | `SetActuation` |
| 上下死区 | `51 58 / 25 0A` | 回显 19 19，读回仍为 14 14，恢复后 14 14 | 只读 |
| RT 总开关 | `51 5C / 25 00` | 关闭和恢复均回 00 FF AA，两次 GET 均为开启 | 只读 |
| RT 共用灵敏度 | `51 5A / 25 22` | 20 → 25 → 20，两份灵敏度相同，独立键未变 | `SetRapidSensitivity`，仅未启用且无键表的共用预设 |
| Fn 模式 | `51 62 / 25 28` | 开 → 关 → 开 | `SetFnMode` |

开放项两次 ACK 各自与对应 SET 完全相同。行程和灵敏度接口及结果单位为 0.01 mm。触发点范围 10–350，须高于上死区且不超过 350 减下死区。灵敏度范围 1–250。越界拒绝，避免静默改写用户目标。按 [m705 命令定义](https://gearlink.asus.com/view/7293/chunk-1.00.25-7293-1794792507-8420ef-qSs6sZ_M.js)，共用预设 SET 在偏移 10 发送一个值，GET 在偏移 8、10 返回两个值，须同时一致。仅接受独立位、连续位、启用位、页数和键数均为零的块，保持 RT 总开关原值。

Speed Tap 已关闭，遵守只允许关闭的约束。其他槽无法预检 SOCD/DKS，未切槽。[机型设置页](https://gearlink.asus.com/view/7293/main-1.00.25-7293-1794792507-8420ef.js)只提供 1000/8000 Hz，4000 Hz 仅见于通用枚举，未发送回报率 SET。三项均保持只读。

仅限显式确认。每次重读槽位、连接、软件模式和目标配置块，SET 后另发 GET，失配即停止并提示目标和实值。刷新后可手动重试。`Release()` 等待在途操作释放句柄，至 `Reconnect()` 前禁止重开。通用快照仍只读，现有宿主界面只接入亮度。下文为各次历史记录。

### Reference 静态亮度往返

唯一匹配的 MI_01、FF00/1、ID 00，输入输出均为 65 B。先核对槽位 6/6、效果 0、有线连接、软件模式关闭、动态照明关闭、模拟灯效关闭，再重复读取静态块。下表列出实测前缀，每帧其余字节均为 00。偏移从报告 ID 开始计数。

| 阶段 | 发送 | 收到 |
| --- | --- | --- |
| 基线 | `00 25 0E` | `00 25 0E 00 00 1E 64 00 FF FF A9 C9 FF` |
| 调至 95% | `00 51 2C 00 00 1E 5F 00 FF FF A9 C9 FF` | 与发送帧完全相同 |
| 核验 | `00 25 0E` | `00 25 0E 00 00 1E 5F 00 FF FF A9 C9 FF` |
| 恢复 100% | `00 51 2C 00 00 1E 64 00 FF FF A9 C9 FF` | 与发送帧完全相同 |
| 再核验 | `00 25 0E` | 与基线完全相同 |

最后复读槽位 6/6，关闭句柄。只动偏移 6，未保存板载配置。实测用临时单次往返，驱动用上述数据离线回放。仅 `Driver.SetStaticBrightness` 可显式请求静态单色亮度 0–100%，要求速度码 30、原色与整块参数不变，确认后复核当前设置，独立 GET 失配时返回目标和实值，刷新后手动重试。每次调用关闭句柄，`Release()` 暂停实例直至 `Reconnect()`。工作台专注页仅开放本体静态亮度，其他板载参数只读。Omni 灯光另走 LampArray。

[G-Helper 机型表](https://github.com/seerge/g-helper/blob/ddece35f5cb3b19b46ad88db1e06d3db036f511f/app/Peripherals/Keyboard/Models/Falchion.cs)和[同型号实测反馈](https://github.com/seerge/g-helper/issues/6340)支持基本灯效。[G-Helper 通用封装](https://github.com/seerge/g-helper/blob/ddece35f5cb3b19b46ad88db1e06d3db036f511f/app/Peripherals/Keyboard/AsusKeyboard.cs)的偏移 8、9 与实读不同，本次采用下文 Gear Link m705 的单色布局 `FF FF`。[RIGStats 机型表](https://github.com/dvalfrid/rigstats/blob/3be6cdf96fcbae309b087974789a62357d7e5678/docs/supported-devices.md)未标记 1C7D 为已实测。OpenRGB 仅用于交叉核对协议族。

其余仅离线编码与核验，所有写操作均未接入硬件。下表省略 ID 与两字节零索引。回显规则为保守假设。

| 项目 | SET / GET | 参数 |
| --- | --- | --- |
| 全局触发 | `51 50` / `25 05` | 0.01 mm，小端 16 位 |
| 全局死区 | `51 58` / `25 0A` | 先底后顶，各 1 字节 |
| RT 总开关 | `51 5C` / `25 00` | 0 或 1，区别于逐键和全局参数列表 |
| Speed Tap | `51 57` / `25 01` | 按项目限制只编码关闭 |
| 静态色 | `51 2C` / `25 0E` | RGB 位于偏移 10–12，实机仅保留原色 |
| 槽位 | `51 00` / `12 00` | 按 [RIGStats 的映射](https://github.com/dvalfrid/rigstats/blob/3be6cdf96fcbae309b087974789a62357d7e5678/sensor-sidecar/Control/Lighting/KeyboardProfiles.cs)发送槽号模 6，读回 1–6，未预检目标槽，不开放切换 |
| 回报率、Fn | `51 31` / `12 15`、`51 62` / `25 28` | 1000 或 8000 Hz、关或开 |

DKS、Mod Tap 等留待抓包。运行 `pwsh -File scripts/parse-webhid-log.ps1` 查看浏览器采集说明，`-Snippet` 仅输出监听代码。差分仅作候选证据，不能用于自动回放。只保留列入范围的配置报文，拒绝超长日志、密集流和无效校验，不保证识别任意未知固件流，升级期间禁用。备用的 `scripts/install-usbpcap.ps1 -Prepare -WhatIf` 只预览准备步骤。

### Reference 只读复测

[完整记录](fixtures/falchion-75he-live.json)仅含 MI_01 FF00/1、报告 ID 00 的控制查询和回复，不含设备路径、序列号或击键事件。28 种 GET 有匹配的 65 字节回复。随后用新驱动 `Driver.ReadLive()` 读到同样的参数。工作台原有 `Probe.ReadProfile()` 仍只查槽位。

依据 [rigstats 研究](https://github.com/dvalfrid/rigstats/blob/3be6cdf96fcbae309b087974789a62357d7e5678/docs/keyboard-research.md)、[G-Helper](https://github.com/seerge/g-helper/blob/main/app/Peripherals/Keyboard/AsusKeyboard.cs) 和 Gear Link [m705 清单](https://gearlink.asus.com/view/7293/manifest.json)、[机型刷新逻辑](https://gearlink.asus.com/view/7293/main-1.00.25-7293-1794792507-8420ef.js)、[命令定义](https://gearlink.asus.com/view/7293/chunk-1.00.25-7293-1794792507-8420ef-qSs6sZ_M.js)、[回报率枚举](https://gearlink.asus.com/view/7293/preload-1.00.25-7293-1794792507-8420ef.js)。Gear Link 版本 1.00.25，静态核对，未运行网页。以下省略报告 ID，偏移包含 ID。磁轴单位为 0.01 mm，多字节值为小端。

| GET | 结果 |
| --- | --- |
| `12 00`、`12 03`、`12 12` | 槽位 6/6，灯效 0，USB，布局码 1，区域码 6（CN） |
| `12 15`、`25 28` | 偏移 5 分别为 03（8000 Hz）和 01（Fn 模式开启） |
| `25 05`、`25 0A` | 触发点 1.40 mm，上下死区各 0.20 mm |
| `25 00`、`25 22` | RT 总开关开启。全局配置启用位、连续模式和独立灵敏度位均为 0，共用灵敏度 0.20 mm，键数和页数均为 0 |
| `25 01`、`25 08` 两页 | Speed Tap 关闭，5 个配对位置均为空 |
| `25 02/04/09/06` | 仅采样 Esc（6E 00）。普通触发，目标 Esc，触发点 1.40 mm，上下死区各 0.20 mm，逐键 RT 关闭 |
| `25 0E`、`25 03` | 当前静态灯色 #A9C9FF，亮度 100%，速度码 30，模拟灯效关闭 |
| `22 01`、`25 0B`、`25 3A` | 拨杆模式 0，前两项启用，WT 关闭 |
| `25 10/11`、`25 12` 三种手势 | 触控模式 2，四项启用。后滑、双击、前滑的配置目标码依次为 489、498、488 |
| `27 00`、`12 16` | 软件模式和设备报告的 Windows 动态光效标志均关闭 |

`25 24` 和 `25 0D`（Esc）首轮调用异常，再次单项确认均在 750 ms 超时。此机型刷新使用 `12 15` 和 `25 02`。`12 01` 返回 `00 FF AA`，有线型号无电池。三条均未加入日常读取。

仅内部会话支持回报率（`51 31`，界面提供的 1000/8000 Hz）和 Fn 模式（`51 62`）的受控测试。确认后重读当前槽、软件模式和原值，核对回复及独立 GET。失配报告目标与实际值，不自动重放。SET 应答只经模拟，硬件权限仍锁定。未切槽，无法预检目标槽 SOCD/DKS。未保存到板载存储，未改灯光或按键。此处读取的是配置，不能推断正在按下的键程。

### 早期单次读取

本机单次只读实测。[枚举](fixtures/reference-keyboard.json) 与 HID 值描述符确认唯一 MI_01、FF00/1、输入和输出均为 65 字节、ID 均为 0、无 Feature。向该集合发出一次 Windows 输出报告 `00 12 00` 加 62 个零，收到 [65 字节匹配回复](fixtures/falchion-get-version.json)，前缀为 `00 12 00 00 00 47 00 01 00 06 00 06`。按 [配置字段定义](https://github.com/dvalfrid/rigstats/blob/3be6cdf96fcbae309b087974789a62357d7e5678/sensor-sidecar/Control/Lighting/KeyboardProfiles.cs)，偏移 9 和 11 分别表示共 6 槽、当前槽 6。未推断版本字符串、键程、RT 状态或写权限。

[OpenRGB 的 GetVersion](https://github.com/CalcProgrammer1/OpenRGB/blob/e4ed1f9392cb081fa683917d9aa91d9baec9bc05/Controllers/AsusAuraUSBController/AsusAuraKeyboardController/AsusAuraKeyboardController.cpp) 可核对封装，旧型号表不能单独证明此 PID。[RIGStats](https://github.com/dvalfrid/rigstats/blob/3be6cdf96fcbae309b087974789a62357d7e5678/sensor-sidecar/Control/Lighting/AsusKeyboardDevice.cs) 明列 1C7D 并通过 Ask 调用 12/00。未向 Omni 或键盘输入集合发包。工作台仅向唯一匹配的控制集合发送 12/00 只读查询，500 ms 超时后保留未知状态。没有切槽命令。

### 仅采集三次设置操作

管理员 PowerShell 7.4+ 在仓库根运行 `pwsh -NoProfile -File scripts/capture-falchion-protocol.ps1`，加 `-CheckOnly` 可只检查工具。需已安装 USBPcapCMD 和驱动，Wireshark 与 tshark 可选。打开奥创或 Gear Link，确保没有更新或升级。每次键入 GO 等提示后再操作，每步默认 12 秒。依次更改一次触发点、打开再关闭 RT、更改一次静态灯色。操作会改变真实设置，请自行记下原值。脚本不控制设备。

脚本从 Windows 集线器查询 USB 地址，通过 [USBPcap](https://github.com/desowin/usbpcap/blob/master/USBPcapCMD/cmd.c) 的 --devices 和 --inject-descriptors 定位并复核目标。只解析 MI_01 的设置输出，按 [Gear Link 研究](https://github.com/dvalfrid/rigstats/blob/3be6cdf96fcbae309b087974789a62357d7e5678/docs/keyboard-research.md) 限定三组候选命令。USB 上 64 字节的数据前补 ID 00。忽略按键输入与未知命令，大块或过密输出中止整轮。禁止升级期间使用，过滤器无法辨认任意未知升级协议。

只保存 `exports/日期-falchion/diff-*.json`，不保存 pcap、地址、时间戳或序列号。每步每种命令首条与全零参数对比，后续与上一条同命令对比，偏移包含报告 ID。没有匹配帧时不能据此推断功能或权限。Reference 本次未安装 USBPcap，实时录制待验。

## Omni Receiver · 0B05:1ACE

仅在 Windows 目标上由交互会话调用 `OmniLighting.PullAsync`。只接受唯一的 MI_04 LampArray，灯珠数必须为 81。前台手动调用 `SetColor(0xRRGGBB)`、`Blackout()` 或 `Release()`。未获得控制权时请在 Windows 设置 → 个性化 → 动态光效 核对应用优先级。

[微软 LampArray](https://learn.microsoft.com/uwp/api/windows.devices.lights.lamparray) 可回读连接、可用、启用状态和阵列信息，无法回读实际灯色。[IsEnabled](https://learn.microsoft.com/uwp/api/windows.devices.lights.lamparray.isenabled) 关闭后停止发送，释放时丢弃引用。系统接下来显示的效果由 Windows 仲裁，需在获授权的实机上观察。
