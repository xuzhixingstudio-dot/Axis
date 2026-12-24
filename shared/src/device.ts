import type { CapabilityDescriptor } from './capabilities';

export type DeviceCategory =
  | 'pointer'
  | 'audio'
  | 'display'
  | 'gpu'
  | 'system'
  | 'controller'
  | 'session';

export type HandleState = 'acquired' | 'released' | 'maintenance-locked' | 'read-only-observer';

export interface DeviceDescriptor {
  id: string;
  displayName: string;
  subtitle: string;
  category: DeviceCategory;
  vendorKey: string;
  vendorLabel: string;
  shortName: string;
  tier: 1 | 2 | 3;
  transportLabel: string;
  hardwareId: string;
  connectionStatus: 'online' | 'sleep' | 'standby' | 'offline';
  handleState: HandleState;
  pullFirstBaselineAt: string;
  notes?: string;
  capabilities: CapabilityDescriptor[];
}

export interface MaintenanceState {
  active: boolean;
  scope: 'none' | 'global' | 'vendor';
  targetVendorKey?: string;
  targetLabel?: string;
  startedAt?: string;
  autoReconnectSuspended: boolean;
  sceneWritesSuspended: boolean;
}

export interface SceneRule {
  id: string;
  name: string;
  triggerType: 'foreground-app' | 'device-event' | 'remote-stream' | 'schedule' | 'hotkey';
  triggerLabel: string;
  active: boolean;
  userOverridden: boolean;
  rollbackReady: boolean;
  actions: string[];
}

export interface SnapshotDiffEntry {
  id: string;
  deviceId: string;
  deviceName: string;
  capabilityId: string;
  fieldLabel: string;
  baselineValue: string;
  currentValue: string;
  source: 'user-push' | 'scene-push' | 'readback-degrade';
  changedAt: string;
}

export interface ConflictProcess {
  name: string;
  type: 'service' | 'driver' | 'process' | 'scheduled-task';
  status: 'running' | 'stopped' | 'installed';
  impact: 'high' | 'medium' | 'low';
  affectedScope: string;
  recommendation: string;
}

export interface RuntimeStatus {
  daemonConnected: boolean;
  daemonPipe: string;
  sessionAgentConnected: boolean;
  sessionAgentPipe: string;
  competitiveMode: boolean;
  thermalWatchdogActive: boolean;
  antiCheatCompliance: {
    verified: boolean;
    detectedEngines: string[];
    kernelDriverPolicy: string;
  };
  floatingHudVisible: boolean;
  simulatedFullscreenGame: boolean;
  maintenance: MaintenanceState;
}

export interface HubSnapshot {
  runtime: RuntimeStatus;
  devices: DeviceDescriptor[];
  scenes: SceneRule[];
  diffs: SnapshotDiffEntry[];
  conflicts: ConflictProcess[];
}
