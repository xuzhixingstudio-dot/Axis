import type { MutationResult, SceneRule, SnapshotDiffEntry } from '@unihub/shared';
import { planRestore, restoreResult, type Changes, type Ledger } from './mutations';
import { fpsBands } from './fixtures/peripherals';
import { writable, type Setting, type Value } from './settings';
import type { TopologyGuard } from './topology';

const playback = 'dev-session-audio/audioRouting/setDefaultPlaybackId';
const preset = 'dev-session-display/displayTopology/presetId';
const plans: Record<string, Record<string, Value>> = {
  'scene-cinema': {
    [preset]: 'tv-cinema',
    'dev-session-display/displayTopology/hdr:disp-lg-tv': true,
    [playback]: 'ep-nv-hdmi',
    'dev-session-audio/audioRouting/mute:ep-nv-hdmi': false
  },
  'scene-remote': { [preset]: 'remote-stealth' },
  'scene-studio': {
    [playback]: 'ep-genelec',
    'dev-session-audio/audioRouting/setDefaultCommId': 'ep-mt48',
    'dev-display-01/displayDdc/0x10': 65,
    'dev-display-01/displayDdc/0x12': 75
  },
  'scene-fps': {
    [playback]: 'ep-h9-game',
    'dev-session-audio/audioRouting/mute:ep-h9-game': false,
    'dev-pointer-01/dpi/activeStageIndex': 1,
    'dev-pointer-01/dpi/stage:1': 1600,
    'dev-pointer-01/pollingRate/currentHz': 4000,
    'dev-headset-01/eq/presetName': 'FPS Footsteps Precision',
    ...Object.fromEntries(fpsBands().map(b => ['dev-headset-01/eq/gain:' + b.frequencyHz, b.gainDb]))
  }
};

type RuntimeKey = 'competitiveMode' | 'floatingHudVisible';
export class Scenes {
  private ledger: Ledger;
  private guard: TopologyGuard;
  private active?: SceneRule;
  private before: Changes = new Map();
  private diffs = new Map<Setting, SnapshotDiffEntry>();
  private runtimeBefore = new Map<RuntimeKey, boolean>();
  private awaitingDisplay = false;

  constructor(ledger: Ledger, guard: TopologyGuard) {
    this.ledger = ledger;
    this.guard = guard;
  }

  override(changes: Changes, confirmed = false) {
    for (const f of changes.keys()) {
      if (!confirmed && f.cap.id === 'displayTopology') continue;
      if (this.before.delete(f) && this.active) this.active.userOverridden = true;
    }
  }

  overrideRuntime(key: RuntimeKey) {
    if (this.runtimeBefore.delete(key) && this.active) this.active.userOverridden = true;
  }

  confirm() { this.awaitingDisplay = false; }

  revertDisplay() {
    if (this.awaitingDisplay) this.leave();
    else this.guard.revert();
  }

  private leave(): string[] {
    if (!this.active) return [];
    if (this.guard.pending && [...this.before.keys()].some(f => f.cap.id === 'displayTopology')) {
      this.guard.revert();
    }
    const { changes: restore, skipped } = planRestore(this.before);
    this.guard.begin(restore);
    this.ledger.apply(restore, 'scene-push', this.diffs);
    for (const [key, value] of this.runtimeBefore) this.ledger.snapshot.runtime[key] = value;
    this.active.active = this.active.rollbackReady = this.active.userOverridden = false;
    this.active = undefined;
    this.awaitingDisplay = false;
    this.before.clear();
    this.diffs.clear();
    this.runtimeBefore.clear();
    return skipped;
  }

  switchTo(id?: string): MutationResult {
    const { scenes, runtime } = this.ledger.snapshot;
    const next = scenes.find(s => s.id === id);
    if (id !== undefined && !next) return { ok: false, message: '场景不存在 · Scene' };
    if (next?.active) return { ok: true, message: next.name };
    if (!next) {
      const skipped = this.leave();
      return restoreResult('已退出场景', skipped, this.guard.pending);
    }
    const plan = plans[next.id]!;
    const changes: Changes = new Map();
    // Validate the entire target before disturbing the current scene.
    for (const [key, value] of Object.entries(plan)) {
      const f = this.ledger.get(key);
      if (!f) return { ok: false, message: '场景设备未连接 · Offline' };
      if (!writable(f) || !f.valid(value)) {
        return { ok: false, message: `${f.device.shortName} 暂不可写 · ${f.label}` };
      }
      changes.set(f, value);
    }
    const skipped = this.leave();
    this.active = next;
    next.active = next.rollbackReady = true;
    for (const f of changes.keys()) {
      this.before.set(f, f.read());
      const entry = this.ledger.entry(f);
      if (entry) this.diffs.set(f, entry);
      if (f.cap.id === 'displayTopology' && f.read() !== changes.get(f)) this.awaitingDisplay = true;
    }
    if (id === 'scene-fps') {
      this.runtimeBefore.set('competitiveMode', runtime.competitiveMode);
      this.runtimeBefore.set('floatingHudVisible', runtime.floatingHudVisible);
      runtime.competitiveMode = true;
      runtime.floatingHudVisible = false;
    }
    this.guard.begin(changes);
    this.ledger.apply(changes, 'scene-push');
    return skipped.length ? restoreResult(next.name, skipped, this.guard.pending) : { ok: true, message: next.name };
  }
}
