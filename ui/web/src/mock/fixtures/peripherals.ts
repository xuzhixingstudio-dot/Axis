import type { DeviceDescriptor } from '@unihub/shared';

export function fpsBands() {
  return [
    { frequencyHz: 32, label: '32', gainDb: -2.0 },
    { frequencyHz: 64, label: '64', gainDb: -1.5 },
    { frequencyHz: 125, label: '125', gainDb: -0.5 },
    { frequencyHz: 250, label: '250', gainDb: 0.0 },
    { frequencyHz: 500, label: '500', gainDb: 1.0 },
    { frequencyHz: 1000, label: '1K', gainDb: 2.0 },
    { frequencyHz: 2000, label: '2K', gainDb: 3.5 },
    { frequencyHz: 4000, label: '4K', gainDb: 4.0 },
    { frequencyHz: 8000, label: '8K', gainDb: 2.5 },
    { frequencyHz: 16000, label: '16K', gainDb: 1.0 }
  ];
}

export function peripherals(BASELINE_TIME: string): DeviceDescriptor[] {
  return [
    {
      id: 'dev-pointer-01',
      displayName: 'Razer Viper V4 Pro',
      subtitle: '无线接收器 · HyperPolling 2.4 GHz',
      category: 'pointer',
      vendorKey: 'razer',
      vendorLabel: 'Razer',
      shortName: 'Viper V4 Pro',
      tier: 1,
      transportLabel: 'USB HID · 1532:00E6',
      hardwareId: 'USB\\VID_1532&PID_00E6\\MI_03',
      connectionStatus: 'online',
      handleState: 'acquired',
      pullFirstBaselineAt: BASELINE_TIME,
      notes: '接收器保持在线时，鼠标仍可独立休眠 · 100–50,000 DPI',
      capabilities: [
        {
          id: 'battery',
          label: '无线电量 · Battery',
          tier: 1,
          access: 'read',
          health: 'healthy',
          lastSyncedAt: BASELINE_TIME,
          syncSource: 'pull',
          state: {
            percent: 78,
            charging: false,
            wirelessState: 'active',
            estimatedHoursLeft: 62,
            voltageMv: 4042,
            connectionLabel: '鼠标与接收器在线 · 2.4 GHz'
          }
        },
        {
          id: 'dpi',
          label: '灵敏度档位 · DPI',
          tier: 1,
          access: 'write',
          health: 'healthy',
          lastSyncedAt: BASELINE_TIME,
          syncSource: 'pull',
          state: {
            min: 100,
            max: 50000,
            step: 1,
            activeStageIndex: 1,
            independentXY: false,
            stages: [
              { index: 0, value: 800, color: '#38BDF8' },
              { index: 1, value: 1600, color: '#10B981' },
              { index: 2, value: 3200, color: '#F59E0B' },
              { index: 3, value: 6400, color: '#A78BFA' }
            ]
          }
        },
        {
          id: 'pollingRate',
          label: '回报率 · USB Polling',
          tier: 1,
          access: 'write',
          health: 'healthy',
          lastSyncedAt: BASELINE_TIME,
          syncSource: 'pull',
          state: {
            currentHz: 4000,
            supportedHz: [125, 500, 1000, 2000, 4000, 8000],
            wirelessMaxHz: 8000,
            activeConnection: '2.4GHz'
          }
        },
        {
          id: 'mouseSensor',
          label: '传感器校准 · Sensor',
          tier: 1,
          access: 'write',
          health: 'healthy',
          lastSyncedAt: BASELINE_TIME,
          syncSource: 'pull',
          state: {
            lodMm: 1,
            motionSync: true,
            angleSnapping: false,
            asymmetricCutOff: false
          }
        },
        {
          id: 'powerManagement',
          label: '电源与休眠 · Power',
          tier: 1,
          access: 'write',
          health: 'healthy',
          lastSyncedAt: BASELINE_TIME,
          syncSource: 'pull',
          state: {
            idleSleepMinutes: 5,
            minMinutes: 1,
            maxMinutes: 15,
            lowBatteryThreshold: 20,
            lowBatteryPollingDrop: true,
            lowBatteryTargetHz: 1000
          }
        }
      ]
    },
    {
      id: 'dev-headset-01',
      displayName: 'Sony INZONE H9 II',
      subtitle: '无线收发器 · 2.4 GHz / USB HID',
      category: 'audio',
      vendorKey: 'sony',
      vendorLabel: 'Sony',
      shortName: 'H9 II',
      tier: 1,
      transportLabel: 'USB HID · 054C:0FA8',
      hardwareId: 'USB\\VID_054C&PID_0FA8\\MI_05',
      connectionStatus: 'online',
      handleState: 'acquired',
      pullFirstBaselineAt: BASELINE_TIME,
      notes: '耳机控制与音频分开运行，保留官方音频驱动 · USB HID',
      capabilities: [
        {
          id: 'battery',
          label: '耳机电量 · Battery',
          tier: 1,
          access: 'read',
          health: 'healthy',
          lastSyncedAt: BASELINE_TIME,
          syncSource: 'pull',
          state: {
            percent: 64,
            charging: false,
            wirelessState: 'active',
            estimatedHoursLeft: 21,
            voltageMv: 3920,
            connectionLabel: '低延迟连接 · 2.4 GHz'
          }
        },
        {
          id: 'anc',
          label: '降噪控制 · ANC',
          tier: 1,
          access: 'write',
          health: 'healthy',
          lastSyncedAt: BASELINE_TIME,
          syncSource: 'pull',
          state: {
            mode: 'anc',
            ambientLevel: 65,
            micSidetone: 30,
            micMuted: false
          }
        },
        {
          id: 'audioBalance',
          label: '游戏与语音 · Game / Chat',
          tier: 1,
          access: 'write',
          health: 'healthy',
          lastSyncedAt: BASELINE_TIME,
          syncSource: 'pull',
          state: {
            balance: -15,
            gameChannelLabel: 'INZONE H9 II — Game',
            chatChannelLabel: 'INZONE H9 II — Chat'
          }
        },
        {
          id: 'eq',
          label: '十段均衡器 · Parametric EQ',
          tier: 1,
          access: 'write',
          health: 'healthy',
          lastSyncedAt: BASELINE_TIME,
          syncSource: 'pull',
          state: {
            presetName: 'FPS Footsteps Precision',
            presets: ['Flat Reference', 'FPS Footsteps Precision', 'Cinema Warm', 'Vocal Clarity'],
            minDb: -10,
            maxDb: 10,
            bands: fpsBands()
          }
        }
      ]
    },
    {
      id: 'dev-controller-01',
      displayName: 'Sony DualSense Edge',
      subtitle: '手柄控制预览 · HID · USB / Bluetooth',
      category: 'controller',
      vendorKey: 'sony',
      vendorLabel: 'Sony',
      shortName: 'DualSense Edge',
      tier: 1,
      transportLabel: 'USB HID · 054C:0DF2',
      hardwareId: 'USB\\VID_054C&PID_0DF2',
      connectionStatus: 'sleep',
      handleState: 'acquired',
      pullFirstBaselineAt: BASELINE_TIME,
      notes: '可预览扳机阻力、摇杆死区和电量 · USB / Bluetooth',
      capabilities: [
        {
          id: 'battery',
          label: '手柄电量 · Battery',
          tier: 1,
          access: 'read',
          health: 'healthy',
          lastSyncedAt: BASELINE_TIME,
          syncSource: 'pull',
          state: {
            percent: 42,
            charging: true,
            wirelessState: 'wired',
            estimatedHoursLeft: 7,
            voltageMv: 3810,
            connectionLabel: '底座充电 · USB-C'
          }
        },
        {
          id: 'gamepadTuning',
          label: '扳机与摇杆 · Trigger / Stick',
          tier: 1,
          access: 'write',
          health: 'healthy',
          lastSyncedAt: BASELINE_TIME,
          syncSource: 'pull',
          state: {
            leftTriggerMode: 'hair-trigger',
            rightTriggerMode: 'rigid',
            leftDeadzonePercent: 4,
            rightDeadzonePercent: 5,
            rumbleIntensity: 70,
            stickCurve: 'precise'
          }
        }
      ]
    }
  ];
}
