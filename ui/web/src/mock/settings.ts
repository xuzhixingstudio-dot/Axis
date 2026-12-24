import {
  isCapabilityWritable, type AudioRoutingState, type CapabilityDescriptor,
  type DeviceDescriptor, type DisplayDdcState, type DisplayTopologyState,
  type DpiState, type EqState, type PollingRateState, type VcpControl
} from '@unihub/shared';

export type Value = boolean | number | string;
export interface Setting {
  device: DeviceDescriptor;
  cap: CapabilityDescriptor;
  key: string;
  label: string;
  read(): Value;
  write(value: Value): void;
  valid(value: unknown): boolean;
  format(value: Value): string;
  control?: VcpControl;
}

export function writable(s: Setting) {
  return isCapabilityWritable(s.cap, s.device.handleState) &&
    (!s.control || (s.control.access === 'write' && s.control.health === 'healthy'));
}

const numberIn = (min: number, max: number, integer = true) => (v: unknown) =>
  typeof v === 'number' && Number.isFinite(v) && (!integer || Number.isInteger(v)) && min <= v && v <= max;
const percent = numberIn(0, 100);
const bool = (v: unknown) => typeof v === 'boolean';
const unit = (suffix: string) => (v: Value) => String(v) + suffix;
const toggle = (v: Value) => v ? '开启 · On' : '关闭 · Off';
const trigger = { off: '关闭 · Off', rigid: '阻力 · Rigid', pulse: '脉冲 · Pulse', 'hair-trigger': '短行程 · Hair Trigger' };
const eqNames: Record<string, string> = {
  'Flat Reference': '平直参考', 'FPS Footsteps Precision': '脚步定位',
  'Cinema Warm': '影院暖声', 'Vocal Clarity': '清晰人声', Custom: '自定义'
};

// Only these individual values can cross the write boundary. Descriptors, permissions,
// supported options and safety timers always remain owned by the sandbox.
export function settingsFor(device: DeviceDescriptor, cap: CapabilityDescriptor): Setting[] {
  const fields: Setting[] = [];
  function add(key: string, label: string, read: Setting['read'], write: Setting['write'],
    valid: Setting['valid'], format: Setting['format'] = String, control?: VcpControl) {
    fields.push({ device, cap, key, label, read, write, valid, format, control });
  }
  const raw = cap.state as Record<string, Value>;
  function scalar(key: string, label: string, valid: Setting['valid'], format?: Setting['format']) {
    add(key, label, () => raw[key]!, v => { raw[key] = v; }, valid, format);
  }
  function choice(key: string, label: string, options: Record<string, string>) {
    scalar(key, label, v => typeof v === 'string' && Object.hasOwn(options, v), v => options[String(v)]!);
  }
  switch (cap.id) {
    case 'displayDdc':
      for (const c of (cap.state as DisplayDdcState).controls) {
        add(c.code, `${c.name} · VCP ${c.code}`, () => c.value, v => { c.value = Number(v); },
          v => numberIn(c.min, c.max)(v) && (!c.enumOptions || c.enumOptions.some(o => o.value === v)),
          v => c.enumOptions?.find(o => o.value === v)?.label ?? `${v}${c.unit ?? ''}`, c);
      }
      break;
    case 'displayTopology': {
      const state = cap.state as DisplayTopologyState;
      const preset = (v: unknown) => state.presets.find(p => p.id === v);
      add('presetId', '显示布局 · DisplayConfig', () => state.activePresetId, v => {
        const p = preset(v)!;
        state.activePresetId = p.id;
        state.remoteStreamDetected = p.id === 'remote-stealth';
        for (const d of state.displays) {
          d.active = p.activeDisplayIds.includes(d.id);
          d.primary = p.primaryDisplayId === d.id;
        }
      }, v => !!preset(v), v => preset(v)!.name);
      for (const d of state.displays.filter(d => d.hdrSupported)) {
        add('hdr:' + d.id, '高动态范围 · HDR / ' + d.name, () => d.hdrEnabled,
          v => { d.hdrEnabled = Boolean(v); }, bool, toggle);
      }
      break;
    }
    case 'audioRouting': {
      const { endpoints } = cap.state as AudioRoutingState;
      const endpoint = (v: unknown) => endpoints.find(e => e.id === v);
      for (const kind of ['Playback', 'Comm'] as const) {
        const key = `isDefault${kind}` as const;
        add(`setDefault${kind}Id`, kind === 'Comm' ? '默认通信 · Communications' : '默认播放 · Playback',
          () => endpoints.find(e => e[key])!.id,
          v => { for (const e of endpoints) e[key] = e.id === v; }, v => !!endpoint(v), v => endpoint(v)!.name);
      }
      for (const e of endpoints) {
        add('volume:' + e.id, '音量 · ' + e.name, () => e.volumePercent,
          v => { e.volumePercent = Number(v); }, percent, unit('%'));
        add('mute:' + e.id, '静音 · ' + e.name, () => e.muted, v => { e.muted = Boolean(v); }, bool, toggle);
      }
      break;
    }
    case 'dpi': {
      const state = cap.state as DpiState;
      scalar('activeStageIndex', '当前档位 · DPI Stage', numberIn(0, state.stages.length - 1), v => '档位 ' + (Number(v) + 1));
      scalar('independentXY', '独立轴向 · X/Y', bool, toggle);
      for (const s of state.stages) {
        add('stage:' + s.index, `档位 ${s.index + 1} · DPI`, () => s.value, v => { s.value = Number(v); },
          numberIn(state.min, state.max), unit(' DPI'));
      }
      break;
    }
    case 'pollingRate':
      scalar('currentHz', '回报率 · Polling Rate',
        v => (cap.state as PollingRateState).supportedHz.some(hz => hz === v), unit(' Hz'));
      break;
    case 'mouseSensor':
      scalar('lodMm', '抬升距离 · LOD', numberIn(1, 3), unit(' mm'));
      scalar('motionSync', '移动同步 · Motion Sync', bool, toggle);
      scalar('angleSnapping', '直线修正 · Angle Snapping', bool, toggle);
      scalar('asymmetricCutOff', '非对称追踪 · Asymmetric Cut-Off', bool, toggle);
      break;
    case 'powerManagement':
      scalar('idleSleepMinutes', '休眠延时 · Sleep', numberIn(Number(raw.minMinutes), Number(raw.maxMinutes)), unit(' min'));
      scalar('lowBatteryThreshold', '低电量阈值 · Battery', percent, unit('%'));
      scalar('lowBatteryPollingDrop', '低电量降频 · Power Saving', bool, toggle);
      scalar('lowBatteryTargetHz', '低电量回报率 · Polling Rate', numberIn(1, 8000), unit(' Hz'));
      break;
    case 'audioBalance':
      scalar('balance', '游戏与语音 · Game / Chat', numberIn(-100, 100),
        v => Number(v) === 0 ? '均衡 · Balanced' : `${Number(v) < 0 ? '游戏 · Game' : '语音 · Chat'} ${Math.abs(Number(v))}%`);
      break;
    case 'anc':
      choice('mode', '降噪模式 · ANC', { anc: '降噪 · ANC', off: '关闭 · Off', ambient: '环境声 · Ambient' });
      scalar('ambientLevel', '环境声 · Ambient', percent, unit('%'));
      scalar('micSidetone', '麦克风侧音 · Sidetone', percent, unit('%'));
      scalar('micMuted', '麦克风静音 · Mute', bool, toggle);
      break;
    case 'eq': {
      const state = cap.state as EqState;
      scalar('presetName', '均衡器预设 · EQ', v => v === 'Custom' || state.presets.some(p => p === v),
        v => eqNames[String(v)] + ' · ' + v);
      for (const b of state.bands) {
        add('gain:' + b.frequencyHz, `均衡增益 · EQ ${b.frequencyHz} Hz`, () => b.gainDb,
          v => { b.gainDb = Number(v); }, numberIn(state.minDb, state.maxDb, false), unit(' dB'));
      }
      break;
    }
    case 'gamepadTuning':
      choice('leftTriggerMode', '左扳机 · L2', trigger);
      choice('rightTriggerMode', '右扳机 · R2', trigger);
      scalar('leftDeadzonePercent', '左摇杆死区 · L Stick', percent, unit('%'));
      scalar('rightDeadzonePercent', '右摇杆死区 · R Stick', percent, unit('%'));
      scalar('rumbleIntensity', '振动强度 · Rumble', percent, unit('%'));
      choice('stickCurve', '摇杆曲线 · Stick Curve', {
        default: '默认 · Default', quick: '快速 · Quick', precise: '精准 · Precise', steady: '平稳 · Steady'
      });
      break;
  }
  return fields;
}
