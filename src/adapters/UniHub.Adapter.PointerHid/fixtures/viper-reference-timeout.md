# Reference · Viper V4 Pro 单轮只读复测

2026-12-20 19:50:58 EST，唯一匹配的控制集合为 1532:00E6 MI_03，Windows 报告页/用法为 000C/0001，输入、输出、Feature 长度为 0/0/91。MI_04 为 FF13/0001，长度为 62/62/62，只核对描述符。未发现 00E5。

用仓库的 WindowsHid 枚举和内存中的只读探针查询。每项只发一次固定 GET，事务号 1F，等待 60 ms 后读取，未触发 Busy 补读。原始收发字节见 [JSON](viper-reference-timeout.json)。Windows 的 HidD_SetFeature 在此只承载 GET 请求。无设置写入，无序列号查询。

| GET | 类/命令 | 返回状态 | XOR |
|---|---|---|---|
| FirmwareVersion | 00/81 | 04 | 83 |
| BatteryLevel | 07/80 | 04 | 85 |
| ChargingStatus | 07/84 | 04 | 81 |
| DpiXY | 04/85 | 04 | 86 |
| PollRate | 00/85 | 04 | 84 |
| PollRate2 | 00/C0 | 04 | C1 |

## 排查结论

- 六帧均为 Windows ID 00 加 90 字节报告。协议字节 2–87 异或写入 88，换算至 Windows 缓冲区为 3–88 异或写入 89。原校验范围正确，回包的事务号、命令和校验都匹配。不能把超时帧中全零的参数解作电量、充电态或传感器数据。
- [OpenRazer V4 分支](https://github.com/openrazer/openrazer/blob/d2ef6275b0a4b8accc30df10993dd0c2ed7f26dd/driver/razermouse_driver.c) 对两种 PID 都走接口 3 和事务号 1F，DPI GET 用 NOSTORE 00。取消其他型号事务号回退，不试探 3F 或 FF。[Viper 等待常数](https://github.com/openrazer/openrazer/blob/d2ef6275b0a4b8accc30df10993dd0c2ed7f26dd/driver/razermouse_driver.h#L137) 为 59900 微秒。原先 10 ms 偏短，原 DPI GET 参数为 01。改为 60 ms 和 00 后仍全部超时，无法把旧结果归因于任一项。
- [协议状态定义](https://github.com/openrazer/openrazer/blob/d2ef6275b0a4b8accc30df10993dd0c2ed7f26dd/driver/razercommon.h#L99-L114) 将 04 定义为无响应或超时。[V4 有线、无线和重连抓包](https://github.com/openrazer/openrazer/issues/2760) 表明鼠标关机后接收器也会保留枚举并返回 04。现有证据只能确认接收器在线，不能确认鼠标休眠、关机、超出范围或事务号错误。无线状态保留 Unknown，等待后续轮询读通。
- [OpenRazer 编码](https://github.com/openrazer/openrazer/blob/d2ef6275b0a4b8accc30df10993dd0c2ed7f26dd/driver/razerchromacommon.c) 的 00/C0 请求长度为 1，取回复的第二参数。仅在回复声明两字节时使用该值。Synapse 抓包还记录了长度 2、参数 01 00 的查询，未在本轮尝试。V4 仅用抓包验证的 00/40 参数 01 加速率码写回，旧版 00/05 仅离线编码。04/05 单项 DPI 依据 OpenRazer，Synapse 抓包中的 04/06 档位表不进入写入通路。
- 驱动的受控写入仅在独立模拟响应中验证。按能力在当前账户的 %LOCALAPPDATA%/UniHub/Viper 保留未验证写入标记，两种 PID 共享。只有应答与另一次实时 GET 均匹配才能清除本次标记。主机读取入口 FeatureProbe.Read 只做查询。
