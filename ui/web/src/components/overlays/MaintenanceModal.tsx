import { useEffect, useRef, useState } from 'react';
import { AnimatePresence, motion } from 'framer-motion';
import { Lock, Wrench, X } from 'lucide-react';
import type { DeviceDescriptor, MaintenanceState } from '@unihub/shared';
import { CEREMONY_SPRING } from '../../motion/springs';
import { Chip } from '../ui/Primitives';

interface VendorScope { key: string; label: string }

interface MaintenanceModalProps {
  open: boolean;
  maintenance: MaintenanceState;
  vendorScopes: VendorScope[];
  devices: DeviceDescriptor[];
  onClose: () => void;
  onSet: (scope: 'none' | 'global' | 'vendor', vendorKey?: string, label?: string) => void;
}

const GLOBAL = '__global__';

/** Firmware maintenance hard-lock. Content is frozen while the exit animation plays. */
export function MaintenanceModal({ open, maintenance, vendorScopes, devices, onClose, onSet }: MaintenanceModalProps) {
  // The store applies the lock before it closes the dialog, so latch the content
  // at the moment of the decision: the exit animation then shows what the user saw.
  const [latched, setLatched] = useState(false);
  const frozen = useRef({ maintenance, vendorScopes, devices });
  if (open && !latched) frozen.current = { maintenance, vendorScopes, devices };
  const view = frozen.current;
  const [pick, setPick] = useState<string>(GLOBAL);

  useEffect(() => {
    if (!open) {
      setLatched(false);
      return;
    }
    setPick(maintenance.scope === 'vendor' && maintenance.targetVendorKey ? maintenance.targetVendorKey : view.vendorScopes[0]?.key ?? GLOBAL);
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && onClose();
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [open]); // eslint-disable-line react-hooks/exhaustive-deps

  const count = (key: string) => view.devices.filter((d) => d.category !== 'session' && (key === GLOBAL || d.vendorKey === key)).length;
  const active = view.maintenance.active;
  const options = [...view.vendorScopes.map((v) => ({ key: v.key, label: v.label, sub: `仅锁定 ${v.label} 的 ${count(v.key)} 台设备` })), { key: GLOBAL, label: '全局', sub: `锁定全部 ${count(GLOBAL)} 台硬件并暂停场景写入` }];
  const chosen = options.find((o) => o.key === pick);
  const decide = (...args: Parameters<typeof onSet>) => {
    setLatched(true);
    onSet(...args);
  };

  return (
    <AnimatePresence>
      {open && (
        <motion.div key="mnt" initial={{ opacity: 0 }} animate={{ opacity: 1 }} exit={{ opacity: 0 }} transition={{ duration: 0.2 }} className="fixed inset-0 z-[70] flex items-center justify-center bg-[rgba(17,19,21,0.28)] p-4 backdrop-blur-[10px]" onMouseDown={(e) => e.target === e.currentTarget && onClose()}>
          <motion.div role="dialog" aria-modal="true" aria-labelledby="mnt-title" initial={{ opacity: 0, y: 16, scale: 0.97 }} animate={{ opacity: 1, y: 0, scale: 1 }} exit={{ opacity: 0, y: 10, scale: 0.98 }} transition={CEREMONY_SPRING} className="gallery-card flex w-full max-w-[520px] flex-col gap-5 rounded-[28px] p-7 shadow-[var(--shadow-float)]">
            <header className="flex items-start justify-between gap-3">
              <div className="flex items-center gap-3">
                <span className="inline-flex h-10 w-10 items-center justify-center rounded-full bg-[var(--amber-tint)]"><Wrench className="h-4.5 w-4.5 text-[var(--amber)]" /></span>
                <div>
                  <h2 id="mnt-title" className="text-[18px] font-semibold tracking-[-0.02em] text-[var(--ink)]">固件维护模式</h2>
                  <div className="engrave mt-0.5 text-[var(--ink-3)]">FIRMWARE MAINTENANCE · HARD-LOCK</div>
                </div>
              </div>
              <button type="button" onClick={onClose} aria-label="关闭" className="inline-flex h-8 w-8 items-center justify-center rounded-full text-[var(--ink-3)] hover:bg-[var(--wash)] hover:text-[var(--ink)] cursor-pointer"><X className="h-4 w-4" /></button>
            </header>

            {active ? (
              <div className="flex flex-col gap-3 rounded-2xl border border-[rgba(217,119,6,0.25)] bg-[var(--amber-tint)] p-4">
                <div className="flex items-center gap-2 text-[14px] font-medium text-[#7A4304]"><Lock className="h-4 w-4" />维护锁定中 · {view.maintenance.targetLabel}</div>
                <p className="text-[12.5px] leading-relaxed text-[#8A4B05]">目标设备句柄已硬锁，禁止自动重连{view.maintenance.sceneWritesSuspended ? '与场景写入' : ''}。官方工具完成升级后再结束维护，设备将以 Pull-First 重新读取当前状态。</p>
                {view.maintenance.startedAt && <span className="num text-[11.5px] text-[#9A5405]">开始于 {view.maintenance.startedAt}</span>}
              </div>
            ) : (
              <>
                <p className="text-[13px] leading-relaxed text-[var(--ink-2)]">使用厂商官方工具升级固件前，先锁定对应设备：执一 会释放句柄、停止自动重连，不会发送任何固件相关指令。</p>
                <div className="flex flex-col gap-2" role="radiogroup" aria-label="维护范围">
                  {options.map((o) => (
                    <button key={o.key} type="button" role="radio" aria-checked={pick === o.key} onClick={() => setPick(o.key)} className={`flex items-center justify-between gap-3 rounded-2xl border px-4 py-3 text-left transition-colors cursor-pointer ${pick === o.key ? 'border-[var(--ink)] bg-[var(--wash)]/60' : 'border-[var(--line)] bg-white hover:border-[var(--line-strong)]'}`}>
                      <div>
                        <div className="text-[14px] font-medium text-[var(--ink)]">{o.label}</div>
                        <div className="mt-0.5 text-[12px] text-[var(--ink-3)]">{o.sub}</div>
                      </div>
                      <span className={`h-4 w-4 shrink-0 rounded-full border-2 ${pick === o.key ? 'border-[5px] border-[var(--ink)]' : 'border-[var(--ink-4)]'}`} />
                    </button>
                  ))}
                </div>
                <Chip tone="sage" className="self-start">散热看门狗与硬件安全护栏不受影响 · WATCHDOG STAYS ON</Chip>
              </>
            )}

            <footer className="flex items-center justify-end gap-2">
              <button type="button" onClick={onClose} className="h-10 rounded-full border border-[var(--line-strong)] bg-white px-5 text-[13.5px] font-medium text-[var(--ink)] cursor-pointer">取消</button>
              {active ? (
                <button type="button" onClick={() => decide('none')} className="h-10 rounded-full bg-[var(--ink)] px-5 text-[13.5px] font-medium text-[var(--bone)] cursor-pointer">结束维护并恢复接管</button>
              ) : (
                <button type="button" disabled={!chosen} onClick={() => chosen && (chosen.key === GLOBAL ? decide('global') : decide('vendor', chosen.key, chosen.label))} className="h-10 rounded-full bg-[var(--amber)] px-5 text-[13.5px] font-medium text-white disabled:opacity-40 cursor-pointer">
                  锁定{chosen ? ` · ${chosen.label}` : ''}
                </button>
              )}
            </footer>
          </motion.div>
        </motion.div>
      )}
    </AnimatePresence>
  );
}
