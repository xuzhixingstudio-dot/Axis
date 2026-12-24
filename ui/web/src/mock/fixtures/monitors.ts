import type { DeviceDescriptor } from '@unihub/shared';

export function monitors(BASELINE_TIME: string): DeviceDescriptor[] {
  return [
    {
      id: 'dev-display-01',
      displayName: 'Sony INZONE M10S OLED',
      subtitle: '27" 1440p 480Hz OLED · SNY0838 / SDM27Q102*30 · DisplayPort 1',
      category: 'display',
      vendorKey: 'sony',
      vendorLabel: 'Sony',
      shortName: 'M10S',
      tier: 1,
      transportLabel: 'DXVA2 DDC/CI · MCCS 2.1',
      hardwareId: 'DISPLAY\\SNY0838\\DP1',
      connectionStatus: 'online',
      handleState: 'acquired',
      pullFirstBaselineAt: BASELINE_TIME,
      notes: '每项设置独立校验，读回不一致时该项转为只读 · DDC/CI',
      capabilities: [
        {
          id: 'displayDdc',
          label: '显示参数 · DDC/CI',
          tier: 1,
          access: 'write',
          health: 'healthy',
          lastSyncedAt: BASELINE_TIME,
          syncSource: 'pull',
          state: {
            protocol: 'MCCS 2.1 (SessionAgent DXVA2)',
            capabilitiesFlagsRaw: '0x00000000 · VCP',
            hasDegradedControls: false,
            controls: [
              {
                code: '0x10',
                name: '亮度',
                value: 100,
                min: 0,
                max: 100,
                unit: '%',
                access: 'write',
                health: 'healthy',
                note: '写入后核对 · Readback'
              },
              {
                code: '0x12',
                name: '对比度',
                value: 75,
                min: 0,
                max: 100,
                unit: '%',
                access: 'write',
                health: 'healthy',
                note: '写入后核对 · Readback'
              },
              {
                code: '0x60',
                name: '输入源',
                value: 0x0f,
                min: 0x0f,
                max: 0x12,
                access: 'write',
                health: 'healthy',
                note: 'DP1 / HDMI1 / HDMI2',
                enumOptions: [
                  { value: 0x0f, label: 'DisplayPort 1 (480Hz)' },
                  { value: 0x11, label: 'HDMI 1' },
                  { value: 0x12, label: 'HDMI 2' }
                ]
              },
              {
                code: '0x62',
                name: '扬声器音量',
                value: 50,
                min: 0,
                max: 100,
                unit: '%',
                access: 'write',
                health: 'healthy',
                note: '独立音量控制 · VCP'
              },
              {
                code: '0x14',
                name: '色温预设',
                value: 5,
                min: 1,
                max: 11,
                access: 'read',
                health: 'healthy',
                note: '仅供查看 · Read Only',
                enumOptions: [{ value: 5, label: '6500K sRGB' }]
              },
              {
                code: '0xD6',
                name: '电源模式',
                value: 1,
                min: 1,
                max: 5,
                access: 'read',
                health: 'healthy',
                note: '防止误关屏幕 · Power Guard',
                enumOptions: [{ value: 1, label: '0x01 · On (Active)' }]
              }
            ]
          }
        }
      ]
    }
  ];
}
