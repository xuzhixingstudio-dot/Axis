# Reference · Viper V4 Pro 无线 GET 复测

## 主工作台接入

阈值与接收器三灯现已接入受控驱动。三灯仅在唯一 00E6 接口、常规查询成功且 DPI 表有效时尝试 GET。各项取得有效回读才允许用户提交，写前重新核对，写后独立 GET，失配停止并留待手动复验。本次仍未在实机验证写入。以下为接入前的协议取证记录。

## 2026-12-21 02:53:43 UTC

唯一的 1532:00E6 MI_03，单次 `07/80` 电量查询。Windows 请求前缀 `00 00 1F 00 00 00 02 07 80`，回复仅偏移 1 改为 `04`。两帧偏移 89 均为 `85`，其余字节为零。接收器在线，鼠标未确认唤醒，不将超时显示为 0%。未补发、未查询版本、未发 SET。

复核 [#2760 的 Synapse 4 抓包说明](https://github.com/openrazer/openrazer/issues/2760#issuecomment-4933462400) 和 [7 组附件](https://github.com/user-attachments/files/29881488/viper-v4-pro-openrazer-2760-2026-07-10.zip)，有线和无线的 DPI 表、回报率、休眠和低电阈值共用载荷。单档仍使用 `04/06`，X/Y 各 100–50000，步进 1。休眠限 60–900 整分钟秒数。低电阈值 `07/01` 用 `(percent * 255 + 50) / 100` 整除，5–100%。沿用原有 `07/81` 读取，新增 SET 只做离线编解码。

接收器三灯按左中右排列。`07/15` 和 `07/95` 长度均为 3，0–4 对应熄灭、电量、连接质量、回报率、DPI 档。02 的含义在上述抓包中由默认配置和菜单推定，[OpenRazer 公共实现](https://github.com/openrazer/openrazer/blob/master/driver/razerchromacommon.c) 声明为连接状态。[上游驱动](https://github.com/openrazer/openrazer/blob/master/driver/razermouse_driver.c) 三灯入口限其他型号。附件有 V4 的 SET 和 ACK，未见成功的 `07/95` 原始帧。三灯编解码仅离线使用，GET 回复测试为合成样本。

**待抓包验证**。Smart Tracking、非对称截断 LOD、Frame Sync、角度校准、动态灵敏度。核对 [V4 手册](https://dl.razerzone.com/master-guides/RazerSynapse4/VIPERV4PRO-00000229-en.pdf)、[OpenMouse V4 驱动](https://github.com/OpenMouse-Project/mouse-protocol/blob/main/src/drivers/razer/viper-v4-pro-hid.ts) 和 [V3 实测](https://github.com/OpenMouse-Project/mouse-protocol/blob/main/docs/razer-testing.md)，未确认可用于 00E5/00E6 的字节定义。未移植其他型号的 LOD 命令，未将本地校准模型映射为 HID。无 Synapse Web 设备通信实测。

## 早期多项只读采样

2026-12-21 01:45:43 UTC，在唯一匹配的 1532:00E6 MI_03 上打开同一句柄。Reference 的 TLC 为 000C/0001，输入、输出、Feature 为 0/0/91。MI_04 只枚举。Windows 报告首字节是 ID 00，USB 有效报告长 90 字节，Feature 的 wValue 为 0300，wIndex 为 0003。HidD_SetFeature 只封装 GET，等 60 ms 后 HidD_GetFeature。无设置写入，无序列号查询。

[本机原始请求、响应与结果](viper-v4-live.json)按实测顺序保存。11 个回复均匹配事务、命令和 XOR，状态 04，无 Busy，无有效值。没有 02 样本。接收器在线，鼠标链路状态未知。

| GET | 事务号（十六进制） | data_size（十进制） | 首参数 |
| --- | --- | --- | --- |
| 00/81 版本 | 1F | 2 | 00 |
| 07/80 电量 | 1F、1E | 2 | 00 |
| 07/84 充电 | 1F、1D | 2 | 00 |
| 04/85 当前 XY | 1F | 7 | 00 |
| 00/C0 回报率 | 1F、02 | 2 | 01 |
| 04/86 DPI 表 | 01 | 80 | 01 |
| 07/83 休眠秒数 | 03 | 2 | 00 |
| 07/81 低电阈值 | 04 | 1 | 00 |

## 依据与结论

- [OpenRazer 驱动](https://github.com/openrazer/openrazer/blob/d2ef6275b0a4b8accc30df10993dd0c2ed7f26dd/driver/razermouse_driver.c) 的 V4 两个 PID 使用 index 3，V3 Pro 无线和独立 HyperPolling Dongle 走默认 index 0。V4 的单项 04/85 为 NOSTORE 00，事务号 1F。没有找到 3F、FF 用于 V4 的依据，未发送。
- [#2760](https://github.com/openrazer/openrazer/issues/2760) 是 issue。[附件](https://github.com/user-attachments/files/29881488/viper-v4-pro-openrazer-2760-2026-07-10.zip) 的 wireless-config 抓包中，Synapse 用不同事务计数器查询。04/86 用 01 存储参数，固定 80 字节回复，激活档和各项编号从 1 开始。04/06 写表长度为 3 + 7 × 档数，激活档从 1 开始，项编号从 0 开始。00/C0 参数 01 00，返回 01 加速率码，125、500、1000、2000、4000、8000 Hz 对应 40、10、08、04、02、01。07/83 返回大端秒数，07/81 返回 0–255 比例值。阈值只读。
- [此前的单字节 00/C0](viper-reference-timeout.md) 和本次双字节查询均超时。先查 00/81 未恢复链路。上游 wireless-reconnect 中鼠标断电也会收到 04。无法仅据此判断休眠、断电或距离，也没有证据说明需要额外唤醒命令。Poll 重新读取，无软件唤醒或输入模拟。
- 电量、充电及 8K 查询仅在首次匹配超时时试一次抓包中的另一事务号。有效后同一句柄固定使用，忙时只补读。实机写入须先有有效 GET，写前重查，写后独立回读。DPI 只按表读改写，保留其他档位。休眠限 1–15 整分钟。失败保留降级标记，普通 Pull 不清除。显式 Recheck 用两次与当前快照一致的 GET 专项复验，成功后仍需手动重试。写入和恢复只经离线验证。
- 抓包没有 LOD 或非对称截断的读写定义，[OpenMouse 的 V4 实现](https://github.com/OpenMouse-Project/mouse-protocol/blob/main/src/drivers/razer/viper-v4-pro-hid.ts) 同样将其列为未映射。保留离线模型，不发设备命令。
