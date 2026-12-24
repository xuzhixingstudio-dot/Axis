import { forwardRef, type Ref } from 'react';
import { AnimatePresence, motion } from 'framer-motion';
import type { DeviceDescriptor } from '@unihub/shared';
import { CHASSIS_SPRING } from '../../motion/springs';
import { useHub } from '../hub/HubContext';
import { CONNECTION_LABEL, HANDLE_LABEL, capOf, heroTitle, isDeviceDegraded } from '../hub/deviceText';
import { CapabilityRenderer, WIDE } from '../capability/CapabilityRenderer';
import { DeviceDock } from '../layout/DeviceDock';
import { Chip } from '../ui/Primitives';
import { AcousticCompanion, HostCompanion } from './CompanionCards';
import { HeroIsland } from './HeroIsland';
import { StudioPanel } from './StudioPanel';

/** Every capability of the focused device, rendered strictly through CapabilityRenderer. */
const DeviceDetail = forwardRef<HTMLElement, { device: DeviceDescriptor }>(function DeviceDetail({ device }, ref) {
  const { pushToast, client } = useHub();
  // Narrow cards pair up two per row; an odd one out spans the row instead of leaving a hole.
  const narrow = device.capabilities.filter((c) => !WIDE.has(c.id));
  const lone = narrow.length % 2 === 1 ? narrow[narrow.length - 1] : undefined;
  const pull = async () => {
    const res = await client.pullResyncDevice(device.id);
    pushToast(res.ok ? 'info' : 'amber', res.message);
  };
  return (
    <section ref={ref} className="scroll-mt-4 flex flex-col gap-4" aria-label="设备全部能力">
      <div className="flex flex-wrap items-end justify-between gap-3 pt-2">
        <div>
          <div className="engrave text-[var(--ink-3)]">CAPABILITIES · {device.capabilities.length}</div>
          <h2 className="mt-1 text-[22px] font-semibold tracking-[-0.025em] text-[var(--ink)]">{heroTitle(device)} 全部能力</h2>
          <p className="mt-1 text-[12.5px] text-[var(--ink-3)]">{device.subtitle}</p>
        </div>
        <div className="flex flex-wrap items-center gap-2">
          {isDeviceDegraded(device) && <Chip tone="red">存在降级能力</Chip>}
          <Chip tone={device.connectionStatus === 'online' ? 'sage' : 'neutral'}>{CONNECTION_LABEL[device.connectionStatus]} · {device.connectionStatus.toUpperCase()}</Chip>
          <Chip>{HANDLE_LABEL[device.handleState]}</Chip>
          <span className="hidden md:block"><Chip>{device.transportLabel}</Chip></span>
          <button type="button" onClick={() => void pull()} className="h-7 rounded-full border border-[var(--line-strong)] bg-white px-3 text-[12px] font-medium text-[var(--ink)] hover:border-[rgba(17,18,20,0.24)] cursor-pointer">
            重新拉取 · PULL
          </button>
        </div>
      </div>
      <AnimatePresence mode="wait" initial={false}>
        <motion.div
          key={device.id}
          initial={{ opacity: 0, y: 8 }}
          animate={{ opacity: 1, y: 0 }}
          exit={{ opacity: 0 }}
          transition={CHASSIS_SPRING}
          className="grid grid-flow-row-dense grid-cols-1 gap-4 xl:grid-cols-2"
        >
          {device.capabilities.map((cap) => <CapabilityRenderer key={cap.id} device={device} capability={cap} span={cap === lone ? 2 : undefined} />)}
        </motion.div>
      </AnimatePresence>
    </section>
  );
});

interface DeskViewProps {
  detailRef: Ref<HTMLElement>;
}

export function DeskView({ detailRef }: DeskViewProps) {
  const { snapshot, focusedDeviceId, focusDevice } = useHub();
  const devices = snapshot.devices;
  const focused = devices.find((d) => d.id === focusedDeviceId) ?? devices[0]!;
  const acoustic = devices.find((d) => capOf(d, 'eq'));

  return (
    <div className="flex flex-col gap-6">
      <DeviceDock devices={devices} focusedId={focused.id} onFocus={(id) => focusDevice(id)} />
      <div className="grid grid-cols-1 gap-6 lg:grid-cols-[minmax(0,58fr)_minmax(0,42fr)]">
        <div className="flex min-w-0 flex-col gap-6">
          <HeroIsland device={focused} />
          <div className="grid grid-cols-1 gap-6 md:grid-cols-2">
            {acoustic && <AcousticCompanion device={acoustic} />}
            <HostCompanion devices={devices} />
          </div>
        </div>
        <StudioPanel />
      </div>
      <DeviceDetail ref={detailRef} device={focused} />
    </div>
  );
}
