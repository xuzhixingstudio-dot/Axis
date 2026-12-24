import type { DisplayTopologyState, SnapshotDiffEntry } from '@unihub/shared';
import type { Changes, Ledger } from './mutations';

export class TopologyGuard {
  private confirmedTopologySnapshot?: DisplayTopologyState;
  private confirmedDiffs: SnapshotDiffEntry[] = [];
  private manualBefore: Changes = new Map();
  private timer?: number;
  private deadline = 0;
  private readonly state: DisplayTopologyState;
  private readonly ledger: Ledger;
  private readonly emit: () => void;
  private readonly timeout: () => void;

  constructor(ledger: Ledger, emit: () => void, timeout: () => void) {
    this.ledger = ledger;
    this.emit = emit;
    this.timeout = timeout;
    this.state = ledger.snapshot.devices.flatMap(d => d.capabilities)
      .find(c => c.id === 'displayTopology')!.state as DisplayTopologyState;
  }

  get pending() { return !!this.confirmedTopologySnapshot; }

  begin(changes: Changes, manual = false) {
    if (manual) {
      for (const [f, value] of changes) {
        if (f.cap.id === 'displayTopology' && f.read() !== value && !this.manualBefore.has(f)) {
          this.manualBefore.set(f, f.read());
        }
      }
    }
    if (![...changes].some(([f, v]) => f.cap.id === 'displayTopology' && f.read() !== v)) return;
    if (!this.pending) {
      this.confirmedTopologySnapshot = structuredClone(this.state);
      this.confirmedDiffs = this.ledger.snapshot.diffs.filter(d => d.capabilityId === 'displayTopology');
    }
    this.state.previousPresetId = this.confirmedTopologySnapshot!.activePresetId;
    this.state.pendingRollbackSeconds = 15;
    this.deadline = Date.now() + 15000;
    if (typeof window !== 'undefined') {
      window.clearInterval(this.timer);
      this.timer = window.setInterval(() => this.tick(), 1000);
    }
  }

  // A preset change or a baseline restore can itself return to the confirmed layout.
  settle() {
    const saved = this.confirmedTopologySnapshot;
    if (!saved || this.state.activePresetId !== saved.activePresetId) return;
    if (this.state.displays.every((d, i) => {
      const old = saved.displays[i]!;
      return d.active === old.active && d.primary === old.primary && d.hdrEnabled === old.hdrEnabled;
    })) this.revert();
  }

  private tick() {
    const seconds = Math.ceil((this.deadline - Date.now()) / 1000);
    if (seconds <= 0) return this.timeout();
    this.state.pendingRollbackSeconds = seconds;
    this.emit();
  }

  confirm() {
    const overrides = new Map([...this.manualBefore].filter(([f, original]) => f.read() !== original));
    this.manualBefore.clear();
    if (typeof window !== 'undefined') window.clearInterval(this.timer);
    this.timer = undefined;
    this.confirmedTopologySnapshot = undefined;
    this.confirmedDiffs = [];
    this.state.pendingRollbackSeconds = this.state.previousPresetId = null;
    return overrides;
  }

  revert() {
    const saved = this.confirmedTopologySnapshot;
    if (!saved) return;
    this.state.activePresetId = saved.activePresetId;
    this.state.remoteStreamDetected = saved.remoteStreamDetected;
    for (const d of this.state.displays) {
      const original = saved.displays.find(item => item.id === d.id)!;
      d.active = original.active;
      d.primary = original.primary;
      d.hdrEnabled = original.hdrEnabled;
    }
    const snapshot = this.ledger.snapshot;
    snapshot.diffs = [...this.confirmedDiffs, ...snapshot.diffs.filter(d => d.capabilityId !== 'displayTopology')];
    this.confirm();
  }
}
