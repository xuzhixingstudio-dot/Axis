import {
  isCapabilityDegraded,
  type BatteryState,
  type CapabilityDescriptor,
  type CapabilityId,
  type DeviceCategory,
  type DeviceDescriptor,
  type HubSnapshot
} from '@unihub/shared';

export const CATEGORY_LABEL: Record<DeviceCategory, string> = {
  pointer: '光学指向',
  audio: '声学耳机',
  display: '显示器',
  gpu: '图形处理器',
  system: '主板平台',
  controller: '游戏手柄',
  session: '系统会话'
};

/** Model name without the vendor prefix, driven only by the descriptor's own vendorLabel. */
export function modelName(d: DeviceDescriptor): string {
  const prefix = d.vendorLabel + ' ';
  return d.displayName.startsWith(prefix) ? d.displayName.slice(prefix.length) : d.displayName;
}

/** “光学指向 · Viper V4 Pro”; session devices already carry a Chinese display name. */
export function heroTitle(d: DeviceDescriptor): string {
  return d.category === 'session' ? d.displayName : `${CATEGORY_LABEL[d.category]} · ${modelName(d)}`;
}

/** English engraving segment of a bilingual “中文 · English” string. */
export function engraving(text: string): string {
  const idx = text.lastIndexOf(' · ');
  return (idx >= 0 ? text.slice(idx + 3) : text).toUpperCase();
}

/** Chinese segment of a bilingual “中文 · English” string. */
export function plainLabel(text: string): string {
  const idx = text.indexOf(' · ');
  return idx >= 0 ? text.slice(0, idx) : text;
}

export function capOf<T>(d: DeviceDescriptor | undefined, id: CapabilityId) {
  return d?.capabilities.find((c) => c.id === id) as CapabilityDescriptor<CapabilityId, T> | undefined;
}

export function findCapability<T>(snapshot: HubSnapshot, id: CapabilityId) {
  for (const device of snapshot.devices) {
    const cap = capOf<T>(device, id);
    if (cap) return { device, cap };
  }
  return undefined;
}

export function batteryOf(d: DeviceDescriptor): BatteryState | undefined {
  return capOf<BatteryState>(d, 'battery')?.state;
}

export function isDeviceDegraded(d: DeviceDescriptor): boolean {
  return d.capabilities.some(isCapabilityDegraded);
}

export type DeviceTone = 'degraded' | 'locked' | 'released' | 'online' | 'idle';

export function deviceTone(d: DeviceDescriptor): DeviceTone {
  if (isDeviceDegraded(d)) return 'degraded';
  if (d.handleState === 'maintenance-locked') return 'locked';
  if (d.handleState === 'released') return 'released';
  if (d.connectionStatus === 'online') return 'online';
  return 'idle';
}

export const TONE_DOT: Record<DeviceTone, string> = {
  degraded: 'bg-[var(--red)]',
  locked: 'bg-[var(--amber)]',
  released: 'bg-transparent ring-[1.5px] ring-inset ring-[var(--amber)]',
  online: 'bg-[var(--sage)]',
  idle: 'bg-[var(--ink-4)]'
};

export const HANDLE_LABEL: Record<DeviceDescriptor['handleState'], string> = {
  acquired: '已接管 · ACQUIRED',
  released: '已暂停接管 · RELEASED',
  'maintenance-locked': '固件维护锁 · MAINT LOCK',
  'read-only-observer': '只读观测 · OBSERVER'
};

export const CONNECTION_LABEL: Record<DeviceDescriptor['connectionStatus'], string> = {
  online: '在线',
  sleep: '休眠',
  standby: '待机',
  offline: '离线'
};

export const fmtInt = (v: number) => Math.round(v).toLocaleString('en-US');
