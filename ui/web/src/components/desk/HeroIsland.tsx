import { AnimatePresence, motion } from 'framer-motion';
import { AlertTriangle, Lock } from 'lucide-react';
import type { DeviceDescriptor, PollingRateState } from '@unihub/shared';
import { CHASSIS_SPRING } from '../../motion/springs';
import { useHub } from '../hub/HubContext';
import { HANDLE_LABEL, batteryOf, capOf, heroTitle, isDeviceDegraded, plainLabel } from '../hub/deviceText';
import { BatteryPill, Chip } from '../ui/Primitives';
import { DeviceSilhouette } from '../ui/Silhouettes';
import { pickHeroBody } from './HeroBodies';

function HeaderMeta({ device }: { device: DeviceDescriptor }) {
  const poll = capOf<PollingRateState>(device, 'pollingRate')?.state;
  const parts = [device.transportLabel.split(' · ')[0], poll ? `${poll.currentHz} Hz` : null, 'PULL-FIRST'].filter(Boolean);
  return <span className="mono hidden truncate text-[11px] tracking-[0.04em] text-[var(--titanium)] xl:inline">{parts.join(' · ')}</span>;
}

/** Charcoal command island: one focused device, its hero instrument and its handle ceremony. */
export function HeroIsland({ device }: { device: DeviceDescriptor }) {
  const { requestHandleToggle } = useHub();
  const battery = batteryOf(device);
  const Body = pickHeroBody(device);
  const degraded = isDeviceDegraded(device);
  const canToggle = device.handleState === 'acquired' || device.handleState === 'released';
  const released = device.handleState === 'released';
  const locked = device.handleState === 'maintenance-locked';

  return (
    <section className="hero-island on-dark relative overflow-hidden rounded-[28px]" aria-label="主控岛">
      <AnimatePresence mode="wait" initial={false}>
        <motion.div
          key={device.id}
          initial={{ opacity: 0, y: 10, filter: 'blur(4px)' }}
          animate={{ opacity: 1, y: 0, filter: 'blur(0px)' }}
          exit={{ opacity: 0, y: -8, filter: 'blur(4px)' }}
          transition={CHASSIS_SPRING}
        >
          <header className="flex h-[68px] items-center justify-between gap-3 border-b border-[var(--island-line)] px-6">
            <div className="flex min-w-0 items-baseline gap-3">
              <h2 className="truncate text-[16px] font-semibold tracking-[-0.01em] text-[var(--bone)]">{heroTitle(device)}</h2>
              <HeaderMeta device={device} />
            </div>
            <div className="flex shrink-0 items-center gap-2">
              {degraded && <Chip tone="red" className="!bg-[rgba(220,38,38,0.16)] !text-[#FCA5A5] !border-[rgba(220,38,38,0.35)]"><AlertTriangle className="h-3 w-3" />降级只读</Chip>}
              {canToggle ? (
                <button
                  type="button"
                  onClick={() => requestHandleToggle(device.id)}
                  className={`inline-flex h-8 items-center gap-1.5 whitespace-nowrap rounded-full border px-3.5 text-[12.5px] transition-colors cursor-pointer ${
                    released ? 'border-[rgba(217,119,6,0.55)] bg-[rgba(217,119,6,0.14)] text-[#FBBF6A]' : 'border-white/[0.14] text-[#C9CDD3] hover:border-white/30 hover:text-[var(--bone)]'
                  }`}
                >
                  {released ? '重新接管' : '暂停接管'}
                  <span className="mono text-[10.5px] tracking-[0.06em] opacity-80">· {released ? 'ACQUIRE' : 'RELEASE'}</span>
                </button>
              ) : (
                <Chip tone="dark" className={locked ? '!text-[#FBBF6A] !border-[rgba(217,119,6,0.45)]' : ''}>
                  {locked && <Lock className="h-3 w-3" />}
                  {HANDLE_LABEL[device.handleState].split(' · ')[1]}
                </Chip>
              )}
              {battery && <BatteryPill percent={battery.percent} charging={battery.charging} tone="dark" />}
            </div>
          </header>

          <div className="grid min-h-[318px] grid-cols-[minmax(0,0.55fr)_minmax(0,1.45fr)] xl:grid-cols-[minmax(0,0.72fr)_minmax(0,1.28fr)] items-center gap-6 px-6 py-6 xl:gap-10 xl:px-8">
            <div className="flex h-full items-center justify-center">
              <DeviceSilhouette category={device.category} className="h-auto max-h-[250px] w-full max-w-[220px] drop-shadow-[0_30px_40px_rgba(0,0,0,0.5)]" />
            </div>
            <div className="relative min-w-0">
              {Body ? <Body device={device} /> : (
                <p className="text-[13px] text-[var(--titanium)]">{device.notes ?? device.subtitle}</p>
              )}
              {(released || locked) && (
                <div className="mt-4 rounded-2xl border border-[rgba(217,119,6,0.35)] bg-[rgba(217,119,6,0.1)] px-4 py-2.5 text-[12.5px] text-[#FBD38D]">
                  {released ? '已暂停接管：句柄已释放，硬件保持当前状态，控件锁定' : '固件维护锁：句柄已硬锁，自动重连与写入暂停'}
                  <span className="engrave ml-2 opacity-70">{released ? 'HANDLE RELEASED' : 'MAINT LOCK'}</span>
                </div>
              )}
              {device.handleState === 'read-only-observer' && (
                <div className="mt-4 text-[12px] text-[var(--titanium)]">{plainLabel(device.notes ?? '')}<span className="engrave ml-2">READ-ONLY T{device.tier}</span></div>
              )}
            </div>
          </div>
        </motion.div>
      </AnimatePresence>
    </section>
  );
}
