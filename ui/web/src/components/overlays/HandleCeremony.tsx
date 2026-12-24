import { AnimatePresence, motion } from 'framer-motion';
import { Check } from 'lucide-react';
import { CEREMONY_SPRING } from '../../motion/springs';

export interface CeremonyState {
  deviceName: string;
  mode: 'release' | 'acquire';
  phase: 'working' | 'done';
}

const COPY = {
  release: { working: '正在关闭句柄', done: '句柄已释放', engrave: 'RELEASING HANDLE', hint: '停止写入，硬件保持当前状态，其他软件可安全接管' },
  acquire: { working: '正在重新接管', done: '已重新接管', engrave: 'PULL-FIRST ACQUIRE', hint: '以硬件当前状态为准拉取基线，不会主动推送旧设置' }
};

/**
 * Viewport-fixed frosted ceremony. It is portalled at the app root (position: fixed, inset-0),
 * so page height can never offset it, and it sits above the content but below the toast lane.
 */
export function HandleCeremony({ state }: { state: CeremonyState | null }) {
  return (
    <AnimatePresence>
      {state && (
        <motion.div
          key="ceremony"
          initial={{ opacity: 0 }}
          animate={{ opacity: 1 }}
          exit={{ opacity: 0 }}
          transition={{ duration: 0.22 }}
          className="fixed inset-0 z-[60] flex items-center justify-center bg-[rgba(244,245,246,0.55)] backdrop-blur-[14px]"
          role="alertdialog"
          aria-live="assertive"
          aria-label={COPY[state.mode][state.phase]}
        >
          <motion.div
            initial={{ opacity: 0, scale: 0.94, y: 10 }}
            animate={{ opacity: 1, scale: 1, y: 0 }}
            exit={{ opacity: 0, scale: 0.97, y: -6 }}
            transition={CEREMONY_SPRING}
            className="hero-island on-dark flex w-[340px] flex-col items-center gap-4 rounded-[28px] px-8 py-8 text-center"
          >
            <div className="relative h-[72px] w-[72px]">
              <svg viewBox="0 0 72 72" className="absolute inset-0">
                <circle cx="36" cy="36" r="30" fill="none" stroke="rgba(255,255,255,0.08)" strokeWidth="3" />
                <motion.circle
                  cx="36" cy="36" r="30" fill="none"
                  stroke={state.mode === 'release' ? 'var(--amber)' : 'var(--sage)'}
                  strokeWidth="3" strokeLinecap="round"
                  transform="rotate(-90 36 36)"
                  initial={{ pathLength: state.mode === 'release' ? 1 : 0 }}
                  animate={{ pathLength: state.phase === 'done' ? (state.mode === 'release' ? 0 : 1) : state.mode === 'release' ? 0.15 : 0.85 }}
                  transition={{ duration: state.phase === 'done' ? 0.25 : 0.85, ease: [0.22, 1, 0.36, 1] }}
                />
              </svg>
              <div className="absolute inset-0 flex items-center justify-center">
                {state.phase === 'done' ? (
                  <motion.span initial={{ scale: 0.6, opacity: 0 }} animate={{ scale: 1, opacity: 1 }} transition={CEREMONY_SPRING}>
                    <Check className="h-6 w-6 text-[var(--bone)]" />
                  </motion.span>
                ) : (
                  <motion.span
                    className="h-3 w-3 rounded-[3px] bg-[var(--bone)]"
                    animate={{ scale: [1, 0.7, 1], opacity: [1, 0.6, 1] }}
                    transition={{ duration: 0.9, repeat: Infinity, ease: 'easeInOut' }}
                  />
                )}
              </div>
            </div>
            <div>
              <div className="text-[18px] font-semibold tracking-[-0.02em] text-[var(--bone)]">{COPY[state.mode][state.phase]}</div>
              <div className="mt-1 text-[13px] text-[var(--titanium)]">{state.deviceName}</div>
            </div>
            <div className="engrave text-[var(--titanium)]">{COPY[state.mode].engrave}</div>
            <p className="text-[12px] leading-relaxed text-[#A3A8B0]">{COPY[state.mode].hint}</p>
          </motion.div>
        </motion.div>
      )}
    </AnimatePresence>
  );
}
