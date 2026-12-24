# 原生界面能力指南 · UI capability guide

先读取设备快照，再展示可用控件。下表按面板列出契约、动作与确认要求。文末列明模拟和真机边界。

## 接入流程

UI 只引用 Shared。入口见 [Hub](../src/UniHub.Shared/Hub.cs)、[专业能力](../src/UniHub.Shared/Professional.cs)、[灯光与电视](../src/UniHub.Shared/LivePeripherals.cs)、[显示与散热](../src/UniHub.Shared/Platform.cs) 和 [热控命令](../src/UniHub.Shared/LiveControl.cs)。

按 `Device.Find<T>()` 发现能力。不要按型号或设备 ID 分支。使用 `IHubIpcClient.ExecuteAsync(new Write(device.Id, patch))`，后续界面以返回的 `Reply.State` 为准。设备离线、已释放、维护中、只读、降级都要禁用写入。失配展示 `Reply.Message`，用户手动调用 `RetryRead(device.Id, capabilityId, code)`，核对新值后重新提交。单设备释放和重连用 `SetReleased`。所有 Mock 操作均无硬件 I/O。

| 面板与 Shared 类型 | 命令和注意事项 |
|---|---|
| 磁轴 · KeyboardMatrix、MatrixKey、KeyboardEffect、EffectBank、TouchBar、Swipe、SideLever | 进入详情发 RefreshKeyboardMatrix。Keys 为空表示尚无完整基线。按 Row、XUnits、WidthUnits 排版，提交 KeyId。MatrixEdit 派生的 SetKeyActuation、SetKeyDeadzone、SetKeyRapidTrigger、SetKeyBinding、SetKeyboardEffect、SetTouchBar、SetSideLever 逐次确认，Confirmed 默认 false。死区按 0.10 mm 取整。使用各灯效自己的 Speeds。模拟光单独提交，仅开放已验证的静态模式。 |
| 校准 · DisplayDdc、Vcp、PicturePreset、DisplayTuning | 遍历 Items 和 Choices，以每项 Access、Range、Options 为准。SetDisplayPicturePreset、SetDisplayTuning，基础项沿用 SetVcp。HDR 时预设受限。SupportsSizePreview 时用 SetDisplaySizeMode，居中与关闭两态。读取 HubSnapshot.SizePreviewDevice 与 DisplayConfirmationDeadline。ConfirmDisplaySizeMode 和 RevertDisplaySizeMode 直接发给客户端，不包 Write。超时 15 秒自动回滚。 |
| 鼠标 · PointerPro、Dpi、PollingRate、SensorRotation、SensorTracking、SensitivityStyle、SensitivityCurve、SensitivityNode、PointerButton、PointerBinding、ButtonAction、PollingSettings、SensitivityMatch | 进入详情发 RefreshPointerPro。先看 Editable 和各字段实读状态。Evidence 表示证据来源。SetDpiAxes、SelectDpiStage 从 0 编号，SetPollingRate、SetPointerRotation、SetPointerTracking、SetPointerSensitivity、SetPointerButton、SetSmartPolling。自定义曲线传 3–5 个 Nodes 和空 Samples，或传 250 个 Samples。Shift 区分第二层。SensitivityMatch.Calculate 只计算目标。开启智能回报率前先把当前值手动调到 DesktopHz。 |
| 声音 · AmbientSound、GameAudio、EqPreset、EqProfile、CompressionLevel、GameProfile | 耳机发 SetAmbientSound，ANC、侧音和混音沿用原命令。GameAudio 在会话音频设备上，按实际 MicrophoneId 发 SetInzoneMicrophone。SetEqProfile、ExportEqProfile、ImportEqProfile、SaveInzoneGameRule。导出读 GameAudio.ExportJson，导入传单份配置 JSON。实机使用原厂格式数组，Mock 使用本地 EqProfile JSON。规则按进程名匹配，退出按仍归本程序控制的值恢复。EQ 为本地配置，APO 和空间音效只读。 |
| 内存 · Lighting.Memory、MemoryLights、DimmLight、MemoryAction | SetMemoryLight(action, color, speed, dimm)。Dimm 为空表示全部，按当前枚举到的控制器地址升序编号。静态和呼吸接受颜色，呼吸、彩虹、ColorCycle 接受速度 0–4。Restore 按基线整组恢复。MemoryRequest 为服务内部转发。接管主板灯光用 TakeOverLighting(true)，需确认。 |
| 热控 · Telemetry、FanCurve、FanChannel、FanTiming | SetDuty、FollowTemperature（Points、Timing）、RestoreAuto、SetPowerLimit、SetTemperatureTarget。按 TemperatureSources 选择温源。水泵需 PumpConfirmed，最低 40%。温度目标范围为空则禁用，Windows 参考机 实测未提供。显存频率和三扇状态读 memoryClock、fanPolicy1–3 和 fan、fan2、fan3。仅服务可写，禁止直接向硬件发命令。 |
| 按键台与副屏 · DeckControls、DeckBinding、DeckOperation、HidSummary、HidCollection | SetDeckBinding，索引 0–13。按键台显式绑定才订阅，共享打开失败显示 Connection。切场景使用已登记的场景 ID，音频使用端点 ID。释放或锁屏后重新授权。副屏只读描述符。 |
| 电视 · DisplayNetworkControl、ScreenInput、ScreenAction | ConfigureScreen 后 ControlScreen(Pair)。Refresh 取音量、静音和输入列表。Wake 只确认已发包，Standby 关机，Off / On 息屏与亮屏。Volume、Mute（0/1）、Hdmi 用 Input，SwitchInput、Launch、Toast 用 Text，通知只确认应答。 |

## 验收范围

`--mode=mock` 提供 15 张设备卡。包含 83 键和 10 个灯效库、五档 XY、双层按键、专业 VCP、十段 EQ、四条内存、三路 GPU 风扇、九路主板通道、按键台、两块副屏和电视。Mock 热控保留原有 Tier 2 只读预览。实机按设备实读裁剪。专业键鼠快照按需刷新，未取到的数据不补样本。

交互功能由常驻 Host 执行。SessionAgent 通过 Agent 管道上报前台状态，Daemon 通过 UI 管道提供全屏游戏状态、提权灯控和热控。专业功能联调请运行同一版本的 Host、SessionAgent 和 Daemon。未升级的安装版无法执行新增命令。
