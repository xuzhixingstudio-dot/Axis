import type { CapabilityId } from './capabilities';
import type { HubSnapshot } from './device';

export interface CapabilityMutationRequest {
  deviceId: string;
  capabilityId: CapabilityId;
  patch: Record<string, unknown> & {
    vcpUpdate?: { code: string; value: number };
    hdrUpdate?: { id: string; enabled: boolean };
  };
}

export interface MutationResult {
  ok: boolean;
  degraded?: boolean;
  message: string;
}

export interface IpcClient {
  getSnapshot(): Promise<HubSnapshot>;
  subscribe(listener: (snapshot: HubSnapshot) => void): () => void;
  mutateCapability(req: CapabilityMutationRequest): Promise<MutationResult>;
  toggleDeviceHandle(deviceId: string): Promise<MutationResult>;
  pullResyncDevice(deviceId: string): Promise<MutationResult>;
  setCompetitiveMode(enabled: boolean): Promise<void>;
  setMaintenanceMode(scope: 'none' | 'global' | 'vendor', vendorKey?: string, label?: string): Promise<void>;
  setFloatingHudVisible(visible: boolean): Promise<void>;
  setSimulatedFullscreenGame(active: boolean): Promise<void>;
  activateScene(sceneId: string): Promise<MutationResult>;
  deactivateScene(): Promise<MutationResult>;
  confirmDisplayTopology(): Promise<void>;
  revertDisplayTopology(): Promise<void>;
  restoreBaselineEntry(diffId: string): Promise<MutationResult>;
  restoreAllBaselines(): Promise<MutationResult>;
  simulateReadbackMismatch(deviceId: string, capabilityId: CapabilityId, vcpCode?: string): Promise<MutationResult>;
  exportRedactedDiagnostics(): Promise<string>;
}
