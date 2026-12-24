# webOS SSAP 联调

参照 [bscpylgtv 端点表](https://github.com/chros73/bscpylgtv/blob/master/bscpylgtv/endpoints.py) 和 [注册与状态处理](https://github.com/chros73/bscpylgtv/blob/master/bscpylgtv/webos_client.py)。样本为合成数据，尚未在电视上验证权限和固件兼容性。

- 由宿主从用户明确指定的本地配置构造 `Settings`。仅允许规范的 RFC 1918 IPv4 单地址，保守排除末段 0 和 255。仅连接 WSS，端口默认为 3001，可指定 1–65535，使用系统证书验证。自签名设备可显式提供已独立核实的电视证书 SHA-256 指纹。无发现、代理、重定向或明文回退。
- 首次配对由用户明确发起。`PairAsync()` 只返回密钥，`PairAndSaveAsync(store)` 在电视授权成功后将密钥和本次配对的地址、端口及证书指纹一起保存。加载密钥后新建驱动并调用 `PullAsync()`，普通读取不会自动发起无密钥配对。
- `WebOsConfigStore.Save(settings)` 在同目录原子替换 `%LocalAppData%\UniHub\tv.json`，`Read()` 返回已验证的设置，文件不存在时返回空。配置字段为 `ip`、`port`、`mac`、`clientKey` 和 `certificateSha256`。密钥按现有宿主格式明文保存在用户目录，禁止写入诊断或提交。
- 仅在手动确认后调用 `ApplyAsync`。使用前台应用标识判断 HDMI 1–4，其他应用的 HDMI 状态为未知。息屏只使用 active 待机参数。待机若先断线，结果视为未确认，故障锁不会被普通读取清除。
- 暂停和维护锁关闭套接字。解锁后需显式 `Resume()` 并重新读取。生产启用前仍需合流方注册、独立签名清单和实机只读核验。

## Stage 2 宿主接口

由宿主串行调用 `Driver`。新注册权限含 CONTROL_AUDIO、LAUNCH、WRITE_NOTIFICATION_TOAST。已配对电视若拒绝新权限，须由用户明确重新配对。未连接时仅允许执行已配置的网络唤醒和显式连接流程。

| 调用 | 验证依据 |
| --- | --- |
| `SendWakeAsync()` | 已配对且已登记单播 MAC 时，向本地广播地址 UDP 9 发送一次 102 字节魔术包。与平台现有 WoL 入口二选一。返回成功仅表示已发送，后续通过 PullAsync 确认开机。 |
| `PullAsync()`、`Current.Power`、`Current.ForegroundApp` | getPowerState 和亮屏状态下的 getForegroundAppInfo。先完成 Pull，再调用下列接口。 |
| `ApplyAsync(Command.Standby / ScreenOff / ScreenOn)` | system/turnOff 或 tvpower 的 turnOffScreen、turnOnScreen，复读电源状态。 |
| `GetVolumeAsync()`、`SetVolumeAsync(0–100)`、`SetMuteAsync(bool)`、`ToggleMuteAsync()` | audio/getVolume 的平铺及 volumeStatus 嵌套响应。缺少静音状态时再读 audio/getStatus。写入后独立查询。 |
| `GetInputsAsync()`、`SwitchInputAsync(id)` | 重新拉取 tv/getExternalInputList 的 devices，只有能对应前台应用的在列输入源才发 tv/switchInput。保留已有 ApplyAsync 的 HDMI 1–4 接口。 |
| `LaunchAsync(appId)` | system.launcher/launch 只传应用 ID，核对前台应用。 |
| `ToastAsync(message)` | system.notifications/createToast 接受最多 256 个字符的单行文本。仅确认 SSAP 接受请求，无法证明用户看到了通知。 |

有状态操作先读当前值，目标相同则不重复写入。一次写入后最多回读四次，间隔 250 ms。失配时通过 `Notice` 返回目标与观测值，断开连接并保持本实例只读。手动重连可重建驱动，再次 Pull。无后台重发。

## 离线验证

先构建同一配置的完整解决方案，再运行 `dotnet test UniHub.sln -c Release --no-build`。Tier2 测试工程没有电视项目引用，`DeskAccessoriesFullParityTests` 从同一工作树和构建配置加载适配器。模拟端点使用 IPv4 回环 TCP 上成对的 WebSocket 帧流，跳过生产 TLS 握手。WoL 测试截取待发字节，不发送 UDP。未扫描网络，也没有在真实电视上验证授权、唤醒和显示结果。
