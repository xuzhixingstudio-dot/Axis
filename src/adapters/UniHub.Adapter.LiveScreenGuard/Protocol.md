# Reference 桌面 HID 核验

2026-12-21 实机只读。五个集合的完整 Windows HIDClass 预解析数据与 Report ID 见 [reference-hid.json](fixtures/reference-hid.json)。通过 SetupAPI 按设备筛选，检查祖先后以零访问权限取得 [集合信息](https://learn.microsoft.com/windows-hardware/drivers/ddi/hidclass/ni-hidclass-ioctl_hid_get_collection_information)和[集合描述符](https://learn.microsoft.com/windows-hardware/drivers/ddi/hidclass/ni-hidclass-ioctl_hid_get_collection_descriptor)，用 HidP_GetCaps、ButtonCaps 和 ValueCaps 核对。Windows 返回设备初始化时缓存的预解析数据，无法据此还原 USB 原始描述符的逐字节编码。样本不含序列号、设备路径或用户输入。

下表长度含 Windows Report ID 字节。ID 0 表示无编号报告，MI 缺省记为 -1。全部 Feature 长度为 0。

| VID/PID | MI | Page/Usage | Input ID / 字节 | Output ID / 字节 |
| --- | --- | --- | --- | --- |
| 1A2C:151D | 00 | FF06/0001 | 0 / 441 | 0 / 441 |
| 1A2C:151D | 01 | FF06/0001 | 0 / 17 | 0 / 1025 |
| 0DB0:84DF | -1 | FF0A/000A | 1 / 64 | 1 / 64、2 / 1024 |
| 2207:0019 | 00 | 000C/0001 | 0 / 1025 | 0 / 1025 |
| 2207:0019 | 01 | 0001/0006 | 0 / 9 | 0 / 2 |

## 两块副屏

- LX800 的 MI 01 单次可装 1024 字节，MI 00 是对称的 440 字节载荷。仅凭长度不能判定帧头、像素格式、状态回读或保存位置。对照 [liquidctl 的 Kraken 屏幕控制](https://github.com/liquidctl/liquidctl/blob/main/docs/kraken-x3-z3-guide.md) 和 [CoolTop HID 温度屏](https://github.com/Slimbook-Team/cooltop)，没有找到同一 VID/PID 且能证明只写 RAM 的协议。未移植异型号命令，未实现真机渲染和发送。
- Dashboard III 仅取一次系统缓存。两个输出分别为 63、1023 个 8 位字段。不能由此判定哪个负责切页或图像。[MSI 主板手册第 74 页](https://download-2.msi.com/archive/mnu_exe/mb/MEGX870EGODLIKE_English.pdf#page=74) 说明可配置监控显示和上传媒体。Reference 的 MSI Center/Coreliquid 下有 API_Coreliquid.dll 4.2026.0611.01、MSIDTOLEDDll.dll 1.0.0.01、MsiHid.dll 1.0.1.16。只读检索可见 ByteArray_OLED_HWMonitorData、Set_OLED_ShowDisable 和 Set_OLED_BrightnessAndDirection 等符号，也出现不同 PID 的 B130。未证实这些操作适用 84DF，更未证明监控、时钟、关屏或亮度只驻留 RAM。没有调用模块、重启服务、轮询或发包。
- Stage 2 由宿主调用 `DeskProbe.Scan()`，只在 `Online` 时创建 `CreatePreview()`。现有 `Driver.TryEnqueue/TryRender` 和 `LIVE` 封装仅用于内存预览。界面应区分预览和设备显示。未开放任何 USB 输出。

## D200

Reference 安装 UlanziDeck.exe 3.4.8.0。采样时未发现进程，MI 00 使用 GENERIC_READ 和读写共享打开成功后立即关闭。未收集键盘输入，未验证实体按键事件、D200H 旋钮或固件版本。

依据 [D200 抓包记录](https://github.com/edufalcao/ulanzi-deck-open/blob/main/docs/PROTOCOL.md) 与 [JS 编解码器](https://github.com/edufalcao/ulanzi-deck-open/blob/main/app/lib/protocol.js)，控制集合为每包 1024 字节数据。外部样本的键盘 MI 与 Reference 不同。只认本机 MI 00 的 Consumer 集合，禁止读键盘集合。包头为 7C 7C、命令、子命令、载荷长度 UInt32 LE，尾部补零。

| Stage 2 宿主 API | 行为 |
| --- | --- |
| `DeckReader.TryOpen(out reader)` | 仅显式订阅时调用一次。VendorActive 时提示从托盘退出 UlanziDeck，BusyOrDenied 时检查占用或权限，Ambiguous 时检查重复设备。不要结束进程或循环重试。 |
| `reader.ReadAsync(token)`、`DeckCodec.TryKey` | 只读 01/01 按下与抬起，索引 0–13，忽略非按键报告。单消费者，断开或取消后释放。 |
| `DeckMap.Bind/Resolve/Revoke` | 一次按下产生一个动作。支持切场景、暗室、默认音频和自动散热。具体场景或音频目标由宿主按键号解析，沿用授权和回读入口。锁屏、切会话、失去授权或退出时取消订阅、Dispose 并 Revoke。 |
| `DeckCodec.Icon` | 离线合成单键 00/0D ZIP，含清单和 PNG。输入 RGB24，普通键 196×196，宽键 13 为 402×196。 |
| `DeckCodec.Brightness/TryBrightnessAck` | 离线 00/0A 十进制 0–100，03/0A 单字节 BCD 应答只认 0–99。未推测 100 的应答。 |

亮度 ACK 不能提供修改前的亮度。没有确证的原值查询和恢复方式，也无法确认图标更新仅使用 RAM。两种输出均不连接硬件，无实机亮度往返。仅凭 VID/PID 无法区分 D200H 的所有变体。
