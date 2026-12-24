# INZONE H9 II 音频接入

## Reference 实测

2026-12-21，Hub 1.0.21.0 运行中。H9 II 2.4 GHz 链路断开。接收器的三个音频端点仍在线。此次只读，未切默认设备，未改 Hub、注册表或系统音效。

| Core Audio 端点 | 音量与静音 | FxProperties 注册 |
|---|---|---|
| Game 播放 | 100%，未静音 | 5/13 Sony SFX，7/15 Sony 端点效果 |
| Chat 播放 | 100%，未静音 | 6/14 Sony 模式效果 |
| Chat 录音 | 100%，未静音 | 6/14 Sony 模式效果 |

本机 INZONE 扩展 INF 将 054C:0FA8 的 MI_03 关联 Game，MI_00 关联 Chat。INZONEVirtualizer.dll 提供流效果 91E0E40B-B337-4FBA-B5D6-A2A6A5ECC93D 和模式或端点效果 C3E23499-5356-4092-A10A-9821EF789E01。注册情况不代表每个播放流都经过该效果。

- `Driver.ReadInzoneMicrophone()` 返回唯一 Chat 录音端点。调用 `SetInzoneMicrophone(id, gain, muted)` 时先确认身份和状态，使用 IAudioEndpointVolume，逐字段回读。0–100 是端点百分比。本机 [QueryHardwareSupport](https://learn.microsoft.com/en-us/windows/win32/api/endpointvolume/nf-endpointvolume-iaudioendpointvolume-queryhardwaresupport) 的 HardwareVolume、HardwareMute 均为 false。监听走[耳机侧音](../UniHub.Adapter.HeadsetHid/Protocol.md)。
- `Driver.ReadInzoneGame()` 返回唯一 Game 播放端点。`InzoneAudio.ReadEffects()` 从对应 Render 端点的 FxProperties 和 `%APPDATA%/Sony/INZONE Hub/APO/{端点 GUID}.yaml` 读取注册及配置。Reference 的 equalizer 关闭，十段为 0 dB，drc 关闭，virtualizer 启用并加载 downmix.hki。单凭此开关无法证明 360 空间音效已启用。用户配置缺失或格式异常时返回空配置，不借用 ProgramData 模板。
- Windows 目标下 `InzoneAudio.ReadSpatial()` 读取 Game 的 Windows 活动格式和默认格式。本机两者均为空 GUID，设备支持空间音频，Sonic 和 Dolby 耳机格式均返回不支持。可向用户提供 `InzoneSpatial.SettingsUri` 进入声音设置。[微软接口](https://learn.microsoft.com/en-us/uwp/api/windows.media.audio.spatialaudiodeviceconfiguration.setdefaultspatialaudioformatasync) 将直接设置权限限定给该格式的提供方。
- `InzoneProfile.Create / Import / Export` 处理独立的标准轴配置。导入流格式同 Hub 的 SoundProfile.json。本机导入 Flat、Surround=false、压缩关闭。支持 FPS-1、FPS-2、Bass Boost、Flat、Custom，十段 31.5 Hz 至 16 kHz，各 ±12 dB，压缩 Off / Low / High。导出为新配置数组，不覆盖用户文件。Hub 的 APO 文件另含滤波系数及增益补偿，不能靠改配置名或数值模拟生效。没有已核实的第三方实时应用与独立读回接口。
- `InzoneGameSession.Observe(foreground, rules)` 接收宿主的前台进程名。目标可包含画质编号、音频配置、降噪、Game/Chat。宿主注入新鲜读取和逐项验证写入委托。缺任一基线即拒绝切换，音效无法验证时应传空。退出游戏时传空进程，退出会话前显式调用 `Restore()`。恢复失败保留基线，须手动恢复。未接入前台钩子或跨插件调用。

UI 经既有宿主与 IPC 获取能力。新增适配器接口供后续宿主装配，UI 不引用插件。
