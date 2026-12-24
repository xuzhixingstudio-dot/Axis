import type { ConflictProcess, DeviceDescriptor, SceneRule } from '@unihub/shared';
import { peripherals } from './peripherals';
import { monitors } from './monitors';
import { sensors } from './sensors';
import { sessions } from './sessions';

const BASELINE_TIME = '2026-12-20T07:05:12.000Z';

export function createInitialDevices(): DeviceDescriptor[] {
  const [pointer, headset, controller] = peripherals(BASELINE_TIME);
  return [
    pointer!, headset!, ...monitors(BASELINE_TIME), ...sensors(BASELINE_TIME),
    ...sessions(BASELINE_TIME), controller!
  ];
}

export function createInitialScenes(): SceneRule[] {
  return [
    {
      id: 'scene-fps',
      name: '竞技射击 · FPS',
      triggerType: 'foreground-app',
      triggerLabel: '前台游戏 · cod.exe / cs2.exe / VALORANT.exe',
      active: false,
      userOverridden: false,
      rollbackReady: false,
      actions: [
        '鼠标灵敏度 · 1600 DPI / 4000 Hz',
        '脚步声均衡与游戏音频 · FPS EQ / H9 II Game',
        '开启竞技模式，保留散热保护 · Watchdog',
        '隐藏悬浮电量条 · HUD'
      ]
    },
    {
      id: 'scene-studio',
      name: '监听混音 · Studio',
      triggerType: 'hotkey',
      triggerLabel: '快捷键 · Ctrl+Alt+Shift+M',
      active: false,
      userOverridden: false,
      rollbackReady: false,
      actions: [
        '默认播放 · Genelec 9320A',
        '通信设备 · Neumann MT 48',
        '亮度 65%，对比度 75% · M10S OLED'
      ]
    },
    {
      id: 'scene-cinema',
      name: '客厅影院 · Cinema',
      triggerType: 'device-event',
      triggerLabel: '手柄唤醒且电视就绪 · DualSense / HDMI',
      active: false,
      userOverridden: false,
      rollbackReady: false,
      actions: [
        '电视主屏，15 秒内确认 · LG OLED 4K120 HDR',
        '电视音频 · NVIDIA HDMI',
        '停用桌面显示输出 · M10S'
      ]
    },
    {
      id: 'scene-remote',
      name: '远程串流 · Remote',
      triggerType: 'remote-stream',
      triggerLabel: '检测到串流 · GameViewer',
      active: false,
      userOverridden: false,
      rollbackReady: false,
      actions: [
        '仅启用虚拟屏 · GameViewer',
        '暂停实体屏幕输出 · OLED',
        '保留现有音频路由 · Core Audio'
      ]
    }
  ];
}

export function createInitialConflicts(): ConflictProcess[] {
  return [
    {
      name: 'MSI Center (4 Services · MsIo64.sys · 3× NTIOLib_X64.sys)',
      type: 'driver',
      status: 'running',
      impact: 'high',
      affectedScope: 'MEG X870E GODLIKE Super I/O & RGB',
      recommendation: '主板保持只读，避免多个工具同时调节风扇 · SMBus'
    },
    {
      name: 'INZONEHub.exe',
      type: 'process',
      status: 'running',
      impact: 'medium',
      affectedScope: 'Sony INZONE H9 II (MI_05) & M10S DDC/CI',
      recommendation: '使用官方维护工具前，请先暂停该品牌的接管 · Sony'
    },
    {
      name: 'UlanziDeck.exe',
      type: 'process',
      status: 'running',
      impact: 'low',
      affectedScope: '控制台 · Ulanzi D200H',
      recommendation: '该设备由官方工具管理 · UlanziDeck'
    },
    {
      name: 'MT48Agent.exe',
      type: 'process',
      status: 'running',
      impact: 'low',
      affectedScope: 'Neumann MT 48 (Tier 3 只读)',
      recommendation: '仅通过系统切换音频路由 · Core Audio'
    },
    {
      name: 'GCC / AorusLcdService & ENE_DRAM_RGB_AIO',
      type: 'scheduled-task',
      status: 'installed',
      impact: 'medium',
      affectedScope: 'RTX 5090 D LCD/RGB & DDR5 RGB (Tier 2)',
      recommendation: '显卡保持只读，灯光请使用单一工具管理 · NVML / RGB'
    }
  ];
}
