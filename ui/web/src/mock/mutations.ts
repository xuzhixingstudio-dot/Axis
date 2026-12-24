import type {
  AudioRoutingState, CapabilityDescriptor, CapabilityMutationRequest, DisplayDdcState,
  DisplayTopologyState, DpiState, EqState, HubSnapshot, MutationResult, SnapshotDiffEntry
} from '@unihub/shared';
import { settingsFor, writable, type Setting, type Value } from './settings';

type Row = Record<string, unknown>;
const record = (v: unknown): v is Row => !!v && typeof v === 'object' && !Array.isArray(v);
export type Changes = Map<Setting, Value>;
export type Source = 'user-push' | 'scene-push';

// Legacy UI sends whole arrays. Compare against the server's identities and values,
// never copy the caller's objects. Reject partial, duplicate or unknown identities.
function unpack(cap: CapabilityDescriptor, patch: Row): Row | null {
  const out: Row = Object.create(null);
  for (const [key, value] of Object.entries(patch)) {
    if (key === 'vcpUpdate' && cap.id === 'displayDdc') {
      if (!record(value) || typeof value.code !== 'string' || Object.keys(patch).length !== 1) return null;
      return { [value.code]: value.value };
    }
    if (key === 'hdrUpdate' && cap.id === 'displayTopology') {
      if (!record(value) || typeof value.id !== 'string' || Object.keys(patch).length !== 1) return null;
      return { ['hdr:' + value.id]: value.enabled };
    }
    if (!Array.isArray(value)) {
      if (cap.id === 'displayDdc' || key.includes(':')) return null;
      out[key] = value;
      continue;
    }
    const rows = value.filter(record);
    if (rows.length !== value.length) return null;
    const find = (name: string, id: Value) => rows.find(r => r[name] === id);
    switch (cap.id + '/' + key) {
      case 'displayDdc/controls': {
        const { controls } = cap.state as DisplayDdcState;
        if (rows.length !== controls.length) return null;
        for (const c of controls) {
          const r = find('code', c.code);
          if (!r) return null;
          if (r.value !== c.value) out[c.code] = r.value;
        }
        break;
      }
      case 'displayTopology/displays': {
        const { displays } = cap.state as DisplayTopologyState;
        if (rows.length !== displays.length) return null;
        for (const d of displays) {
          const r = find('id', d.id);
          if (!r || r.primary !== d.primary || r.active !== d.active) return null;
          if (r.hdrEnabled !== d.hdrEnabled) out['hdr:' + d.id] = r.hdrEnabled;
        }
        break;
      }
      case 'audioRouting/endpoints': {
        const { endpoints } = cap.state as AudioRoutingState;
        if (rows.length !== endpoints.length) return null;
        for (const e of endpoints) {
          const r = find('id', e.id);
          if (!r || r.isDefaultPlayback !== e.isDefaultPlayback || r.isDefaultComm !== e.isDefaultComm) return null;
          if (r.volumePercent !== e.volumePercent) out['volume:' + e.id] = r.volumePercent;
          if (r.muted !== e.muted) out['mute:' + e.id] = r.muted;
        }
        break;
      }
      case 'dpi/stages': {
        const { stages } = cap.state as DpiState;
        if (rows.length !== stages.length) return null;
        for (const s of stages) {
          const r = find('index', s.index);
          if (!r) return null;
          if (r.value !== s.value) out['stage:' + s.index] = r.value;
        }
        break;
      }
      case 'eq/bands': {
        const { bands } = cap.state as EqState;
        if (rows.length !== bands.length) return null;
        for (const b of bands) {
          const r = find('frequencyHz', b.frequencyHz);
          if (!r) return null;
          if (r.gainDb !== b.gainDb) out['gain:' + b.frequencyHz] = r.gainDb;
        }
        break;
      }
      default: return null;
    }
  }
  return out;
}

export const clock = () => new Date().toTimeString().slice(0, 8);
export const idOf = (f: Setting) => [f.device.id, f.cap.id, f.key].join('/');

export function planRestore(targets: Changes, id?: string) {
  const changes: Changes = new Map();
  const skipped: string[] = [];
  for (const [f, value] of targets) {
    if ((id !== undefined && id !== idOf(f)) || f.read() === value) continue;
    if (writable(f)) {
      changes.set(f, value);
      continue;
    }
    const reason = f.device.handleState === 'maintenance-locked' ? '维护锁'
      : f.device.handleState === 'released' ? '设备已释放'
      : f.cap.health === 'degraded' || f.control?.health === 'degraded' ? '降级只读锁' : '当前不可写';
    skipped.push(`${f.device.shortName} ${f.label}（${reason}）`);
  }
  return { changes, skipped };
}

export function restoreResult(action: string, skipped: string[], pending: boolean): MutationResult {
  const parts = [action];
  if (pending) parts.push('显示拓扑待确认（15s 内未确认将回滚）');
  if (skipped.length) parts.push('已跳过 ' + skipped.join('、'));
  return { ok: !skipped.length, message: parts.join(' · ') };
}

export class Ledger {
  private fields = new Map<string, Setting>();
  readonly initialBaseline = new Map<Setting, Value>();
  readonly snapshot: HubSnapshot;

  constructor(snapshot: HubSnapshot) {
    this.snapshot = snapshot;
    for (const device of snapshot.devices) {
      for (const cap of device.capabilities) {
        for (const field of settingsFor(device, cap)) {
          this.fields.set(idOf(field), field);
          this.initialBaseline.set(field, field.read());
        }
      }
    }
  }

  get(id: string) { return this.fields.get(id); }

  resolve(req: CapabilityMutationRequest): Changes | null {
    const { deviceId, capabilityId, patch } = req;
    const device = this.snapshot.devices.find(d => d.id === deviceId);
    const cap = device?.capabilities.find(c => c.id === capabilityId);
    if (!cap || !record(patch)) return null;
    const values = unpack(cap, patch);
    if (!values || !Object.keys(values).length) return null;
    const changes: Changes = new Map();
    for (const [key, value] of Object.entries(values)) {
      const f = this.fields.get([deviceId, capabilityId, key].join('/'));
      if (!f || !writable(f) || !f.valid(value)) return null;
      changes.set(f, value as Value);
    }
    return changes;
  }

  entry(f: Setting) {
    return this.snapshot.diffs.find(d => d.id === idOf(f));
  }

  update(f: Setting, source: Source, saved?: SnapshotDiffEntry) {
    const base = this.initialBaseline.get(f)!;
    const current = f.read();
    const id = idOf(f);
    this.snapshot.diffs = this.snapshot.diffs.filter(d => d.id !== id);
    if (current === base) return;
    this.snapshot.diffs.unshift(saved ?? {
      id, deviceId: f.device.id, deviceName: f.device.displayName, capabilityId: f.cap.id,
      fieldLabel: f.label, baselineValue: f.format(base), currentValue: f.format(current),
      changedAt: clock(), source
    });
  }

  apply(changes: Changes, source: Source, previous?: Map<Setting, SnapshotDiffEntry>) {
    for (const [f, value] of changes) {
      if (value === f.read()) continue;
      f.write(value);
      const saved = previous?.get(f);
      f.cap.syncSource = saved?.source === 'user-push' ? 'user-push' : source;
      f.cap.lastSyncedAt = new Date().toISOString();
      this.update(f, source, saved);
    }
  }
}
