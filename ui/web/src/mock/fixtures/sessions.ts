import type { DeviceDescriptor } from '@unihub/shared';

export function sessions(BASELINE_TIME: string): DeviceDescriptor[] {
  return [
    {
      id: 'dev-session-audio',
      displayName: '音频路由 · Windows',
      subtitle: '播放与通信设备 · Core Audio / MMDevice',
      category: 'session',
      vendorKey: 'windows-session',
      vendorLabel: 'Windows',
      shortName: '系统音频',
      tier: 1,
      transportLabel: 'SessionAgent · Named Pipe',
      hardwareId: 'SESSION\\MMDEVICE\\COREAUDIO',
      connectionStatus: 'online',
      handleState: 'acquired',
      pullFirstBaselineAt: BASELINE_TIME,
      notes: '通过系统选择播放和通信设备，保留音箱原有设置 · Core Audio',
      capabilities: [
        {
          id: 'audioRouting',
          label: '默认音频设备 · Core Audio',
          tier: 1,
          access: 'write',
          health: 'healthy',
          lastSyncedAt: BASELINE_TIME,
          syncSource: 'pull',
          state: {
            policyConfigGateEnabled: true,
            endpoints: [
              {
                id: 'ep-genelec',
                name: 'Genelec 9320A SAM Reference',
                category: 'studio-monitor',
                isDefaultPlayback: true,
                isDefaultComm: false,
                volumePercent: 68,
                muted: false,
                sampleRateLabel: '32-bit / 96 kHz',
                readOnlyGuard: '音箱保护 · Private HID Locked'
              },
              {
                id: 'ep-mt48',
                name: 'Neumann MT 48 Audio Interface',
                category: 'interface',
                isDefaultPlayback: false,
                isDefaultComm: true,
                volumePercent: 80,
                muted: false,
                sampleRateLabel: '32-bit / 96 kHz',
                readOnlyGuard: '设备只读 · Read Only'
              },
              {
                id: 'ep-h9-game',
                name: 'INZONE H9 II — Game',
                category: 'headset-game',
                isDefaultPlayback: false,
                isDefaultComm: false,
                volumePercent: 74,
                muted: false,
                sampleRateLabel: '24-bit / 48 kHz'
              },
              {
                id: 'ep-h9-chat',
                name: 'INZONE H9 II — Chat',
                category: 'headset-chat',
                isDefaultPlayback: false,
                isDefaultComm: false,
                volumePercent: 70,
                muted: false,
                sampleRateLabel: '16-bit / 48 kHz'
              },
              {
                id: 'ep-nv-hdmi',
                name: 'NVIDIA High Definition Audio (LG OLED TV)',
                category: 'hdmi',
                isDefaultPlayback: false,
                isDefaultComm: false,
                volumePercent: 55,
                muted: true,
                sampleRateLabel: '24-bit / 48 kHz'
              }
            ]
          }
        }
      ]
    },
    {
      id: 'dev-session-display',
      displayName: '显示布局 · HDR',
      subtitle: '15 秒自动回退 · Windows DisplayConfig',
      category: 'session',
      vendorKey: 'windows-session',
      vendorLabel: 'Windows',
      shortName: '显示拓扑',
      tier: 1,
      transportLabel: 'SessionAgent · DisplayConfig',
      hardwareId: 'SESSION\\WIN32\\DISPLAYCONFIG',
      connectionStatus: 'online',
      handleState: 'acquired',
      pullFirstBaselineAt: BASELINE_TIME,
      notes: '更改显示布局或 HDR 后，请在 15 秒内确认 · DisplayConfig',
      capabilities: [
        {
          id: 'displayTopology',
          label: '显示布局与动态范围 · HDR',
          tier: 1,
          access: 'write',
          health: 'healthy',
          lastSyncedAt: BASELINE_TIME,
          syncSource: 'pull',
          state: {
            activePresetId: 'desk-primary',
            pendingRollbackSeconds: null,
            previousPresetId: null,
            remoteStreamDetected: false,
            presets: [
              {
                id: 'desk-primary',
                name: '桌面单屏 · M10S 480 Hz',
                description: '仅使用桌面屏幕 · OLED 480 Hz',
                activeDisplayIds: ['disp-m10s'],
                primaryDisplayId: 'disp-m10s'
              },
              {
                id: 'dual-oled',
                name: '双屏扩展 · Dual OLED',
                description: '电视向右扩展 · M10S + LG OLED',
                activeDisplayIds: ['disp-m10s', 'disp-lg-tv'],
                primaryDisplayId: 'disp-m10s'
              },
              {
                id: 'tv-cinema',
                name: '客厅影院 · LG OLED',
                description: '电视主屏，停用桌面输出 · 4K 120 Hz',
                activeDisplayIds: ['disp-lg-tv'],
                primaryDisplayId: 'disp-lg-tv'
              },
              {
                id: 'remote-stealth',
                name: '远程串流 · GameViewer',
                description: '仅启用虚拟显示器 · GameViewer',
                activeDisplayIds: ['disp-gv'],
                primaryDisplayId: 'disp-gv'
              }
            ],
            displays: [
              {
                id: 'disp-m10s',
                name: 'INZONE M10S OLED',
                connector: 'DP 1.4 DSC',
                resolution: '2560×1440',
                refreshHz: 480,
                x: 0,
                y: 0,
                width: 2560,
                height: 1440,
                primary: true,
                active: true,
                hdrEnabled: false,
                hdrSupported: true
              },
              {
                id: 'disp-lg-tv',
                name: 'LG OLED TV (GSM83CD)',
                connector: 'HDMI 2.1',
                resolution: '3840×2160',
                refreshHz: 120,
                x: 2560,
                y: -260,
                width: 3840,
                height: 2160,
                primary: false,
                active: false,
                hdrEnabled: true,
                hdrSupported: true
              },
              {
                id: 'disp-gv',
                name: 'GameViewer Virtual Display',
                connector: 'Virtual Context',
                resolution: '2560×1440',
                refreshHz: 120,
                x: -2560,
                y: 0,
                width: 2560,
                height: 1440,
                primary: false,
                active: false,
                hdrEnabled: false,
                hdrSupported: false,
                isVirtual: true
              }
            ]
          }
        }
      ]
    }
  ];
}
