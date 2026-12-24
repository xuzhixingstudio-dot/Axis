# Axis (执一) 设备支持矩阵 / Supported devices

> 由 [生成脚本](../scripts/generate-supported-devices.ps1) 生成。请修改源数据。 / Generated from repository data. Edit the sources.

**8 协议包 / packs** · **29 规则 / rules** · **16 适配器清单 / manifests** · **10 官方入口 / support entries**

Tier 1 为标有实机证据的包中精确匹配的规则。Tier 2 按族或掩码匹配。Tier 3 为未标实测的精确识别规则。分级只描述[协议包](OPEN_SOURCE_PACK_SPEC.md)，不代表适配器的完整实测范围。

Tier 1 lists exact rules from packs marked as hardware-tested. Tier 2 uses family or masked matches. Tier 3 lists exact rules without that flag. Pack evidence does not verify every capability or grant write access.

权限是规则上限。请在官方页面核对具体型号。执一不刷写固件。 / Access is a ceiling. Confirm the model on the vendor site. Axis never flashes firmware.

## Tier 1 · 实机验证基准 / Hardware-tested baselines (4)

| 型号 / Model | VID:PID · 识别 / Match | 协议 / Pack | 能力 / Capabilities | 权限 / Access | 官方 / Support |
| --- | --- | --- | --- | --- | --- |
| MEG X870E GODLIKE | <code>0DB0:0076 / UP FF00/0001 / 761 B / ID 80</code> | [hid-ff00-761](../protocols/packs/msi-mysticlight-761-family.json) | 灯光 rgb | 只读 / Read | [msi-board](https://www.msi.com/support/download) |
| Falchion Ace 75 HE | <code>0B05:1C7D / MI_01 / UP FF00/0001 / 65 B</code> | [hid-io-65](../protocols/packs/rog-hid-65b-family.json) | 板载配置 onboardProfile, 快速触发 rapidTrigger, 回报率 pollingRate, 灯光 rgb | 只读 / Read | [rog-gear-link](https://gearlink.asus.com/) |
| Omni Receiver | <code>0B05:1ACE / MI_04 / UP 0059/0001 / 51 B</code> | [lamp-array](../protocols/packs/rog-hid-65b-family.json) | 灯光 rgb | 只读 / Read | — |
| INZONE M10S OLED | <code>EDID SNY0838</code> | [mccs](../protocols/packs/standard-display-ddc.json) | 显示器控制 displayDdc | 受控 / Gated | [inzone-display-m10s2](https://www.sony.com/electronics/support/monitors-sdm-series/sdm-27q102) |

## Tier 2 · 通用协议族 / Protocol families (18)

| 型号 / Model | VID:PID · 识别 / Match | 协议 / Pack | 能力 / Capabilities | 权限 / Access | 官方 / Support |
| --- | --- | --- | --- | --- | --- |
| 通用 / Generic | <code>046D:**** / UP FF00 / 20 B</code> | [hidpp2](../protocols/packs/logitech-hidpp2-family.json) | 电量 battery, 灵敏度 dpi, 回报率 pollingRate | 只读 / Read | [logitech-support](https://support.logi.com/) |
| 通用 / Generic | <code>046D:**** / UP FF00 / 7 B</code> | [hidpp2](../protocols/packs/logitech-hidpp2-family.json) | 电量 battery, 灵敏度 dpi, 回报率 pollingRate | 只读 / Read | [logitech-support](https://support.logi.com/) |
| 通用 / Generic | <code>0DB0:**** / UP FF00/0001 / 761 B / ID 80</code> | [hid-ff00-761](../protocols/packs/msi-mysticlight-761-family.json) | 灯光 rgb | 只读 / Read | — |
| 通用 / Generic | <code>UP FF60/0061 / 33 B</code> | [via-raw](../protocols/packs/qmk-via-raw-family.json) | 板载改键 onboardRemap | 只读 / Read | [via-keyboard](https://usevia.app/) |
| 通用 / Generic | <code>1532:**** / 91 B</code> | [hid-feature-90](../protocols/packs/razer-90b-family.json) | 灵敏度 dpi, 回报率 pollingRate | 只读 / Read | — |
| 通用 / Generic | <code>0B05:**** / UP FF00/0001 / 65 B</code> | [hid-io-65](../protocols/packs/rog-hid-65b-family.json) | 板载配置 onboardProfile | 只读 / Read | — |
| 通用 / Generic | <code>054C:**** / UP FF04/0001 / 64 B</code> | [hid-ff04-64](../protocols/packs/sony-inzone-64b-family.json) | 电量 battery | 只读 / Read | — |
| 通用 / Generic | — | [mccs](../protocols/packs/standard-display-ddc.json) | 显示器控制 displayDdc | 只读 / Read | — |
| 通用 / Generic | <code>10DE:****</code> | [nvml](../protocols/packs/standard-platform-nvml-pawnio.json) | 传感器 telemetry | 只读 / Read | [nvidia-graphics](https://www.nvidia.com/drivers) |
| NCT6791 | <code>Chip C800/FFF8</code> | [pawnio](../protocols/packs/standard-platform-nvml-pawnio.json) | 传感器 telemetry | 只读 / Read | — |
| NCT6792 | <code>Chip C910/FFF8</code> | [pawnio](../protocols/packs/standard-platform-nvml-pawnio.json) | 传感器 telemetry | 只读 / Read | — |
| NCT6793 | <code>Chip D120/FFF8</code> | [pawnio](../protocols/packs/standard-platform-nvml-pawnio.json) | 传感器 telemetry | 只读 / Read | — |
| NCT6795 | <code>Chip D350/FFF8</code> | [pawnio](../protocols/packs/standard-platform-nvml-pawnio.json) | 传感器 telemetry | 只读 / Read | — |
| NCT6796 | <code>Chip D420/FFF8</code> | [pawnio](../protocols/packs/standard-platform-nvml-pawnio.json) | 传感器 telemetry | 只读 / Read | — |
| NCT6797 | <code>Chip D450/FFF8</code> | [pawnio](../protocols/packs/standard-platform-nvml-pawnio.json) | 传感器 telemetry | 只读 / Read | — |
| NCT6798 | <code>Chip D428/FFF8</code> | [pawnio](../protocols/packs/standard-platform-nvml-pawnio.json) | 传感器 telemetry | 只读 / Read | — |
| NCT6799 | <code>Chip D800/FFF8</code> | [pawnio](../protocols/packs/standard-platform-nvml-pawnio.json) | 传感器 telemetry | 只读 / Read | — |
| 通用 / Generic | <code>UP 0059/0001</code> | [lamp-array](../protocols/packs/standard-platform-nvml-pawnio.json) | 灯光 rgb | 只读 / Read | — |

## Tier 3 · 社区识别包 / Community identification (7)

| 型号 / Model | VID:PID · 识别 / Match | 协议 / Pack | 能力 / Capabilities | 权限 / Access | 官方 / Support |
| --- | --- | --- | --- | --- | --- |
| Viper V4 Pro wireless receiver | <code>1532:00E6 / MI_03 / UP 000C/0001 / 91 B</code> | [hid-feature-90](../protocols/packs/razer-90b-family.json) | 电量 battery, 灵敏度 dpi, 回报率 pollingRate, 电源管理 powerManagement, 低电量提醒 lowBattery, 接收器指示灯 receiverIndicators | 只读 / Read | [razer-pointer](https://mysupport.razer.com/app/answers/detail/a_id/4166) |
| Viper V4 Pro wired | <code>1532:00E5 / MI_03 / UP 000C/0001 / 91 B</code> | [hid-feature-90](../protocols/packs/razer-90b-family.json) | 灵敏度 dpi, 回报率 pollingRate | 只读 / Read | [razer-pointer](https://mysupport.razer.com/app/answers/detail/a_id/4166) |
| INZONE H9 II | <code>054C:0FA8 / MI_05 / UP FF04/0001 / 64 B</code> | [hid-ff04-64](../protocols/packs/sony-inzone-64b-family.json) | 电量 battery, 降噪 anc, 侧音 sidetone, 音频平衡 audioBalance, 电源管理 powerManagement | 只读 / Read | [inzone-headset](https://www.sony.com/electronics/support/audio-support/wh-g910n/downloads) |
| INZONE H9 / H7 | <code>054C:0E53</code> | [usb-audio](../protocols/packs/sony-inzone-64b-family.json) | 音频路由 audioRouting | 只读 / Read | — |
| INZONE H5 | <code>054C:0EBF</code> | [usb-audio](../protocols/packs/sony-inzone-64b-family.json) | 音频路由 audioRouting | 只读 / Read | — |
| RTX 5090 D | <code>10DE:2B87</code> | [nvml](../protocols/packs/standard-platform-nvml-pawnio.json) | 传感器 telemetry, 风扇曲线 fanCurve, 显卡功耗上限 gpuPowerLimit | 只读 / Read | [nvidia-graphics](https://www.nvidia.com/drivers) |
| NCT6687-R | <code>Chip D592</code> | [pawnio](../protocols/packs/standard-platform-nvml-pawnio.json) | 传感器 telemetry, 风扇曲线 fanCurve | 只读 / Read | — |

## 适配器清单 / Adapter manifests

能力优先取清单，缺失时列出同一 VID:PID 的协议包线索。空白项见源文件。 / Capabilities come from manifests or matching pack IDs where noted. See linked sources for details.

| 适配器 / Adapter | 设备 / Devices | 能力或线索 / Capabilities or hints |
| --- | --- | --- |
| [BoardRgbVendors](../src/adapters/UniHub.Adapter.BoardRgbVendors/manifest.json) | 048D:5702 &#183; 048D:8297 &#183; 0B05:18F3 &#183; 0B05:1939 &#183; 0B05:19AF &#183; 0B05:1AA6 &#183; 0B05:1BED | rgb &#183; 只读发现 / Read-only discovery &#183; 离线 / Offline |
| [GamepadHid](../src/adapters/UniHub.Adapter.GamepadHid/manifest.json) | DualSense Edge 054C:0DF2 | 离线 / Offline |
| [GenericGpu](../src/adapters/UniHub.Adapter.GenericGpu/manifest.json) | AMD (PCI 1002) / Intel (PCI 8086) &#183; D3DKMT | Telemetry &#183; 只读发现 / Read-only discovery &#183; 离线 / Offline |
| [HeadsetHid](../src/adapters/UniHub.Adapter.HeadsetHid/manifest.json) | INZONE H9 II 054C:0FA8 | 包 / Pack &#183; anc, audioBalance, battery, powerManagement, sidetone |
| [LiveScreenGuard](../src/adapters/UniHub.Adapter.LiveScreenGuard/manifest.json) | TCOMAS LX800 1A2C:151D &#183; MSI Dynamic Dashboard III 0DB0:84DF &#183; Ulanzi 2207:0019 | UniHub in-memory RGB24 preview only |
| [LogitechHidpp](../src/adapters/UniHub.Adapter.LogitechHidpp/manifest.json) | Logitech HID++ 2.0 | battery, dpi, pollingRate &#183; 只读发现 / Read-only discovery &#183; 离线 / Offline |
| [MagneticKeyboard](../src/adapters/UniHub.Adapter.MagneticKeyboard/manifest.json) | ROG Falchion Ace 75 HE 0B05:1C7D &#183; Omni 0B05:1ACE | 包 / Pack &#183; onboardProfile, pollingRate, rapidTrigger, rgb |
| [NvidiaGpu](../src/adapters/UniHub.Adapter.NvidiaGpu/manifest.json) | Gpu | Telemetry |
| [OpenRgbBridge](../src/adapters/UniHub.Adapter.OpenRgbBridge/manifest.json) | MS-7E48 0DB0:0076 | 包 / Pack &#183; rgb |
| [PlatformSensors](../src/adapters/UniHub.Adapter.PlatformSensors/manifest.json) | Nuvoton NCT6791D–NCT6799D (6791/2/3/5/6/7/8/9) &#183; 只读 / Read &#183; 离线 / Offline &#183; ITE Super I/O IT8665E, IT8686E, IT8688E, IT8689E, IT8696E, IT8792E &#183; 只读 / Read &#183; 离线 / Offline | Telemetry |
| [PointerHid](../src/adapters/UniHub.Adapter.PointerHid/manifest.json) | Viper V4 Pro 1532:00E6 &#183; Viper V4 Pro 1532:00E5 | 包 / Pack &#183; battery, dpi, lowBattery, pollingRate, powerManagement, receiverIndicators |
| [QmkVia](../src/adapters/UniHub.Adapter.QmkVia/manifest.json) | QMK / VIA Raw HID v9–v12 | onboardRemap, staticBrightness, rgb, onboardMacros &#183; 只读发现 / Read-only discovery &#183; 离线 / Offline |
| [WebOsTv](../src/adapters/UniHub.Adapter.WebOsTv/manifest.json) | — | displayNetworkControl |
| [WindowsAudio](../src/adapters/UniHub.Adapter.WindowsAudio/manifest.json) | windows | AudioRouting |
| [WindowsDisplay](../src/adapters/UniHub.Adapter.WindowsDisplay/manifest.json) | windows | DisplayTopology, DisplayDdc |
| [WindowsPlatform](../src/adapters/UniHub.Adapter.WindowsPlatform/manifest.json) | windows | PowerPlan, PlatformNetwork |

## 官方固件与工具 / Official firmware and tools

| [目录 / Catalog](../protocols/firmware/catalog.json) | 官方入口 / Official support | 类型 / Channel |
| --- | --- | --- |
| rog-gear-link | [ROG Gear Link 键盘更新 / ROG Gear Link keyboard update](https://gearlink.asus.com/) | web-updater |
| razer-pointer | [Razer 鼠标独立更新器 / Razer mouse firmware updater](https://mysupport.razer.com/app/answers/detail/a_id/4166) | standalone-tool |
| inzone-headset | [Sony INZONE H9 II 耳机固件 / Sony INZONE H9 II headset firmware](https://www.sony.com/electronics/support/audio-support/wh-g910n/downloads) | support-page |
| inzone-display-m10s2 | [Sony INZONE M10S II（SDM-27Q102）U 盘固件 / Sony INZONE M10S II (SDM-27Q102) USB firmware](https://www.sony.com/electronics/support/monitors-sdm-series/sdm-27q102) | support-page |
| inzone-display-m10s | [Sony INZONE M10S（SDM-27Q10S）U 盘固件 / Sony INZONE M10S (SDM-27Q10S) USB firmware](https://www.sony.com/electronics/support/monitors-sdm-series/sdm-27q10s) | support-page |
| msi-board | [MSI 主板 BIOS / MSI motherboard BIOS](https://www.msi.com/support/download) | bios-flash |
| gigabyte-graphics | [GIGABYTE 显卡支持 / GIGABYTE graphics card support](https://www.gigabyte.com/Support/Graphics-Card) | support-page |
| nvidia-graphics | [NVIDIA 显卡驱动支持 / NVIDIA driver support](https://www.nvidia.com/drivers) | support-page |
| logitech-support | [罗技板载配置工具与产品支持 / Logitech Onboard Memory Manager and product support](https://support.logi.com/) | standalone-tool |
| via-keyboard | [QMK / VIA 键盘支持 / QMK / VIA keyboard support](https://usevia.app/) | support-page |

更新 / Regenerate · `pwsh ./scripts/generate-supported-devices.ps1` · CI · `pwsh ./scripts/generate-supported-devices.ps1 -Check`
