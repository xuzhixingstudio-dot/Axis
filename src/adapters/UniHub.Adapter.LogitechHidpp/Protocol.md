# Logitech HID++ 2.0 原生适配器

本模块针对 GPW、GPX Superlight 1 / 2、G502 X、G305、MX Master 3S 等设备使用的通用特征。设备是否支持取决于当前连接实际枚举的 Feature ID。development 仅做公开报文回放和模拟接收器验证，尚未验收这些型号的真机读写。默认只读，不切换板载模式。

## 宿主接线

P1 宿主通过 `ReadOnlyReceiver` 接入。首次轮询不主动扫描，之后按物理父设备或容器分组，连接代次变化即丢弃旧缓存。每轮每个接收器最多查询一个槽位，优先复查已到期的在线设备。总预算 900 毫秒。每个槽位从上次查询结束起至少等待 60 秒，包括空槽、休眠、超时和电量读取。只查已知特征，按当前读数提供只读槽位。没有设备类型或鼠标传感器证据时不生成活动设备。

打开流前及每次发包前检查会话、维护、释放、连接代次和管理软件。G HUB、Options+ 等运行期间只保留识别信息。错包、异常或超时停止本轮交互，取消并等待短、长集合的未完成读取，返回前关闭全部流。下面是底层 Driver 的独立接口说明。完整扫描、授权和写入接口不在 P1 宿主路径上。

1. 宿主在既有 Windows HID 安全枚举后调用 `Probe.Matches(vid, pid, page, inputBytes, outputBytes)`。先检查物理父设备和禁区，在同一个受信任的 USB 父设备下配对 Short / Long 集合。只按相同 PID 配对会串设备。不要记录实例路径、序列号或将其传给 UI。
2. 按报告长度分别打开 `FileStream`，使用 `FileMode.Open`、`FileAccess.ReadWrite`、`FileShare.ReadWrite`、`bufferSize: 1`、`FileOptions.Asynchronous`。Windows 发查询也需要写通道。缺少的集合传 null，只提供 Short 时收不到必须用 Long 返回的完整 DPI 列表。调用 `Probe.OpenWindows(pid, shortPipe, longPipe)`，入口会再次校验句柄的 VID/PID、用途页和输入输出长度，接管两个流的释放责任。每个物理接收器只建一个 Driver。
3. 首次调用 `await driver.ScanAsync(token)`。USB 查 FF，已登记的 Lightspeed、Bolt、Unifying 接收器逐个查 01–06。维护每个槽位的最新原始 Snapshot，后续用 `PullAsync(slot, token)` 刷新。睡眠或无法访问、空槽、超时、旧协议分开显示。仅在 Awake 时使用读数。可直接接入 Shared 的 `Power.Battery` 和 `Polling`。传感器用 `Sensors[i].Current` 和 `Choices`，每段 RangeSpec 可表示单个值或步进范围，不要把离散列表变成任意可写区间。
4. 实机核准后才传入第四个参数 `authorize(slot, capability)`。由宿主核对设备绑定、维护锁、会话、操作来源和权限。协议包匹配本身不授予写入。将最新 Snapshot 原对象交给 `WriteDpiAsync(snapshot, sensorIndex, dpi, token)` 或 `WriteRateAsync(snapshot, new SetPollingRate(hz), token)`，随后替换为返回的 `State`，展示 `Outcome`、`Target`、`Actual` 及 `State.Warning`。出现失配时停止当前写入。普通轮询保留该槽位对应能力的只读状态，用户明确重试时调用 `RetryAsync(slot, capability, token)`，只重新读取，成功后可再次手动设置。
5. 维护、拔出或重新配对时调用 `Release()` 或 `Dispose()`，取消在途请求并关闭两条通道。接收器槽位共享句柄，释放会影响同一接收器的全部槽位。恢复接管时重新打开并 Pull，旧快照失效。该插件不做后台重连。

## P2-J 本机试验

普通能力始终只读。内置试验名单只认 [G502 HERO 的 USB C08B](https://github.com/pwr-Solaar/Solaar/blob/master/docs/devices/G502%20SE%20Hero%20Gaming%20Mouse%20C08B.txt) 和 [G305 的无线 4074](https://github.com/pwr-Solaar/Solaar/issues/1040) 两种完整型号记录。仅用 2201 的单传感器 DPI 和 8060 的回报率。未确认型号、其他传输组合、8061 回报率及社区识别结果不开放试验。硬件尚待实测。

- 按 [Solaar 的设备信息解析](https://github.com/pwr-Solaar/Solaar/blob/master/lib/logitech_receiver/hidpp20.py) 读取 0003 函数 0 的单机编号、传输标记和六字节型号，以及函数 1 的应用固件实体。只保留单机摘要，与物理父设备摘要和槽位一起计算身份。另核对 VID、PID、固件、应用版本和当前连接代次。8100 只用函数 2 读取模式，仅在已有电脑控制模式下试验，不主动切换。
- 控制端通过独立本机命令核验同意。每次操作复查冲突软件和锁定状态。与轮询共用接收器通道，绕过旧缓存重读，核对型号、身份、模式、实际值和支持范围，设置一次后另发 GET。不会修改普通能力的权限。
- 独立记录在本地 UniHub 目录的 experimental.json。15 秒内可保留或撤销。超时、主动撤销和退出前都要重读，仍是刚写入的值才恢复。异常退出不启动恢复计时器，等待用户决定。失配后只允许通过手动重读重新核实，绝不自动重试。

## 报文约定

- Short 为 10 加 6 字节，Long 为 11 加 19 字节。报告 ID 后依次是设备索引、动态特征索引、函数高四位与软件标识低四位、参数。多字节值大端。单个接收器串行请求，每次等待上限 1 秒，核对槽位、特征、函数、软件标识及 Ping 回显。独立 Driver 可跳过异步通知，P1 严格读取遇到任何不匹配即停止。
- Root 索引 0，函数 1 查询协议版本，函数 0 按 ID 查索引。FeatureSet 0001 函数 0 返回不含 Root 的数量，函数 1 逐项查询。无 FeatureSet 时只查询本模块支持的特征。0005 函数 0 读名称长度，函数 1 按字节偏移读片段，拼接后解 UTF-8。
- 1004 函数 0 读能力，函数 1 读电量、等级及充电状态，只有声明百分比能力才映射到 Shared Battery。1000 函数 0 读百分比、下一阈值与充电状态。1001 函数 0 读毫伏和充电标记，保留原始数据，不凭电压推算百分比。
- 2201 函数 0/1/2/3 分别读传感器数、读列表、读当前值、设置当前值。列表首字节为传感器，之后为 16 位大端值，0 结束，E000 标记低 13 位为步进。当前值为 0 时取同帧默认值。
- 8060 函数 0/1/2 读掩码、读周期、写周期。位 0/1/3/7 分别对应 1/2/4/8 毫秒。8061 函数 1/2/3 读 16 位掩码、读档位、写档位，位 0–6 分别对应 125、250、500、1000、2000、4000、8000 Hz。两者同时出现时只用 8061。所有设置都先复查索引、支持列表和现值，SET 后独立 GET，空 ACK 不算成功。
- 接收器 8F 错误回显请求头后附错误码。03/0B 参数错误，04/0A 归类为 HostUnavailable，08 未知设备，09 资源不可用。04/09/0A 只提示可能休眠或不可达。HID++ 2.0 的 FF 错误另外解码，02 参数错误，09 不支持。保留原始错误类别与错误码。

## 证据及验证

[Logitech 公开资料](https://github.com/Logitech/cpg-docs)、[libratbag 特征发现与 DPI](https://github.com/libratbag/libratbag/blob/master/src/hidpp20.c)、[Linux 电池与错误处理](https://github.com/torvalds/linux/blob/master/drivers/hid/hid-logitech-hidpp.c)、[Solaar 两代回报率](https://github.com/pwr-Solaar/Solaar/blob/master/lib/logitech_receiver/settings_templates.py)、[接收器 PID](https://github.com/pwr-Solaar/Solaar/blob/master/lib/logitech_receiver/base_usb.py)。

[公开 G502 HERO 交换记录](https://github.com/ahmedxsaad/g502-hub/blob/9a96e914110b7d381526d8b72343b01037b5804a/docs/protocol.md) 中的四组报文已补全尾部零填充并放在 [fixtures/hidpp.json](fixtures/hidpp.json)。清单摘要只校验样本完整性，当前随宿主编译发布，独立插件验签仍是后续目标。其他测试使用本地模拟接收器，无真实硬件访问。

```sh
dotnet build tests/UniHub.Adapter.LogitechHidpp.Tests -c Release
dotnet test tests/UniHub.Adapter.LogitechHidpp.Tests -c Release --no-build
```
