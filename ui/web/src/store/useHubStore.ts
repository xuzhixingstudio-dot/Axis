import { useCallback, useEffect, useState } from 'react';
import { maintenanceVendors, type CapabilityId, type HubSnapshot } from '@unihub/shared';
import { sandboxIpcClient } from '../mock/sandboxClient';

export interface ToastNotice {
  id: number;
  tone: 'info' | 'success' | 'amber' | 'danger';
  text: string;
}

export function useHubStore() {
  const [snapshot, setSnapshot] = useState<HubSnapshot | null>(null);
  const [maintenanceModalOpen, setMaintenanceModalOpen] = useState(false);
  const [toast, setToast] = useState<ToastNotice | null>(null);

  const pushToast = useCallback((tone: ToastNotice['tone'], text: string) => {
    const id = Date.now();
    setToast({ id, tone, text });
    window.setTimeout(() => {
      setToast((prev) => (prev?.id === id ? null : prev));
    }, 3400);
  }, []);

  useEffect(() => {
    let mounted = true;
    void sandboxIpcClient.getSnapshot().then((initial) => {
      if (mounted) setSnapshot(initial);
    });
    const unsub = sandboxIpcClient.subscribe((next) => {
      if (mounted) setSnapshot(next);
    });
    return () => {
      mounted = false;
      unsub();
    };
  }, []);

  const mutateCapability = useCallback(
    async (deviceId: string, capabilityId: CapabilityId, patch: Record<string, unknown>, silent = false) => {
      const res = await sandboxIpcClient.mutateCapability({ deviceId, capabilityId, patch });
      if (!res.ok) {
        pushToast(res.degraded ? 'danger' : 'amber', res.message);
      } else if (!silent) {
        pushToast('success', res.message);
      }
      return res;
    },
    [pushToast]
  );

  const toggleHandle = useCallback(
    async (deviceId: string) => {
      const res = await sandboxIpcClient.toggleDeviceHandle(deviceId);
      pushToast(res.ok ? 'amber' : 'danger', res.message);
    },
    [pushToast]
  );

  const pullResync = useCallback(
    async (deviceId: string) => {
      const res = await sandboxIpcClient.pullResyncDevice(deviceId);
      pushToast(res.ok ? 'info' : 'amber', res.message);
    },
    [pushToast]
  );

  const toggleCompetitiveMode = useCallback(async () => {
    if (!snapshot) return;
    const next = !snapshot.runtime.competitiveMode;
    await sandboxIpcClient.setCompetitiveMode(next);
    pushToast(
      next ? 'info' : 'success',
      next
        ? '竞技模式已开启，散热保护持续运行 · 2500 ms'
        : '已恢复常规采样 · 1100 ms'
    );
  }, [snapshot, pushToast]);

  const setMaintenanceMode = useCallback(
    async (scope: 'none' | 'global' | 'vendor', vendorKey?: string, label?: string) => {
      await sandboxIpcClient.setMaintenanceMode(scope, vendorKey, label);
      setMaintenanceModalOpen(false);
      pushToast(
        scope === 'none' ? 'success' : 'amber',
        scope === 'none'
          ? '维护已结束，设备恢复原接管状态 · Handle'
          : `已暂停目标设备接管 · ${label ?? vendorKey ?? "Global"}`
      );
    },
    [pushToast]
  );

  const simulateReadbackFailure = useCallback(
    async (deviceId: string, capabilityId: CapabilityId, vcpCode?: string) => {
      const res = await sandboxIpcClient.simulateReadbackMismatch(deviceId, capabilityId, vcpCode);
      pushToast('danger', res.message);
    },
    [pushToast]
  );

  return {
    snapshot,
    vendorScopes: maintenanceVendors(snapshot?.devices ?? []),
    maintenanceModalOpen,
    setMaintenanceModalOpen,
    toast,
    pushToast,
    mutateCapability,
    toggleHandle,
    pullResync,
    toggleCompetitiveMode,
    setMaintenanceMode,
    simulateReadbackFailure,
    client: sandboxIpcClient
  };
}
