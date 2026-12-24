import { motion } from 'framer-motion';
import type { DeviceDescriptor } from '@unihub/shared';
import { GLIDE_SPRING } from '../../motion/springs';
import { CATEGORY_LABEL, TONE_DOT, deviceTone } from '../hub/deviceText';

interface DeviceDockProps {
  devices: DeviceDescriptor[];
  focusedId: string;
  onFocus: (id: string) => void;
}

/** Capsule switcher across every device; the dot carries degraded / lock / online state. */
export function DeviceDock({ devices, focusedId, onFocus }: DeviceDockProps) {
  return (
    <div className="soft-scroll -mx-1 overflow-x-auto px-1 pb-1">
      <div className="flex w-max items-center gap-1.5 rounded-full border border-[var(--line)] bg-white/70 p-1 shadow-[var(--shadow-card)] backdrop-blur" role="tablist" aria-label="聚焦设备">
        {devices.map((d) => {
          const active = d.id === focusedId;
          const tone = deviceTone(d);
          return (
            <button
              key={d.id}
              type="button"
              role="tab"
              aria-selected={active}
              title={`${CATEGORY_LABEL[d.category]} · ${d.displayName}`}
              onClick={() => !active && onFocus(d.id)}
              className={`relative z-0 inline-flex h-8 items-center gap-2 whitespace-nowrap rounded-full px-3.5 text-[12.5px] font-medium transition-colors cursor-pointer ${
                active ? 'text-[var(--bone)]' : 'text-[var(--ink-2)] hover:text-[var(--ink)]'
              }`}
            >
              {active && <motion.span layoutId="dock-glider" transition={GLIDE_SPRING} className="absolute inset-0 -z-10 rounded-full bg-[var(--ink)]" />}
              <span className={`h-1.5 w-1.5 rounded-full ${TONE_DOT[tone]} ${tone === 'degraded' ? 'animate-pulse' : ''}`} />
              {d.shortName}
            </button>
          );
        })}
      </div>
    </div>
  );
}
