import type { ReactNode } from 'react';
import { AnimatePresence, motion } from 'framer-motion';
import { AlertTriangle, ShieldCheck, Wrench } from 'lucide-react';
import { isCapabilityDegraded, type DisplayDdcState, type DisplayTopologyState, type HubSnapshot } from '@unihub/shared';
import { CHASSIS_SPRING } from '../../motion/springs';
import { findCapability, plainLabel } from '../hub/deviceText';
import { RollbackBar } from '../capability/RollbackBar';

/** Every degraded capability (incl. single degraded VCPs) as a human-readable item. */
export function degradedItems(snapshot: HubSnapshot): string[] {
  const out: string[] = [];
  for (const d of snapshot.devices) {
    for (const c of d.capabilities) {
      if (!isCapabilityDegraded(c)) continue;
      if (c.id === 'displayDdc' && c.health !== 'degraded') {
        const codes = (c.state as DisplayDdcState).controls.filter((v) => v.health === 'degraded').map((v) => `VCP ${v.code}`);
        out.push(`${d.shortName} ${codes.join(' / ')}`);
      } else {
        out.push(`${d.shortName} ${plainLabel(c.label)}`);
      }
    }
  }
  return out;
}

interface RibbonProps {
  tone: 'amber' | 'red' | 'sage';
  icon: ReactNode;
  children: ReactNode;
  action?: { label: string; onClick: () => void };
}

const TONES = {
  amber: 'bg-[var(--amber-tint)] text-[#7A4304] border-[rgba(217,119,6,0.22)]',
  red: 'bg-[var(--red-tint)] text-[#8F1D15] border-[rgba(220,38,38,0.22)]',
  sage: 'bg-[var(--sage-tint)] text-[#0F5A40] border-[rgba(21,128,91,0.16)]'
};

function Ribbon({ tone, icon, children, action }: RibbonProps) {
  return (
    <motion.div
      layout="position"
      initial={{ opacity: 0, height: 0 }}
      animate={{ opacity: 1, height: 'auto' }}
      exit={{ opacity: 0, height: 0 }}
      transition={CHASSIS_SPRING}
      className="overflow-hidden"
    >
      <div className={`mb-2 flex items-center justify-between gap-3 rounded-full border px-4 py-2 text-[12.5px] ${TONES[tone]}`}>
        <div className="flex min-w-0 items-center gap-2">
          <span className="shrink-0">{icon}</span>
          <span className="truncate">{children}</span>
        </div>
        {action && (
          <button type="button" onClick={action.onClick} className="shrink-0 rounded-full bg-white/80 px-3 py-0.5 text-[12px] font-medium hover:bg-white cursor-pointer">
            {action.label}
          </button>
        )}
      </div>
    </motion.div>
  );
}

interface AlertStripProps {
  snapshot: HubSnapshot;
  onOpenMaintenance: () => void;
  onOpenSafety: () => void;
  onConfirmTopology: () => void;
  onRevertTopology: () => void;
}

export function AlertStrip({ snapshot, onOpenMaintenance, onOpenSafety, onConfirmTopology, onRevertTopology }: AlertStripProps) {
  const { maintenance, competitiveMode, thermalWatchdogActive } = snapshot.runtime;
  const degraded = degradedItems(snapshot);
  // The single, global DisplayConfig 15 s confirm bar: visible on every tab, so scene / baseline
  // restores that touch topology can be kept or reverted without switching views.
  const topology = findCapability<DisplayTopologyState>(snapshot, 'displayTopology')?.cap.state;
  return (
    <div className="mx-auto w-full max-w-[1400px] px-6 xl:px-10">
      <div className={topology?.pendingRollbackSeconds != null ? 'mb-2' : ''}>
        <RollbackBar seconds={topology?.pendingRollbackSeconds ?? null} onConfirm={onConfirmTopology} onRevert={onRevertTopology} />
      </div>
      <AnimatePresence initial={false}>
        {degraded.length > 0 && (
          <Ribbon key="deg" tone="red" icon={<AlertTriangle className="h-3.5 w-3.5" />} action={{ label: '查看与还原', onClick: onOpenSafety }}>
            {degraded.length} 项能力写后回读失配，已降级锁回只读：{degraded.join('、')}
            <span className="engrave ml-2 opacity-70">READBACK DEGRADED</span>
          </Ribbon>
        )}
        {maintenance.active && (
          <Ribbon key="mnt" tone="amber" icon={<Wrench className="h-3.5 w-3.5" />} action={{ label: '管理维护锁', onClick: onOpenMaintenance }}>
            固件维护锁定中 · {maintenance.targetLabel}，自动重连{maintenance.sceneWritesSuspended ? '与场景写入' : ''}已暂停
            <span className="engrave ml-2 opacity-70">MAINTENANCE HARD-LOCK</span>
          </Ribbon>
        )}
        {competitiveMode && (
          <Ribbon key="cmp" tone="sage" icon={<ShieldCheck className="h-3.5 w-3.5" />}>
            竞技零干扰已开启：非关键动效已收束、采样降至 2500 ms；散热看门狗{thermalWatchdogActive ? '持续锁定运行' : '未运行'}
            <span className="engrave ml-2 opacity-70">THERMAL WATCHDOG LOCKED ON</span>
          </Ribbon>
        )}
      </AnimatePresence>
    </div>
  );
}
