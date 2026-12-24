import { AnimatePresence, motion } from 'framer-motion';
import { CHASSIS_SPRING } from '../../motion/springs';

interface RollbackBarProps {
  seconds: number | null;
  onConfirm: () => void;
  onRevert: () => void;
  compact?: boolean;
}

/** DisplayConfig 15 s safety rollback: amber countdown that drains to auto-revert. */
export function RollbackBar({ seconds, onConfirm, onRevert, compact }: RollbackBarProps) {
  return (
    <AnimatePresence initial={false}>
      {seconds !== null && (
        <motion.div
          key="rollback"
          initial={{ opacity: 0, height: 0 }}
          animate={{ opacity: 1, height: 'auto' }}
          exit={{ opacity: 0, height: 0 }}
          transition={CHASSIS_SPRING}
          className="overflow-hidden"
          role="alert"
        >
          <div className={`flex flex-col gap-2.5 rounded-2xl border border-[rgba(217,119,6,0.25)] bg-[var(--amber-tint)] ${compact ? 'px-3.5 py-3' : 'px-4 py-3.5'}`}>
            <div className="flex items-center justify-between gap-3">
              <div className="min-w-0">
                <div className="text-[13px] font-medium text-[#7A4304]">
                  显示更改待确认，<span className="num font-semibold">{seconds}s</span> 后自动还原
                </div>
                {!compact && <div className="engrave mt-0.5 !text-[10px] text-[#9A5405]">DISPLAYCONFIG · 15S AUTO-ROLLBACK ARMED</div>}
              </div>
              <div className="flex shrink-0 items-center gap-1.5">
                <button type="button" onClick={onRevert} className="h-7 rounded-full border border-[rgba(217,119,6,0.35)] bg-white px-3 text-[12px] font-medium text-[#9A5405] cursor-pointer">立即回退</button>
                <button type="button" onClick={onConfirm} className="h-7 rounded-full bg-[var(--ink)] px-3 text-[12px] font-medium text-[var(--bone)] cursor-pointer">保留更改</button>
              </div>
            </div>
            <div className="h-1 overflow-hidden rounded-full bg-[rgba(217,119,6,0.15)]">
              <motion.div
                className="h-full rounded-full bg-[var(--amber)]"
                initial={false}
                animate={{ width: `${(seconds / 15) * 100}%` }}
                transition={{ duration: 1, ease: 'linear' }}
              />
            </div>
          </div>
        </motion.div>
      )}
    </AnimatePresence>
  );
}
