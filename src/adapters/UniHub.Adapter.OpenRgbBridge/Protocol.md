# OpenRGB SDK 联调

## 2026-12-23 Reference 出厂配置

[761 字节实读与各阶段摘要](fixtures/msi-0db0-0076-mode10.json)。Report 0x50，偏移 1 起共 18 行，每行 16 字节。行 0–6 和 9 为 0x0A，行 17 为同步行，模式 0。其他行全零，偏移 289 保存位和其后填充为零。OpenRGB 761 控制器的模式转换覆盖 0x00–0x09，其中 0x07 为音频保留项。0x0A 来自本机实读，显示为「出厂模式 10」，未给它推定具体灯效。只在恢复时重放原始配置，拒绝合成新模式和未知编号，音频与直控仍只读。

无 LEDKeeper2 或 OpenRGB 冲突。全区静态 #10B981 → 静态 #000000 → 原始配置，均独立读取 761 字节比对，差异为零。服务可通过 SCM 启动参数 `--probe-lighting` 做一次共享只读自检并立即释放。常规轮询和写入仍由交互宿主负责。

## Reference 原生主板与四条内存

主板用原生 HID。内存优先由 Session 0 服务按硬件审计核实控制器，Host 仅通过已有 UI 管道发出有类型的操作，无地址或寄存器参数。MsiLighting.Memory 报告条数、控制权、模式、颜色和故障。内存单独操作使用 SetMemoryLight，全桌静态、全熄和恢复经组合入口执行。

无原生通道时保留 127.0.0.1:6742 的 OpenRGB SDK，仍只接受恰好四个内存控制器，不能据此判断内存代际。部分原生识别或失配时不切换写入通道。跨设备可能部分生效。

单独使用 `MsiMysticLight761Driver` 时先 `Pull()`。手动 `SetMode` 可选静态、呼吸或彩虹波，传入单个 `MsiZone` 只修改对应行。省略灯区时覆盖已核实的配置行和同步行。以首次读取为基线，写前比对整包，写后逐字节核验，`Restore()` 恢复本次会话基线。暂停或进入维护会释放句柄并丢弃基线，恢复后须重新读取。回读无法确认物理灯珠是否点亮。

实测见 [Reference 配置样本](fixtures/msi-0db0-0076-761.json)。Windows 缓冲区为 761 字节，配置报告为 `0x50` 加 289 字节，按 [OpenRGB 的 setup_map 和模式转换](https://github.com/CalcProgrammer1/OpenRGB/blob/master/Controllers/MSIMotherboardController/MSIMotherboard761Controller/MSIMotherboard761Controller.cpp) 解释。仅使用此配置报告，保存位必须为零。未启用全局开关、切换代际或发送逐灯帧。板载装甲与 JPIPE 的物理对应关系尚未验证。

[Reference 真机往返](fixtures/msi-761-live-write.json)记录了静态松绿、呼吸松绿、全熄及恢复的独立回读。第一次切换呼吸后立即读取仍为静态，驱动已停写。确认原厂进程恢复原始配置后复测，设置后等待 150 ms 再读取，三次写入的 761 字节分别与目标一致。原始状态为全熄，恢复调用未重复发包，恢复前后及重启原厂进程后均与基线一致。

仅在出现共享冲突且核实当前会话的 MSI Center 灯光进程时，`MsiLighting.CanTakeOverBoard` 才为真。宿主可将「结束冲突灯光进程并接管」单独绑定到 `TakeOverBoard(userConfirmed: true)`。该操作会复查冲突与安装路径，普通刷新和重试不会停进程。权限不足时仅针对同会话、同名、指定 PID 的 LEDKeeper2 请求 Windows 确认。拒绝时保持只读。接管后重新读取基线，不自动设置灯效。实测由高权限进程执行接管，普通权限只验证了冲突识别。宿主已绑定显式接管按钮，需用户确认。

Reference 未检测到本地 OpenRGB SDK 监听。需要内存控制时，在 OpenRGB 中确认四条内存已识别，打开 SDK 服务器并仅监听 `127.0.0.1:6742`，再从执一重新读取。若未发现恰好四个支持的内存控制器，保持只读。

## 单独使用 SDK

依据 [SDK 协议](https://github.com/CalcProgrammer1/OpenRGB/blob/master/Documentation/OpenRGBSDK.md) 和 [SetCustomMode 实现](https://github.com/CalcProgrammer1/OpenRGB/blob/master/RGBController/RGBController.cpp)，固定请求协议 v3，保留模式亮度字段。只通过本机 127.0.0.1:6742 通信。

1. 从本机 OpenRGB 确认主板与内存索引。用这些索引构造 `LightingSession`，调用 `PullAsync` 后核对 `Targets`。不自动选择全部控制器。
2. 仅在用户明确操作后调用 `SetColorAsync(0xRRGGBB)` 或 `BlackoutAsync()`。先核对当前控制器身份、模式和灯色，再发 1100 和 1050。每一步通过 1 号包核对 SDK 状态，物理效果仍需实机观察。
3. 要退出并还原，先调用 `RestoreAsync()`，回读成功后再调用 `Release()`。恢复使用最初读取的灯色和模式数据，走 1050 与 1101，绝不持久保存模式。暂停和维护锁直接停写，不自动还原。
4. 多控制器操作不具备原子性。失配后停止后续操作并锁回只读。已改变的设备请在 OpenRGB 内核实。断开 SDK 不会释放其硬件句柄。

## Reference 内存灯效

服务复用同一 `EneMemory`。先 `Execute(Read)`，再调用 `SetEffect(new EneSetting(Effect, Color, Speed, Dimm))`。`Snapshot()` 返回最近确认的各条帧副本。Dimm 1–4 按 0x70–0x73 升序编号，未确认主板插槽丝印。省略 Dimm 则应用到四条。颜色为 RGB，仅静态和呼吸可指定。呼吸、彩虹、色彩循环可设 0–4 档速度，从最快到最慢，省略则保留各条原值。`Execute(Restore)` 只对本会话修改的内存恢复，失配后先显式 Retry 复读。

依据 [OpenRGB ENE 寄存器表](https://github.com/CalcProgrammer1/OpenRGB/blob/master/Controllers/ENESMBusController/ENESMBusController.h)，色彩循环使用模式 4，彩虹为 5。速度变动时额外写 0x8022，应用仅写 0x80A0 = 1。未变更 Direct 和方向。[实测记录](fixtures/ene-ddr5-full-modes-live.json)中每次独立复读四条各 8 颗 LED 的 RBG 数据，未测量光学输出。
