# Reference · Viper V4 Pro 接收器实测

2026-12-21 04:20 UTC，Windows 11，1532:00E6。见 [27 组完整 Windows 请求与响应](viper-v4-live-unlocked.json)。只有两条设置命令，均为 07/15。未读序列号，未发固件、配对、唤醒或未知设置命令。未停止原有应用。

## 通道

进程和服务均未匹配 Razer* 或 GameManager*。下表省略实例和 GUID，路径共同前缀为 `\\?\HID#VID_1532&PID_00E6&`。十个集合均可按零权限打开。表尾两列为共享打开，5 表示拒绝访问。长度含 Windows ID。

| 路径 | Page/Usage | 输入/输出/Feature | 读 | 读写 |
| --- | --- | --- | --- | --- |
| MI_00 | 0001/0002 | 9/0/0 | 5 | 5 |
| MI_01&Col01 | 0001/0006 | 16/2/0 | 5 | 5 |
| MI_01&Col02 | 0001/0002 | 9/0/0 | 5 | 5 |
| MI_01&Col03 | 000C/0001 | 16/0/0 | 成功 | 成功 |
| MI_01&Col04 | 0001/0080 | 16/0/0 | 成功 | 成功 |
| MI_01&Col05 | 0001/0000 | 16/0/0 | 成功 | 成功 |
| MI_01&Col06 | 0001/0000 | 16/0/0 | 成功 | 成功 |
| MI_02 | 0001/0006 | 9/2/0 | 5 | 5 |
| MI_03 | 000C/0001 | 0/0/91 | 成功 | 成功 |
| MI_04 | FF13/0001 | 62/62/62 | 成功 | 成功 |

HidP_GetValueCaps 实读 MI_03 Feature ID 为 00。MI_04 的输入、输出、Feature ID 分别为 07、06、14（十六进制）。[Synapse 4 抓包](https://github.com/openrazer/openrazer/issues/2760#issuecomment-4933462400) 中配置走 MI_03，未证明 MI_04 的具体功能。仅查 MI_04 描述符，不向它收发报告。

系统 Raw Input 枚举的六个鼠标集合为上表两个 0001/0002、0B05:1C7D MI_02 Col04、0B05:1ACE MI_01 和两个 UUYCInput 虚拟 HID 集合 Col02、Col03。两轮 150 秒、180 秒的鼠标移动来源检测均未观察到移动事件。无法据此确定此前的指针来源，未保存按键或坐标。

## 结论与复验

- [OpenRazer 传输](https://github.com/openrazer/openrazer/blob/master/driver/razercommon.c) 与 [鼠标驱动](https://github.com/openrazer/openrazer/blob/master/driver/razermouse_driver.c) 对应 Windows 缓冲区 0 为 ID，1 状态，2 事务，3–4 剩余包，5 协议，6 长度，7–8 类和命令，9–88 参数，89 为 3–88 的 XOR，90 保留。V4 配置使用接口 3。04/85 的首参为 00，04/86 和 00/C0 为 01。未发现上述偏移错误。
- 现有 Host 同时轮询，曾见其他命令的响应。对事务、命令和校验不匹配的帧一律丢弃。取样避开轮询，在同一 MI_03 句柄上用 HidD_SetFeature 发送请求，再用 HidD_GetFeature 读取。只对匹配的 Busy 补读，不重发 SET。样本全部一次应答。
- 07/80 使用 1F 等待 20、40、60、80 ms 均返回 04。抓包计数器 00、01、02、03、04、1D、1E 对应的鼠标查询同样超时。3F、FF 没有该型号依据，未试探。00/93、00/87 按 [wireless-enumeration](https://github.com/user-attachments/files/29881488/viper-v4-pro-openrazer-2760-2026-07-10.zip) 原样查询，前者成功返回 01 02 01 00，后者超时。未将 00/93 解释为鼠标固件。
- 07/95 成功，左中右依次为连接质量、电量、回报率。独立双读原值 02 01 03，07/15 仅关闭右灯，ACK 回显及两次 GET 均为 02 01 00。立即恢复，ACK 回显和两次 GET 均为 02 01 03。实写使用独立 Windows HID 探针。普通权限下另用 Release 驱动实读到原值，三灯 ReadWrite、DPI 和回报率 Read。驱动写入路径用原帧离线回放。
- 旧版因鼠标查询超时跳过接收器三灯读取。新版本在完整匹配此接收器的两个控制集合时，独立核验 07/95。无线超时仍禁止鼠标设置写入。接收器回包证明 USB 通道可用，不能证明鼠标在线。公开重连抓包在鼠标断电时也出现 04，仍需在确认实体鼠标正在移动时复测，才能区分休眠、断电、配对或无线链路问题。
