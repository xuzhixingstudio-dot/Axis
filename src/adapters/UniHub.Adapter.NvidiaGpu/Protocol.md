# Reference 显卡控制与回读

## 服务接口

- `Probe.Capture()` 提供 `GraphicsMHz`、`MemoryMHz`、功耗与上限、显存占用、温度，以及三路转速和 `Policy1/2/3`。遥测新增 `memoryClock` 和 `fanPolicy1/2/3`。策略数值 0 自动、1 手动，显示文案取 Status。
- `Codec.Motion(rpm, policy)` 区分自动零转速、自动运转、手动停转、手动运转与未知。归还自动后可能仍有惯性转速。通过 `NvmlControl.RestoreFan(index)` 允许硬件自行停转，禁止以手动 0% 模拟自动停转。
- `NvmlControl.TryOpen` 仅读取初态。风扇索引从 0 起，使用 `SetFanSpeed` 或 `SetFanCurve`，通过 `RestoreAll()` 一并归还。热控仅供服务调用。启动时不接管，断电、强杀或驱动故障时无法保证归还。
- `NvmlSnapshot.Acoustic` 为空时禁用温度目标。支持时 `SetTemperatureTarget(int celsius)` 写前重读范围，钳位到设备上下限，再读回确认。超时、休眠和退出时恢复接管前的温度目标。禁止通过写 GPU_MAX 代替声学目标。

## Reference 实测

[风扇记录](fixtures/rtx5090d-fans-live.json)显示分别请求 35% 后仅目标通道进入手动。Fan 0 和 1 约两秒后主动归还。Fan 2 通过测试时钟包装器停止周期采样，保留真实系统计时器与 NVML 读写。3060 ms 时已收到 SensorTimeout，三路均自动，4066 ms 时均为零转速。功耗上限保持 600 W。

[温度阈值](fixtures/rtx5090d-acoustic-live.json)中 ACOUSTIC_MIN/CURR/MAX 均返回 3，未下发温度写命令。依据 [NVML 头文件](https://github.com/NVIDIA/go-nvml/blob/main/pkg/nvml/nvml.h) 和 [NVAPI 公开接口](https://github.com/NVIDIA/nvapi/blob/main/nvapi_interface.h)，未找到能确认恢复厂商默认频率偏移的配套接口。锁频重置和 P-state 偏移不同，未开放超频或执行频率写入。

[只读探测](fixtures/aorus-rgb-probe-live.json)限定 PCI 10DE:2B87、SUBSYS 41881458，按 [OpenRGB NVAPI 总线](https://github.com/CalcProgrammer1/OpenRGB/blob/master/i2c_smbus/Windows/i2c_smbus_nvapi.cpp)使用非 DDC 端口 1，只读四字节，不发寄存器地址。四个地址都返回 -1。该错误不足以推断控制器不存在或协议已变化。[Fusion 2 识别](https://github.com/CalcProgrammer1/OpenRGB/blob/master/Controllers/GigabyteRGBFusion2GPUController/GigabyteRGBFusion2GPUControllerDetect.cpp)需要先发八字节命令，未执行。没有确认签名、易失写入方式或可读基线，未开放显卡灯效。
