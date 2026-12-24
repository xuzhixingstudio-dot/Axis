import { useRef } from 'react';
import { AnimatePresence, motion, useMotionValue } from 'framer-motion';
import { EyeOff, Gamepad2, GripVertical, X, Zap } from 'lucide-react';
import type { BatteryState, DeviceDescriptor } from '@unihub/shared';
import { CEREMONY_SPRING } from '../../motion/springs';
import { batteryOf } from '../hub/deviceText';

interface FloatingBatteryHudProps {
  visible: boolean;
  fullscreenGameActive: boolean;
  devices: DeviceDescriptor[];
  onClose: () => void;
  onToggleFullscreenSim: () => void;
}

const KEY = 'unihub.hud.offset';
function loadOffset(): { x: number; y: number } {
  try {
    const raw = window.localStorage.getItem(KEY);
    const v = raw ? (JSON.parse(raw) as { x: number; y: number }) : null;
    return v && Number.isFinite(v.x) && Number.isFinite(v.y) ? v : { x: 0, y: 0 };
  } catch {
    return { x: 0, y: 0 };
  }
}

/**
 * Non-injected desktop battery bar. Offsets live in motion values owned by this
 * always-mounted wrapper, so hiding for a fullscreen game and coming back restores
 * the exact dragged spot; drag is bounded by the viewport.
 */
export function FloatingBatteryHud({ visible, fullscreenGameActive, devices, onClose, onToggleFullscreenSim }: FloatingBatteryHudProps) {
  const bounds = useRef<HTMLDivElement>(null);
  const initial = useRef(loadOffset());
  const x = useMotionValue(initial.current.x);
  const y = useMotionValue(initial.current.y);
  const items = devices
    .map((d) => ({ d, b: batteryOf(d) }))
    .filter((i): i is { d: DeviceDescriptor; b: BatteryState } => !!i.b);

  const save = () => {
    try { window.localStorage.setItem(KEY, JSON.stringify({ x: x.get(), y: y.get() })); } catch { /* per-viewer convenience only */ }
  };

  return (
    <>
      <div ref={bounds} className="pointer-events-none fixed inset-3 z-[55]" aria-hidden />
      <AnimatePresence>
        {visible && !fullscreenGameActive && (
          <motion.div
            key="hud"
            drag
            dragConstraints={bounds}
            dragElastic={0.04}
            dragMomentum={false}
            onDragEnd={save}
            style={{ x, y }}
            initial={{ opacity: 0, scale: 0.95 }}
            animate={{ opacity: 1, scale: 1 }}
            exit={{ opacity: 0, scale: 0.95 }}
            transition={CEREMONY_SPRING}
            className="fixed bottom-24 right-8 z-[56] flex cursor-grab items-center gap-2 rounded-full border border-white/[0.08] bg-[rgba(17,19,21,0.92)] py-1.5 pl-2 pr-1.5 text-[var(--bone)] shadow-[0_18px_40px_-16px_rgba(17,19,21,0.7)] backdrop-blur-xl active:cursor-grabbing on-dark"
            role="status"
            aria-label="悬浮电量条"
          >
            <GripVertical className="h-4 w-4 shrink-0 text-[var(--titanium)]" />
            {items.map(({ d, b }) => (
              <div key={d.id} className="flex items-center gap-2 rounded-full bg-white/[0.05] px-3 py-1.5">
                <span className="whitespace-nowrap text-[12px] text-[#C9CDD3]">{d.shortName}</span>
                <span className="relative h-[6px] w-10 overflow-hidden rounded-full bg-white/[0.1]">
                  <span className="absolute inset-y-0 left-0 rounded-full" style={{ width: `${b.percent}%`, background: b.percent <= 20 ? 'var(--red)' : b.percent <= 40 ? 'var(--amber)' : 'var(--sage)' }} />
                </span>
                <span className="num w-9 text-right text-[12.5px] font-semibold">{b.percent}%</span>
                {b.charging && <Zap className="h-3 w-3 text-[var(--sage)]" />}
              </div>
            ))}
            <button type="button" onPointerDown={(e) => e.stopPropagation()} onClick={onToggleFullscreenSim} title="模拟进入全屏游戏，验证自动隐藏" className="inline-flex h-8 items-center gap-1.5 rounded-full px-2.5 text-[11.5px] text-[var(--titanium)] hover:bg-white/[0.06] hover:text-[var(--bone)] cursor-pointer">
              <Gamepad2 className="h-3.5 w-3.5" />全屏
            </button>
            <button type="button" onPointerDown={(e) => e.stopPropagation()} onClick={onClose} aria-label="关闭悬浮电量条" className="inline-flex h-8 w-8 items-center justify-center rounded-full text-[var(--titanium)] hover:bg-white/[0.06] hover:text-[var(--bone)] cursor-pointer">
              <X className="h-3.5 w-3.5" />
            </button>
          </motion.div>
        )}
      </AnimatePresence>
      <AnimatePresence>
        {visible && fullscreenGameActive && (
          <motion.div key="hidden" initial={{ opacity: 0, y: 10 }} animate={{ opacity: 1, y: 0 }} exit={{ opacity: 0, y: 10 }} transition={CEREMONY_SPRING} className="fixed bottom-24 right-8 z-[56] flex items-center gap-3 rounded-full border border-[var(--line)] bg-white py-2 pl-4 pr-2 shadow-[var(--shadow-float)]">
            <EyeOff className="h-4 w-4 text-[var(--ink-3)]" />
            <span className="text-[12.5px] text-[var(--ink)]">检测到全屏游戏，电量条已自动隐藏<span className="engrave ml-2 text-[var(--ink-3)]">ZERO INJECTION</span></span>
            <button type="button" onClick={onToggleFullscreenSim} className="h-8 rounded-full bg-[var(--ink)] px-3.5 text-[12px] font-medium text-[var(--bone)] cursor-pointer">退出模拟</button>
          </motion.div>
        )}
      </AnimatePresence>
    </>
  );
}
