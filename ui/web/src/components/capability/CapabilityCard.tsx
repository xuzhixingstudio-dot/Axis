import type { ReactNode } from 'react';
import { motion } from 'framer-motion';
import { AlertTriangle } from 'lucide-react';
import { formatAccessLabel, isCapabilityDegraded, type CapabilityDescriptor } from '@unihub/shared';
import { CHASSIS_SPRING } from '../../motion/springs';
import { engraving, plainLabel } from '../hub/deviceText';
import { Chip, StatusDot } from '../ui/Primitives';

interface CapabilityCardProps {
  capability: CapabilityDescriptor;
  writable: boolean;
  span?: 1 | 2;
  /** Set when the device handle (not the capability) blocks writes, e.g. released or maintenance-locked. */
  handleLock?: string;
  children: ReactNode;
}

const SYNC_LABEL: Record<CapabilityDescriptor['syncSource'], string> = {
  pull: 'PULL-FIRST',
  'user-push': 'USER PUSH',
  'scene-push': 'SCENE PUSH'
};

export function CapabilityCard({ capability, writable, span = 1, handleLock, children }: CapabilityCardProps) {
  const degraded = isCapabilityDegraded(capability);
  const hardDegraded = capability.health === 'degraded';
  const locked = capability.access === 'locked';
  const heldByHandle = !degraded && capability.access === 'write' && !writable && !!handleLock;
  const accessTone = degraded ? 'red' : locked || heldByHandle ? 'amber' : writable ? 'sage' : 'neutral';
  const dot = degraded ? 'bg-[var(--red)]' : locked ? 'bg-[var(--amber)]' : writable ? 'bg-[var(--sage)]' : 'bg-[var(--ink-4)]';

  return (
    <motion.section
      layout="position"
      initial={{ opacity: 0, y: 10 }}
      animate={{ opacity: 1, y: 0 }}
      transition={CHASSIS_SPRING}
      className={`gallery-card relative flex min-w-0 flex-col gap-4 rounded-[24px] p-5 ${span === 2 ? 'xl:col-span-2' : ''} ${
        degraded ? 'ring-1 ring-[rgba(220,38,38,0.35)]' : ''
      }`}
    >
      <header className="flex items-start justify-between gap-3">
        <div className="min-w-0">
          <div className="flex items-center gap-2">
            <StatusDot className={dot} pulse={degraded} />
            <h3 className="truncate text-[15px] font-semibold tracking-[-0.01em] text-[var(--ink)]">{plainLabel(capability.label)}</h3>
            <span className="engrave text-[var(--ink-3)]">{engraving(capability.label)}</span>
          </div>
          <div className="mt-1 flex items-center gap-2 pl-4 text-[11px] text-[var(--ink-3)]">
            <span className="engrave !text-[10px]">TIER {capability.tier}</span>
            <span className="opacity-40">/</span>
            <span className="engrave !text-[10px]">{SYNC_LABEL[capability.syncSource]}</span>
          </div>
        </div>
        <Chip tone={accessTone}>
          {degraded && <AlertTriangle className="h-3 w-3" />}
          {heldByHandle ? handleLock : formatAccessLabel(capability)}
        </Chip>
      </header>

      {(hardDegraded || capability.reason) && (
        <div
          className={`rounded-2xl px-3.5 py-2.5 text-[12px] leading-relaxed ${
            hardDegraded ? 'bg-[var(--red-tint)] text-[#B42318]' : 'bg-[var(--wash)] text-[var(--ink-2)]'
          }`}
        >
          {hardDegraded ? '写后回读失配，已降级锁回只读：' : ''}
          {capability.reason}
        </div>
      )}

      <div className="flex flex-1 flex-col">{children}</div>
    </motion.section>
  );
}
