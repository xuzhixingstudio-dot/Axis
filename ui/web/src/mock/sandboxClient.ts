import {
  downgradeCapabilityOnReadbackFailure,
  type HandleState,
  type CapabilityId,
  type CapabilityMutationRequest,
  type DisplayDdcState,
  type TelemetryState,
  maintenanceVendors,
  type HubSnapshot,
  type IpcClient,
  type MutationResult
} from '@unihub/shared';
import {
  createInitialConflicts,
  createInitialDevices,
  createInitialScenes
} from './fixtures/devices';
import { tickDeviceTelemetry } from './fixtures/telemetry';

import { clock, Ledger, planRestore, restoreResult, type Changes } from './mutations';
import { Scenes } from './scenes';
import { TopologyGuard } from './topology';

export class MockSandboxIpcClient implements IpcClient {
  private snapshot: HubSnapshot;
  private listeners = new Set<(s: HubSnapshot) => void>();
  private telemetryTimer?: number;
  private intervalMs = 0;
  private preMaintenanceHandleState = new Map<string, HandleState>();
  private ledger: Ledger;
  private guard: TopologyGuard;
  private scenes: Scenes;

  constructor() {
    this.snapshot = {
      runtime: {
        daemonConnected: true,
        daemonPipe: '\\\\.\\pipe\\UniHub.UI.v1 (Mock Sandbox)',
        sessionAgentConnected: true,
        sessionAgentPipe: '\\\\.\\pipe\\UniHub.Agent.v1 (Mock Sandbox)',
        competitiveMode: false,
        thermalWatchdogActive: true,
        antiCheatCompliance: {
          verified: true,
          detectedEngines: ['Tencent AntiCheatExpert (Stopped/Manual)', 'Call of Duty HQ (Ricochet)'],
          kernelDriverPolicy: '签名驱动与官方接口 · PawnIO / NVML / NVAPI'
        },
        floatingHudVisible: false,
        simulatedFullscreenGame: false,
        maintenance: {
          active: false,
          scope: 'none',
          autoReconnectSuspended: false,
          sceneWritesSuspended: false
        }
      },
      devices: createInitialDevices(),
      scenes: createInitialScenes(),
      diffs: [],
      conflicts: createInitialConflicts()
    };

    this.ledger = new Ledger(this.snapshot);
    this.guard = new TopologyGuard(this.ledger, () => this.emit(), () => void this.revertDisplayTopology());
    this.scenes = new Scenes(this.ledger, this.guard);
    this.ledger.apply(this.ledger.resolve({
      deviceId: 'dev-display-01', capabilityId: 'displayDdc',
      patch: { vcpUpdate: { code: '0x10', value: 82 } }
    })!, 'user-push');
    this.scheduleTelemetry();
  }

  private scheduleTelemetry() {
    const interval = this.snapshot.runtime.competitiveMode ? 2500 : 1100;
    for (const d of this.snapshot.devices) {
      const cap = d.capabilities.find(c => c.id === 'telemetry');
      if (cap && d.handleState !== 'maintenance-locked') (cap.state as TelemetryState).pollIntervalMs = interval;
    }
    if (this.intervalMs === interval || typeof window === 'undefined') return;
    this.intervalMs = interval;
    window.clearInterval(this.telemetryTimer);
    this.telemetryTimer = window.setInterval(() => {
      this.snapshot.devices = tickDeviceTelemetry(this.snapshot.devices, this.snapshot.runtime.competitiveMode);
      this.emit();
    }, interval);
  }

  private emit() {
    if (this.guard.pending) {
      this.guard.settle();
      if (!this.guard.pending) this.scenes.confirm();
    }
    this.scheduleTelemetry();
    for (const listener of this.listeners) listener(structuredClone(this.snapshot));
  }

  async getSnapshot() { return structuredClone(this.snapshot); }

  subscribe(listener: (snapshot: HubSnapshot) => void) {
    this.listeners.add(listener);
    return () => { this.listeners.delete(listener); };
  }

  private userWrite(changes: Changes) {
    this.scenes.override(changes);
    this.guard.begin(changes, true);
    this.ledger.apply(changes, 'user-push');
    this.emit();
  }

  async mutateCapability(req: CapabilityMutationRequest): Promise<MutationResult> {
    const changes = this.ledger.resolve(req);
    if (!changes) return { ok: false, message: '请检查设备权限和参数范围 · Write Rejected' };
    this.userWrite(changes);
    return { ok: true, message: '已核对设置 · Mock Readback' };
  }

  async restoreBaselineEntry(diffId: string) {
    return this.restore(diffId);
  }

  async restoreAllBaselines() {
    return this.restore();
  }

  private restore(id?: string): MutationResult {
    const { changes, skipped } = planRestore(this.ledger.initialBaseline, id);
    if (!changes.size && !skipped.length) {
      return { ok: false, message: '没有可还原的基线差异' };
    }
    if (changes.size) this.userWrite(changes);
    return restoreResult(changes.size ? '已应用可还原项' : '未还原', skipped, this.guard.pending);
  }

  async toggleDeviceHandle(deviceId: string): Promise<MutationResult> {
    const device = this.snapshot.devices.find(d => d.id === deviceId);
    if (!device || !['released', 'acquired'].includes(device.handleState)) {
      return { ok: false, message: '当前设备无法切换接管状态 · Handle' };
    }
    if (device.id === 'dev-session-display' && this.guard.pending) this.scenes.revertDisplay();
    const release = device.handleState === 'acquired';
    device.handleState = release ? 'released' : 'acquired';
    this.emit();
    return { ok: true, message: release ? '已释放设备 · Released' : '已重新接管 · Pull-First' };
  }

  async pullResyncDevice(deviceId: string): Promise<MutationResult> {
    const device = this.snapshot.devices.find(d => d.id === deviceId);
    if (!device || device.handleState === 'maintenance-locked' || device.handleState === 'released') {
      return { ok: false, message: '设备已暂停 · Pull Suspended' };
    }
    for (const cap of device.capabilities) {
      cap.lastSyncedAt = new Date().toISOString();
      cap.syncSource = 'pull';
    }
    this.emit();
    return { ok: true, message: '设备状态已同步 · Pull-First' };
  }

  async setCompetitiveMode(enabled: boolean) {
    this.scenes.overrideRuntime('competitiveMode');
    this.snapshot.runtime.competitiveMode = enabled;
    this.snapshot.runtime.thermalWatchdogActive = true;
    this.emit();
  }

  async setMaintenanceMode(scope: 'none' | 'global' | 'vendor', vendorKey?: string) {
    const { devices, runtime } = this.snapshot;
    const vendor = maintenanceVendors(devices).find(v => v.key === vendorKey);
    if (!['global', 'vendor', 'none'].includes(scope) || (scope === 'vendor' && !vendor)) return;
    const global = scope === 'global';
    if (global && this.guard.pending) this.scenes.revertDisplay();
    for (const d of devices) {
      const original = this.preMaintenanceHandleState.get(d.id) ?? d.handleState;
      if (global || (scope === 'vendor' && d.vendorKey === vendorKey)) {
        this.preMaintenanceHandleState.set(d.id, original);
        d.handleState = 'maintenance-locked';
      } else {
        d.handleState = original;
        this.preMaintenanceHandleState.delete(d.id);
      }
    }
    runtime.maintenance = {
      active: scope !== 'none', scope,
      targetVendorKey: scope === 'vendor' ? vendorKey : undefined,
      targetLabel: global ? '全部设备 · Global' : scope === 'vendor' ? vendor?.label : undefined,
      startedAt: scope === 'none' ? undefined : clock(),
      autoReconnectSuspended: scope !== 'none',
      sceneWritesSuspended: global
    };
    this.emit();
  }

  async setFloatingHudVisible(visible: boolean) {
    this.scenes.overrideRuntime('floatingHudVisible');
    this.snapshot.runtime.floatingHudVisible = visible;
    this.emit();
  }

  async setSimulatedFullscreenGame(active: boolean) {
    this.snapshot.runtime.simulatedFullscreenGame = active;
    this.emit();
  }

  async activateScene(sceneId: string) {
    const result = this.scenes.switchTo(sceneId);
    this.emit();
    return result;
  }

  async deactivateScene() {
    const result = this.scenes.switchTo();
    this.emit();
    return result;
  }

  async confirmDisplayTopology() {
    this.scenes.override(this.guard.confirm(), true);
    this.scenes.confirm();
    this.emit();
  }

  async revertDisplayTopology() {
    this.scenes.revertDisplay();
    this.emit();
  }

  async simulateReadbackMismatch(deviceId: string, capabilityId: CapabilityId, vcpCode?: string): Promise<MutationResult> {
    const device = this.snapshot.devices.find(d => d.id === deviceId);
    const cap = device?.capabilities.find(c => c.id === capabilityId);
    if (!device || !cap || cap.access !== 'write' || device.handleState !== 'acquired') {
      return { ok: false, message: '当前不可写 · Read Only' };
    }
    const reason = '回读不一致，已锁为只读 · Readback Mismatch';
    let label = '写入权限 · ' + cap.label;
    if (cap.id === 'displayDdc' && vcpCode !== undefined) {
      const ddc = cap.state as DisplayDdcState;
      const c = ddc.controls.find(item => item.code === vcpCode);
      if (!c || c.access !== 'write') return { ok: false, message: '控制项不可写 · VCP' };
      c.access = 'read';
      c.health = 'degraded';
      c.note = reason;
      ddc.hasDegradedControls = true;
      label = c.name + '写入权限 · VCP ' + c.code;
    } else {
      if (cap.id === 'displayTopology' && this.guard.pending) this.scenes.revertDisplay();
      Object.assign(cap, downgradeCapabilityOnReadbackFailure(cap, reason));
    }
    this.snapshot.diffs.unshift({
      id: ['lock', deviceId, capabilityId, vcpCode].join('/'), deviceId, deviceName: device.displayName,
      capabilityId, fieldLabel: label, baselineValue: '可写 · Verified', currentValue: '只读 · Degraded',
      source: 'readback-degrade', changedAt: clock()
    });
    this.emit();
    return { ok: false, degraded: true, message: reason };
  }

  async exportRedactedDiagnostics(): Promise<string> {
    const payload = {
      exportedAt: new Date().toISOString(),
      redactionPolicy: 'SERIALS_AND_USERNAMES_STRIPPED',
      runtime: this.snapshot.runtime,
      deviceCount: this.snapshot.devices.length,
      devices: this.snapshot.devices.map((d) => ({
        id: d.id,
        displayName: d.displayName,
        tier: d.tier,
        handleState: d.handleState,
        capabilities: d.capabilities.map((c) => ({
          id: c.id,
          access: c.access,
          health: c.health,
          hasDegradedControls: c.id === 'displayDdc' ? (c.state as DisplayDdcState).hasDegradedControls : undefined,
          syncSource: c.syncSource
        }))
      })),
      conflicts: this.snapshot.conflicts,
      baselineDiffCount: this.snapshot.diffs.length
    };
    return JSON.stringify(payload, null, 2);
  }
}

export const sandboxIpcClient: IpcClient = new MockSandboxIpcClient();
