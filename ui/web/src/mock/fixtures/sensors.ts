import type { DeviceDescriptor } from '@unihub/shared';

export function sensors(BASELINE_TIME: string): DeviceDescriptor[] {
  return [
    {
      id: 'dev-gpu-01',
      displayName: 'GIGABYTE AORUS RTX 5090 D',
      subtitle: '显存 32 GB · GDDR7 / VBIOS 98.02.31.00.a4',
      category: 'gpu',
      vendorKey: 'gigabyte',
      vendorLabel: 'GIGABYTE',
      shortName: 'RTX 5090 D',
      tier: 1,
      transportLabel: 'NVML / NVAPI User-Mode',
      hardwareId: 'PCI\\VEN_10DE&DEV_2B87&SUBSYS_41881458',
      connectionStatus: 'online',
      handleState: 'read-only-observer',
      pullFirstBaselineAt: BASELINE_TIME,
      notes: '可查看温度、功耗和转速，风扇由显卡自动管理 · NVML',
      capabilities: [
        {
          id: 'telemetry',
          label: '显卡监测 · GPU',
          tier: 1,
          access: 'read',
          health: 'healthy',
          reason: '只读监测 · NVML/NVAPI',
          lastSyncedAt: BASELINE_TIME,
          syncSource: 'pull',
          state: {
            provider: 'NVML / NVAPI Official User-Mode',
            pollIntervalMs: 1100,
            metrics: [
              {
                id: 'gpu-temp',
                label: '核心温度 · GPU',
                value: 52.4,
                unit: '°C',
                decimals: 1,
                min: 20,
                max: 95,
                warnThreshold: 83,
                group: 'thermal',
                history: [49, 50, 50.5, 51, 51.8, 52, 51.6, 52.1, 52.5, 52.2, 52.4, 52.4]
              },
              {
                id: 'gpu-power',
                label: '整卡功耗 · Board',
                value: 148,
                unit: 'W',
                decimals: 0,
                min: 0,
                max: 600,
                warnThreshold: 550,
                group: 'power',
                history: [128, 134, 141, 138, 145, 152, 146, 149, 144, 151, 147, 148]
              },
              {
                id: 'gpu-clock',
                label: '核心频率 · Graphics',
                value: 2685,
                unit: 'MHz',
                decimals: 0,
                min: 210,
                max: 3100,
                group: 'clock',
                history: [2520, 2580, 2640, 2610, 2670, 2690, 2655, 2680, 2675, 2695, 2680, 2685]
              },
              {
                id: 'gpu-vram',
                label: '显存占用 · VRAM',
                value: 9.4,
                unit: 'GB',
                decimals: 1,
                min: 0,
                max: 32,
                group: 'memory',
                history: [8.8, 8.9, 9.0, 9.1, 9.2, 9.2, 9.3, 9.3, 9.4, 9.4, 9.4, 9.4]
              },
              {
                id: 'gpu-fan',
                label: '风扇转速 · Fan',
                value: 1180,
                unit: 'RPM',
                decimals: 0,
                min: 0,
                max: 3200,
                group: 'fan',
                history: [1120, 1140, 1150, 1150, 1165, 1170, 1170, 1180, 1175, 1185, 1180, 1180]
              }
            ]
          }
        },
        {
          id: 'fanCurve',
          label: '风扇曲线 · GPU Fan',
          tier: 2,
          access: 'locked',
          health: 'healthy',
          reason: '硬件自动控温 · Hardware Auto',
          lastSyncedAt: BASELINE_TIME,
          syncSource: 'pull',
          state: {
            watchdogActive: true,
            watchdogTimeoutSec: 3,
            safetyGatesPassed: 6,
            safetyGatesTotal: 6,
            channels: [
              {
                id: 'gpu-fan-a',
                name: '三风扇组 · Hardware Auto',
                isPump: false,
                currentRpm: 1180,
                currentDuty: 36,
                hardwareAuto: true,
                points: [
                  { tempC: 30, dutyPercent: 0 },
                  { tempC: 45, dutyPercent: 30 },
                  { tempC: 60, dutyPercent: 52 },
                  { tempC: 72, dutyPercent: 75 },
                  { tempC: 83, dutyPercent: 100 }
                ]
              }
            ]
          }
        }
      ]
    },
    {
      id: 'dev-system-01',
      displayName: 'MEG X870E GODLIKE + 9950X3D',
      subtitle: 'MS-7E48 · 192GB DDR5-6000 · LHM + Signed PawnIO',
      category: 'system',
      vendorKey: 'msi',
      vendorLabel: 'MSI',
      shortName: 'X870E',
      tier: 1,
      transportLabel: 'LHM + Signed PawnIO',
      hardwareId: 'ACPI\\MS-7E48\\NCT6687-R',
      connectionStatus: 'online',
      handleState: 'read-only-observer',
      pullFirstBaselineAt: BASELINE_TIME,
      notes: '只读监测温度和转速，保留主板散热策略 · PawnIO',
      capabilities: [
        {
          id: 'telemetry',
          label: '平台传感器 · Sensors',
          tier: 1,
          access: 'read',
          health: 'healthy',
          reason: '硬件传感器 · LibreHardwareMonitor + PawnIO',
          lastSyncedAt: BASELINE_TIME,
          syncSource: 'pull',
          state: {
            provider: 'LibreHardwareMonitor + Signed PawnIO',
            pollIntervalMs: 1100,
            metrics: [
              {
                id: 'cpu-tctl',
                label: '处理器温度 · Tctl/Tdie',
                value: 56.8,
                unit: '°C',
                decimals: 1,
                min: 25,
                max: 95,
                warnThreshold: 88,
                group: 'thermal',
                history: [54, 55, 55.5, 56, 56.2, 57.1, 56.4, 56.8, 57.0, 56.6, 56.9, 56.8]
              },
              {
                id: 'cpu-pkg',
                label: '封装功耗 · CPU',
                value: 94,
                unit: 'W',
                decimals: 0,
                min: 0,
                max: 230,
                group: 'power',
                history: [86, 88, 91, 90, 95, 97, 92, 94, 96, 93, 94, 94]
              },
              {
                id: 'dram-temp',
                label: '内存最高温度 · DDR5',
                value: 41.2,
                unit: '°C',
                decimals: 1,
                min: 20,
                max: 75,
                group: 'thermal',
                history: [40.4, 40.5, 40.6, 40.8, 40.9, 41.0, 41.0, 41.1, 41.1, 41.2, 41.2, 41.2]
              },
              {
                id: 'pump-rpm',
                label: '水泵转速 · AIO',
                value: 2640,
                unit: 'RPM',
                decimals: 0,
                min: 0,
                max: 3400,
                group: 'fan',
                history: [2630, 2635, 2640, 2640, 2645, 2640, 2635, 2640, 2640, 2642, 2638, 2640]
              }
            ]
          }
        },
        {
          id: 'fanCurve',
          label: '机箱风扇与水泵 · Fan / Pump',
          tier: 2,
          access: 'locked',
          health: 'healthy',
          reason: '水泵防停转保护 · 3 s Watchdog',
          lastSyncedAt: BASELINE_TIME,
          syncSource: 'pull',
          state: {
            watchdogActive: true,
            watchdogTimeoutSec: 3,
            safetyGatesPassed: 6,
            safetyGatesTotal: 6,
            channels: [
              {
                id: 'aio-pump',
                name: '水泵防停转 · PUMP_FAN1',
                isPump: true,
                currentRpm: 2640,
                currentDuty: 80,
                hardwareAuto: true,
                points: [
                  { tempC: 30, dutyPercent: 60 },
                  { tempC: 50, dutyPercent: 75 },
                  { tempC: 65, dutyPercent: 85 },
                  { tempC: 80, dutyPercent: 100 }
                ]
              },
              {
                id: 'rad-fans',
                name: 'CPU_FAN1 · 360mm Radiator',
                isPump: false,
                currentRpm: 1040,
                currentDuty: 44,
                hardwareAuto: true,
                points: [
                  { tempC: 35, dutyPercent: 28 },
                  { tempC: 55, dutyPercent: 45 },
                  { tempC: 70, dutyPercent: 72 },
                  { tempC: 85, dutyPercent: 100 }
                ]
              }
            ]
          }
        },
        {
          id: 'rgb',
          label: '灯光桥接 · OpenRGB SDK',
          tier: 2,
          access: 'read',
          health: 'healthy',
          reason: '灯光状态只读 · OpenRGB SDK',
          lastSyncedAt: BASELINE_TIME,
          syncSource: 'pull',
          state: {
            bridgeStatus: 'standby',
            bridgeName: 'OpenRGB SDK Server (127.0.0.1:6742)',
            handleNote: '维护前请退出 OpenRGB，仅断开连接不会释放设备 · TCP',
            zones: [
              { id: 'z-mb', name: 'Mystic Light 0DB0:0076 (761B)', ledCount: 48, colorHex: '#38BDF8', mode: 'Direct Static' },
              { id: 'z-ram', name: '4×48GB DDR5-6000 RGB', ledCount: 32, colorHex: '#38BDF8', mode: 'Direct Static' }
            ]
          }
        }
      ]
    }
  ];
}
