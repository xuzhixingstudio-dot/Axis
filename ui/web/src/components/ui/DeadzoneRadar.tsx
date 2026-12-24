import { motion } from 'framer-motion';
import { DETENT_SPRING } from '../../motion/springs';
import type { Tone } from './Primitives';

interface DeadzoneRadarProps {
  percent: number;
  label: string;
  tone?: Tone;
  size?: number;
}

/** Stick radar: concentric 25 % rings, crosshair, and the dead-zone disc at exact radius. */
export function DeadzoneRadar({ percent, label, tone = 'light', size = 168 }: DeadzoneRadarProps) {
  const dark = tone === 'dark';
  const R = size / 2 - 6;
  const c = size / 2;
  const ring = dark ? 'rgba(247,248,250,0.1)' : 'rgba(17,19,21,0.08)';
  const axis = dark ? 'rgba(247,248,250,0.16)' : 'rgba(17,19,21,0.12)';
  return (
    <figure className="flex flex-col items-center gap-2">
      <svg width={size} height={size} viewBox={`0 0 ${size} ${size}`} role="img" aria-label={`${label} 死区 ${percent}%`}>
        <circle cx={c} cy={c} r={R} fill={dark ? 'rgba(255,255,255,0.03)' : 'var(--wash)'} stroke={ring} />
        {[0.25, 0.5, 0.75].map((k) => <circle key={k} cx={c} cy={c} r={R * k} fill="none" stroke={ring} strokeDasharray="2 4" />)}
        <line x1={c - R} x2={c + R} y1={c} y2={c} stroke={axis} />
        <line x1={c} x2={c} y1={c - R} y2={c + R} stroke={axis} />
        <motion.circle
          cx={c}
          cy={c}
          initial={false}
          animate={{ r: Math.max(2, (R * percent) / 100) }}
          transition={DETENT_SPRING}
          fill="var(--sage)"
          fillOpacity={0.22}
          stroke="var(--sage-deep)"
          strokeWidth={1.5}
        />
        <circle cx={c} cy={c} r={2.5} fill={dark ? 'var(--bone)' : 'var(--ink)'} />
      </svg>
      <figcaption className={`flex items-baseline gap-2 text-[12px] ${dark ? 'text-[var(--titanium)]' : 'text-[var(--ink-3)]'}`}>
        {label}
        <span className={`num text-[15px] font-semibold ${dark ? 'text-[var(--bone)]' : 'text-[var(--ink)]'}`}>{percent}%</span>
      </figcaption>
    </figure>
  );
}
