# Reference 只读传感器核查（2026-12-20）

Reference 报告 Ryzen 9 9950X3D，Family 26 / Model 68 / Stepping 0，CPUID.1:EAX 实测为 0x00B40F40。已安装的 PawnIO.sys 版本 2.2.0，驱动及配套 .cat 文件的 Authenticode 状态均为 Valid，签发主体为 Microsoft Windows Hardware Compatibility Publisher。此结果仅覆盖本机驱动和 .cat 签名。下列嵌入资源随 DLL 整体钉选，未逐个认证，也未加载到驱动执行。

核查对象为 NuGet LibreHardwareMonitorLib 0.9.6 的 `runtimes/win-x64/lib/net10.0/LibreHardwareMonitorLib.dll`。SHA-256 为 `984B539048880D37257A5EDEAB36378152C54943069F400D68A34565292D35DA`。依据 PE 类型定义、反射方法签名、IL 中的调用名和资源字符串核对。表中列出与采样决策有关的接口，省略构造、关闭和部分重载。

| PawnIo 资源 | 字节 | DLL 内的托管接口或资源中的操作名 | 决定 |
|---|---:|---|---|
| AMDFamily0F | 8404 | AmdFamily0F.GetThermtrip(int,uint)、ReadMsr | 其他 CPU |
| AMDFamily10 | 16836 | AmdFamily10.ReadMiscCtl(int,uint)、ReadSmu(uint)、MeasureTscMultiplier | 其他 CPU |
| AMDFamily17 | 9300 | AmdFamily17.ReadSmn(uint) → uint、ReadMsr(uint,out uint,out uint) → bool、ReadMsr(uint,out ulong) → bool | 仅前两个签名 |
| IntelMSR | 4068 | IntelMsr.ReadMsr(uint,out uint,out uint) → bool、ReadMsr(uint,out ulong) 及亲和性重载 | P1 只用第一个签名 |
| IsaBridgeEC | 51628 | IsaBridgeEc.ReadMmio(long,long,long,out byte)、Map、TrySetState、WriteMmio | 无已验证的无状态 NCT 页读 |
| LpcACPIEC | 2612 | LpcAcpiEc.ReadPort(byte)、WritePort(byte,byte) | ACPI EC，未采用 |
| LpcCrOSEC | 19692 | LpcCrOSEc.ReadMemmap(byte,byte)、EcCommand | ChromeOS EC，未采用 |
| LpcIO | 17172 | 内部类型 LpcIo，公开 ReadPort(ushort)、ReadByte(byte)、ReadWord(byte)、WritePort、WriteByte、SelectSlot、FindBars | H2 经 LpcIo 创建的模块执行限定的带状态 IOCTL，见下文 |
| RyzenSMU | 38036 | RyzenSmu.ReadPmTable(int)、UpdatePmTable、ResolvePmTable | 不发送 SMU 命令 |
| SmbusI801 | 40788 | ioctl_smbus_xfer、ioctl_write_protection | 无对应托管类型，不接入 |
| SmbusNCT6793 | 17548 | ioctl_smbus_xfer、ioctl_identity | 无对应托管类型，不接入 |
| SmbusPIIX4 | 37260 | ioctl_smbus_xfer、ioctl_piix4_port_sel | 无对应托管类型，不接入 |

## CPU（P1，2026-12-24）

development 重新核对上述 DLL 摘要、12 项资源、CPU 模块的构造函数、读取方法签名及 IL。IntelMSR 资源只发现 `ioctl_read_msr`，包含 0x1A2、0x1B1、0x19C 三个读地址。AMDFamily17 资源同时有 `ioctl_read_smn`、`ioctl_read_msr` 和 `ioctl_write_msr`，仅用前两项。RyzenSMU 有命令和写接口，不加载。PE 测试核对实际编译引用。未在 Mac 上加载驱动或单独验证模块签名，运行时仍由 PawnIO 驱动验签。

[型号与读数键](CpuApproval.cs)限定单封装。CPUID 厂商、家族、型号和完整品牌串与唯一的 WMI 处理器名称共同核对。无系统身份、移动平台、服务器、虚拟机或非白名单名称均不直读 CPU。虚拟化检查保留 [Hyper-V 宿主分区](https://learn.microsoft.com/en-us/virtualization/hyper-v-on-windows/tlfs/feature-discovery)与来宾的区别，系统身份否决优先。仅提权 Daemon 在 PawnIO 已运行且通过信任检查后打开模块。收益评估只看身份，CPU 和主板分别判断。`Confirmed` 表示项目历史上已采到对应型号的读数，其他白名单型号为 `Likely`，本机实际可用性仍须以实时读数为准。

- AMD 按钉选包 [Amd17Cpu](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/3d331e3370efb858411f19511373eff65a218701/LibreHardwareMonitorLib/Hardware/Cpu/Amd17Cpu.cs#L205-L399) 和 [k10temp](https://github.com/torvalds/linux/blob/master/drivers/hwmon/k10temp.c) 核对。在 `Global\Access_PCI` 锁内读 SMN 0x59800。范围位与 TjSel 同时命中只扣一次 49 °C。Tctl 保持控制温度，1600X、1700X、1800X 单列减 20 °C 的 Tdie，2700X 减 10 °C。17h/01h、08h 不读 CCD。17h/71h、19h/21h 从 0x59954 开始，19h/61h、1Ah/44h 从 0x59B08 开始，只读名单指定的一或两路，间隔 4 字节，要求 bit 11 有效。
- AMD MSR 0xC0010299 和 0xC001029B 提供能量单位和 32 位封装能耗计数，按单调时间计算无符号差分。间隔限 50 毫秒到 30 秒，单位指数 8–16，结果限 0.01 W 至不足 500 W。首次、单位变动、无效计数和异常跳变省略。不读 SVI，不将 VID 当作电压。
- Intel 仅开放 [Family 6 桌面型号](https://github.com/torvalds/linux/blob/master/arch/x86/include/asm/intel-family.h)中的指定 Core 零售型号。按 [coretemp](https://github.com/torvalds/linux/blob/master/drivers/hwmon/coretemp.c) 读取 0x1A2 的 TjMax，拒绝缺失值或超出 70–115 °C 的目标。0x1B1 和 0x19C 各自要求 bit 31 有效。第 12–14 代只用封装，第 6–11 代支持 DTS 时另列当前采样核心。不会将单个核心补成封装，也不把 Intel 温度绑定到 AMD Tctl 风扇曲线。
- 现有服务继续转换 `tctl`、`package`、`ccd.1`、`ccd.2`。额外读数通过主板遥测槽的 `board.cpu.tdie`、`board.cpu.package`、`board.cpu.core` 传至展开详情。新增型号只做离线合成验证，仍需 Windows 对照 HWiNFO 验证实际品牌串、有效位、温度和功耗。

## NCT6687-R

[Nct677X 初始化](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/3d331e3370efb858411f19511373eff65a218701/LibreHardwareMonitorLib/Hardware/Motherboard/Lpc/Nct677X.cs#L553-L558) 可能置位 0x180 的 bit 7。即便跳过构造，[ReadByte](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/3d331e3370efb858411f19511373eff65a218701/LibreHardwareMonitorLib/Hardware/Motherboard/Lpc/Nct677X.cs#L1097-L1140) 仍须写入页号、索引和释放标记，超时还会强制申请访问。LpcIo 的 ReadByte / ReadWord 绑定 Super I/O 索引操作，不能替代 EC 页快照。ISA 互斥锁无法消除这些写入，也无法证明厂商服务使用相同锁。

### H2 直接读取

仅在提权 Daemon、驱动运行且主板标识为 Micro-Star International Co., Ltd. / MEG X870E GODLIKE (MS-7E48) 时调用。再次核对 LHM 摘要，并固定本机已核签的 PawnIO.sys 2.2.0 x64 文件摘要 `FCA6E7D58B0CF38DBB913A2B9E532F48629145D395F454B16A9F58E97B8D3940`。仅从钉选程序集的内部 [LpcIo](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/3d331e3370efb858411f19511373eff65a218701/LibreHardwareMonitorLib/PawnIo/LpcIO.cs) 取得模块。其封装默认把失败转换为 0，故改用同一模块的 ExecuteHr，检查结果码和返回长度。PE 测试固定允许的 7 个操作名。

按固定顺序持有 `Global\Access_ISA` 和 [PawnIO 模块要求](https://github.com/namazso/PawnIO.Modules/blob/main/LpcIO.p)的 `Global\Access_ISABUS.HTP.Method`。Super I/O 进入、退出、BAR 枚举和逻辑设备选择仅用于确认 0xD59x 与 LDN 0x0B 的有效基址。禁止启用未激活的 EC。只读路径仅选择 EC 页和索引，逐字节释放，忙时放弃。本次范围为 0x100–0x15F，全程不向 EC 数据端口写值。

[MS-7E48 映射](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/3d331e3370efb858411f19511373eff65a218701/LibreHardwareMonitorLib/Hardware/Motherboard/SuperIOHardware.cs#L630-L728)中热敏探头为第 6 号温度输入 0x10C，实际测量对象由接线决定。W_FLOW 仅接受有明确标记的已发布 RPM 或 L/h 数据。0x148–0x150 按 tach.4–tach.8 展示，待接线比对后确定含义。0 RPM 表示停转或未接线，0xFFFF 作为无效值忽略。

从本工作树根目录在管理员 PowerShell 运行 `& .\src\UniHub.Daemon\bin\Debug\net10.0-windows\UniHub.Daemon.exe --probe-sensors`。检查 board.chip、vrm、pch、T_SENSOR、fan.*、pump.1 和 MissingChannels。Nct6687ReadUnavailable 表示本轮未取得有效直接样本，保留独立 CPU 和 WMI 数据。合成测试不能证明实机接线。

### 手动调速接口

Daemon 仅在用户明确操作后，通过 OpenFanController 复验主板和芯片并创建控制器。CPU Fan 已在 Reference 完成一次真机往返，SYS 与水泵仅有离线验证。只允许 0xD592。CPU 与 Pump 使用独立命令。SYS1–7 依据 [LHM 0.9.6 NCT6687DR](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/v0.9.6/LibreHardwareMonitorLib/Hardware/Motherboard/Lpc/Nct677X.cs) 配置七个 EC 占空比字节，按通道保存原曲线并逐字节核验恢复，不修改相邻温度值及旧模式位。参考 [NCT6687 配置握手](https://github.com/Fred78290/nct6687d/blob/main/nct6687.c)。每通道先读模式、占空比和实时温度、转速，拒绝覆盖已有手动控制。水泵每次接管需独立批准，最低 40%。手动写入核对模式位和命令值，CPU 与 Pump 归还仅清本通道手动位。失配即降级锁回只读，归还失败保留重试。

控制调用方必须在 3 秒内以 Refresh 或明确的调速命令取得新鲜的 EC 样本。看门狗独立计时。手动恢复、休眠、Dispose 和正常进程退出均尝试归还。服务在系统关机和服务停止回调中同步 Dispose。进程强杀、断电、总线阻塞或硬件故障时软件不能保证归还。

### Reference 四点曲线及真机记录

通过同一个控制器调用 `SetFanCurve(NctCurve)`。四个 `FanPoint` 按温度升序，PWM 不降。温源 `NctSource.Cpu/System/Vrm/Pch` 对应 EC 0x100/102/104/106。CPU 指板载读数，与 Tctl 分列。服务须定时调用 `Refresh()`，每次在同一 ISA 事务内重读温源、转速和控制权。手动命令取代软件曲线，恢复或超时后不会自动重启。

`RiseC/FallC` 是相对上次接受温度的上升和下降阈值，默认 1/3 °C。`StepUpMs/StepDownMs` 是连续越过阈值的等待时间，默认 0/8000 ms。回到阈值内或反向变化会重计时，达到末点立即调到末点占空比。四种温源、迟滞和水泵审批通过模拟端口测试。

[CPU Fan 实测](fixtures/nct6687-cpu-fan-live.json)从自动 171/255、2112 RPM 调至 78%，约 2.1 秒时读到手动 199/255、2281 RPM。停止刷新后约 3.5 秒首次复查已恢复自动模式，随后占空比自行变化，最终 2065 RPM。自动模式下命令寄存器保留上次值，以模式位和实时输出为准。未写水泵或 SYS。

[三次监测页采样](fixtures/nct6687-monitor-live.json)覆盖 0x100–0x15F，温度和转速各 16 路。只有 CPU、泵和 SYS2 有非零转速，未确认 W_FLOW。0x10C 和 0x10E 为 D800（−40 °C），不作为有效外接温度，其他未映射温度为零。未将未知输入绑定为温源。
