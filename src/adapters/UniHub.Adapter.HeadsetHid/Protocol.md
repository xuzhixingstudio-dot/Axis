# INZONE H9 II 控制通道

仅打开唯一的 `054C:0FA8 / MI_05 / FF04 / Usage 1 / 64 B` 控制集合。MI_00、MI_03 留给音频驱动，FF13 只核对元数据。[早期样本](fixtures/h9-ii-live.json)保留接收器断链时的应答。

调用 `Driver.Pull(includeTimer: true)` 读取完整状态。无参 `Pull()` 沿用常规轮询，省去系统状态查询，此时定时器不可写。没有唯一接收器时 Status 为空。接收器在线但链路断开时仅查询链路，Connected 为 false。单项应答不合法时该值为空。

| 能力 | 读取 | 操作及核验 |
|---|---|---|
| 2.4 GHz 链路 | 接收器 0x01 | 只读，0 断开，1 连接 |
| 电量与充电 | 耳机 0x04 | 只读，充电标记和 0–100 电量 |
| 降噪、通透、关闭 | 0x41 | Write(SetAnc) 只改模式，保留环境声级别和人声聚焦，核对四字节 |
| 侧音 | 0x23 | SetSidetone(0..10) 或 SetSidetoneEnabled，0 关闭，第二字节须为 FF |
| Game/Chat | 0x22 | SetBalance(0..100)，步长 10，0 全游戏，50 居中，100 全聊天 |
| 自动关机 | 系统状态 0x08 第 18 字节（从报告 ID 起算，偏移从 0 开始） | SetAutoPowerOff 写 0x81，分钟数为 0、5、15、30、60 或 180，0 永不 |
| 十段 EQ、空间音效 | PC 端 Sony APO | TenBandEqPreset 和 SpatialAudioEnabled 保留为空，无 HID 操作。EncodeEqModel 仅供本地模型使用 |

每次修改前重新检查链路与当前值。发出 SET 后要求相同事务号的通知和独立 GET，不以主动推送代替回读。失败时 Notice 给出目标和实际值，停止本次操作。手动 Revalidate 连读两次核对故障字段，成功后可重新提交。实际断开再连接后也需取得有效新读数。不会重放失败命令。Pause 或 Release 释放句柄，维护结束后需 Resume 再 Pull。

## Reference 首次在线实测（2026-12-23）

[脱敏设置载荷](fixtures/h9-ii-awake-live.json)。2.4 GHz 已连接，电量 77%，未充电。环境音 20、关注语音关闭 → 降噪 → 环境音，四字节完整恢复。侧音 4 → 3 → 4，游戏/聊天 40 → 50 → 40，定时 15 → 30 → 15 分钟，独立 GET 逐字节恢复。关闭降噪和环境音的第三态本轮未切换。

- 混音写 41 收到 41 的通知，独立 GET 始终为 40。按[公开协议](https://github.com/penguinwokrs/openinzone/blob/main/docs/PROTOCOL.md)改用 10 步进，实测向中间移动一格并恢复。保留原始读数，拒绝提交不在步进上的值。
- 定时 0x81 写双分钟值，0x08 状态载荷偏移 5、6 同步变化。目标和恢复均观察到连续两次旧值，再读才更新。对混音和定时只在读到原值时每 75 ms 补一次 GET，最多补四次。其他实际值立即交由驱动判定，SET 不重发。

## Reference 补验（2026-12-21）

Hub 1.0.21.0 运行期间，唯一 MI_05 / FF04 接收器响应链路 GET，Connected=false。没有发送耳机设置命令。下列环境声编辑只经离线接收器验证。实际音频端点、音效配置和游戏规则见[音频接入说明](../UniHub.Adapter.WindowsAudio/Inzone.md)。

- `Driver.Ambient` 给出 0x41 整块设置，`AmbientAccess` 为读写时可调。调用 `SetAmbient(level: 1..20, voiceFocus: true/false, mode: AncMode.Ambient)`，每个字段都可省略，至少提供一个。
- 第 0 字节为模式，第 1 字节为级别，第 2 字节必须为 FF，第 3 字节为关注语音。写前重新 GET，保留未编辑字段。SET 通知后独立 GET 核对全部字段，手动复验同样比较完整配置。侧音承担耳机麦克风监听，不开启 Windows 回放。

## 报文依据

- [HeadsetControl H9 II](https://github.com/Sapd/HeadsetControl/blob/master/lib/devices/sony_inzone_h9_ii.hpp) 调用[共享协议](https://github.com/Sapd/HeadsetControl/blob/master/lib/devices/protocols/sony_inzone_protocol.hpp)的 H9 II 双字节定时分支，两个字节都写分钟数。侧音上限在该项目中标为推测，因此只开放另两份资料支持的 0–10。
- [ZoneOut H9 II 规格](https://github.com/marcinjakubowski/zoneout/blob/master/SPECS.md) 给出 0x08 的分钟偏移、侧音和混音字段。其定时写入示例将第二字节固定为 05，与 HeadsetControl 有差异。本适配器只使用后者的型号专用实现，已由 Reference 独立回读验证，不在失败后尝试其他布局。
- [openinzone](https://github.com/penguinwokrs/openinzone/blob/main/docs/PROTOCOL.md) 说明混音方向、环境声配置块及 PC 端 EQ 与空间音效处理。初代 H9 的单字节定时写法不用于 H9 II。未找到后两项在 H9 II 的已验证 MI_05 报文。
