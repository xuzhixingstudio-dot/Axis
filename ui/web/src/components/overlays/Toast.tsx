import { AnimatePresence, motion } from 'framer-motion';
import { AlertTriangle, CheckCircle2, Info, ShieldAlert } from 'lucide-react';
import type { ToastNotice } from '../../store/useHubStore';
import { DETENT_SPRING } from '../../motion/springs';

const ICON = {
  danger: <AlertTriangle className="h-4 w-4 text-[var(--red)]" />,
  amber: <ShieldAlert className="h-4 w-4 text-[var(--amber)]" />,
  success: <CheckCircle2 className="h-4 w-4 text-[var(--sage)]" />,
  info: <Info className="h-4 w-4 text-[var(--ink-3)]" />
};

/** Bottom-centred toast lane; always above ceremonies and modals. */
export function Toast({ toast }: { toast: ToastNotice | null }) {
  return (
    <div className="pointer-events-none fixed inset-x-0 bottom-6 z-[80] flex justify-center px-4" aria-live="polite">
      <AnimatePresence mode="popLayout">
        {toast && (
          <motion.div
            key={toast.id}
            initial={{ opacity: 0, y: 14, scale: 0.97 }}
            animate={{ opacity: 1, y: 0, scale: 1 }}
            exit={{ opacity: 0, y: 8, scale: 0.97 }}
            transition={DETENT_SPRING}
            className={`pointer-events-auto flex max-w-[560px] items-center gap-2.5 rounded-full border bg-white px-4 py-2.5 text-[13px] text-[var(--ink)] shadow-[var(--shadow-float)] ${
              toast.tone === 'danger' ? 'border-[rgba(220,38,38,0.3)]' : toast.tone === 'amber' ? 'border-[rgba(217,119,6,0.3)]' : 'border-[var(--line)]'
            }`}
            role={toast.tone === 'danger' ? 'alert' : 'status'}
          >
            {ICON[toast.tone]}
            <span className="truncate">{toast.text}</span>
          </motion.div>
        )}
      </AnimatePresence>
    </div>
  );
}
