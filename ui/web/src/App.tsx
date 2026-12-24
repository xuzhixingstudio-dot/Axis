import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { AnimatePresence, MotionConfig, motion } from 'framer-motion';
import { useHubStore } from './store/useHubStore';
import { CHASSIS_SPRING, INSTANT_TRANSITION } from './motion/springs';
import { HubContext, type HubActions, type ViewId } from './components/hub/HubContext';
import { capOf } from './components/hub/deviceText';
import { TopBar } from './components/layout/TopBar';
import { AlertStrip, degradedItems } from './components/layout/AlertStrip';
import { DeskView } from './components/desk/DeskView';
import { AvView } from './components/views/AvView';
import { ScenesView } from './components/views/ScenesView';
import { SafetyDiagnosticsView } from './components/views/SafetyDiagnosticsView';
import { FloatingBatteryHud } from './components/overlays/FloatingBatteryHud';
import { MaintenanceModal } from './components/overlays/MaintenanceModal';
import { HandleCeremony, type CeremonyState } from './components/overlays/HandleCeremony';
import { Toast } from './components/overlays/Toast';

const wait = (ms: number) => new Promise((r) => window.setTimeout(r, ms));

export function App() {
  const store = useHubStore();
  const { snapshot, client } = store;
  const [view, setView] = useState<ViewId>('desk');
  const [focusedId, setFocusedId] = useState<string | null>(null);
  const [ceremony, setCeremony] = useState<CeremonyState | null>(null);
  const scrollRef = useRef<HTMLElement>(null);
  const detailRef = useRef<HTMLElement>(null);
  const reveal = useRef(false);
  const competitive = snapshot?.runtime.competitiveMode ?? false;

  // Default focus: the first device exposing a DPI instrument (capability-driven).
  const focusedDeviceId = focusedId ?? snapshot?.devices.find((d) => capOf(d, 'dpi'))?.id ?? snapshot?.devices[0]?.id ?? '';

  // Every view switch and every device switch returns the stage to the top,
  // unless the switch was an explicit “expand” that reveals the capability detail.
  useEffect(() => {
    const el = scrollRef.current;
    if (!el) return;
    if (reveal.current && view === 'desk') {
      reveal.current = false;
      requestAnimationFrame(() => detailRef.current?.scrollIntoView({ behavior: competitive ? 'auto' : 'smooth', block: 'start' }));
    } else {
      el.scrollTo({ top: 0, behavior: 'auto' });
    }
  }, [view, focusedDeviceId]); // eslint-disable-line react-hooks/exhaustive-deps

  const focusDevice = useCallback((id: string, show = false) => {
    reveal.current = show;
    setFocusedId(id);
    setView('desk');
    if (show && id === focusedDeviceId) {
      reveal.current = false;
      detailRef.current?.scrollIntoView({ behavior: competitive ? 'auto' : 'smooth', block: 'start' });
    }
  }, [focusedDeviceId, competitive]);

  const requestHandleToggle = useCallback(async (deviceId: string) => {
    const device = snapshot?.devices.find((d) => d.id === deviceId);
    if (!device || ceremony) return;
    const mode = device.handleState === 'acquired' ? 'release' : 'acquire';
    setCeremony({ deviceName: device.displayName, mode, phase: 'working' });
    await wait(competitive ? 120 : 900);
    await store.toggleHandle(deviceId);
    setCeremony({ deviceName: device.displayName, mode, phase: 'done' });
    await wait(competitive ? 80 : 620);
    setCeremony(null);
  }, [snapshot, ceremony, competitive, store]);

  const actions = useMemo<HubActions | null>(() => snapshot && ({
    snapshot,
    competitive,
    client,
    mutate: store.mutateCapability,
    requestHandleToggle: (id) => void requestHandleToggle(id),
    simulateReadback: (d, c, v) => void store.simulateReadbackFailure(d, c, v),
    focusDevice,
    focusedDeviceId,
    goTo: setView,
    pushToast: store.pushToast
  }), [snapshot, competitive, client, store.mutateCapability, store.simulateReadbackFailure, store.pushToast, requestHandleToggle, focusDevice, focusedDeviceId]);

  if (!snapshot || !actions) {
    return (
      <div className="flex h-full w-full items-center justify-center bg-[var(--canvas)]">
        <span className="engrave text-[var(--ink-3)]">正在连接命名管道沙盒 · CONNECTING</span>
      </div>
    );
  }

  const { runtime } = snapshot;
  const alertCount = degradedItems(snapshot).length;

  return (
    <HubContext.Provider value={actions}>
      <MotionConfig reducedMotion={competitive ? 'always' : 'user'} transition={competitive ? INSTANT_TRANSITION : undefined}>
        <div className={`flex h-screen w-screen flex-col overflow-hidden bg-[var(--canvas)] ${competitive ? 'competitive' : ''}`}>
          <TopBar
            view={view}
            onView={setView}
            runtime={runtime}
            alertCount={alertCount}
            onToggleCompetitive={() => void store.toggleCompetitiveMode()}
            onOpenMaintenance={() => store.setMaintenanceModalOpen(true)}
            onToggleHud={() => void client.setFloatingHudVisible(!runtime.floatingHudVisible)}
          />
          <AlertStrip snapshot={snapshot} onOpenMaintenance={() => store.setMaintenanceModalOpen(true)} onOpenSafety={() => setView('safety')}
            onConfirmTopology={() => void client.confirmDisplayTopology()}
            onRevertTopology={() => void client.revertDisplayTopology()}
          />
          <main ref={scrollRef} className="stage-scroll flex-1 overflow-y-auto">
            <div className="mx-auto w-full max-w-[1400px] px-6 pb-20 pt-3 xl:px-10">
              <AnimatePresence mode="wait" initial={false}>
                <motion.div key={view} initial={{ opacity: 0, y: 8 }} animate={{ opacity: 1, y: 0 }} exit={{ opacity: 0, y: -4 }} transition={CHASSIS_SPRING}>
                  {view === 'desk' && <DeskView detailRef={detailRef} />}
                  {view === 'av' && <AvView />}
                  {view === 'scenes' && <ScenesView />}
                  {view === 'safety' && <SafetyDiagnosticsView />}
                </motion.div>
              </AnimatePresence>
            </div>
          </main>
        </div>

        <FloatingBatteryHud
          visible={runtime.floatingHudVisible}
          fullscreenGameActive={runtime.simulatedFullscreenGame}
          devices={snapshot.devices}
          onClose={() => void client.setFloatingHudVisible(false)}
          onToggleFullscreenSim={() => void client.setSimulatedFullscreenGame(!runtime.simulatedFullscreenGame)}
        />
        <MaintenanceModal
          open={store.maintenanceModalOpen}
          maintenance={runtime.maintenance}
          vendorScopes={store.vendorScopes}
          devices={snapshot.devices}
          onClose={() => store.setMaintenanceModalOpen(false)}
          onSet={(scope, key, label) => void store.setMaintenanceMode(scope, key, label)}
        />
        <HandleCeremony state={ceremony} />
        <Toast toast={store.toast} />
      </MotionConfig>
    </HubContext.Provider>
  );
}
