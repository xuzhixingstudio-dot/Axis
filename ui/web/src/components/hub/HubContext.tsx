import { createContext, useContext } from 'react';
import type { CapabilityId, HubSnapshot, IpcClient, MutationResult } from '@unihub/shared';
import type { ToastNotice } from '../../store/useHubStore';

export type ViewId = 'desk' | 'av' | 'scenes' | 'safety';

export interface HubActions {
  snapshot: HubSnapshot;
  competitive: boolean;
  client: IpcClient;
  mutate: (
    deviceId: string,
    capabilityId: CapabilityId,
    patch: Record<string, unknown>,
    silent?: boolean
  ) => Promise<MutationResult>;
  requestHandleToggle: (deviceId: string) => void;
  simulateReadback: (deviceId: string, capabilityId: CapabilityId, vcpCode?: string) => void;
  focusDevice: (deviceId: string, reveal?: boolean) => void;
  focusedDeviceId: string;
  goTo: (view: ViewId) => void;
  pushToast: (tone: ToastNotice['tone'], text: string) => void;
}

export const HubContext = createContext<HubActions | null>(null);

export function useHub(): HubActions {
  const ctx = useContext(HubContext);
  if (!ctx) throw new Error('HubContext missing');
  return ctx;
}
