import { useEffect, useMemo, useRef, useState, type KeyboardEvent, type PointerEvent } from 'react';
import { motion, useMotionValue, useSpring } from 'framer-motion';
import { useElementWidth } from './useElementWidth';
import { fmtInt } from '../hub/deviceText';
import type { Tone } from './Primitives';

interface PrecisionRulerProps {
  value: number;
  min: number;
  max: number;
  /** Data units per minor tick. */
  tickUnit?: number;
  /** Minor ticks per labelled major tick. */
  majorEvery?: number;
  /** Pixels per minor tick. */
  tickGap?: number;
  /** Snap granularity while dragging / clicking. */
  dragSnap?: number;
  onCommit: (v: number) => void;
  onDraft?: (v: number | null) => void;
  disabled?: boolean;
  tone?: Tone;
  ariaLabel: string;
  unit: string;
}

const clamp = (v: number, lo: number, hi: number) => Math.min(hi, Math.max(lo, v));

/**
 * Tape-measure ruler. The value sits exactly under the fixed sage needle:
 * tick i is drawn at (tᵢ − min) · px, and the tape translates by W/2 − (v − min) · px,
 * so needle ≡ value to sub-pixel precision for every value, not just tick values.
 */
export function PrecisionRuler({
  value, min, max, tickUnit = 100, majorEvery = 8, tickGap = 9, dragSnap = 50,
  onCommit, onDraft, disabled, tone = 'dark', ariaLabel, unit
}: PrecisionRulerProps) {
  const [ref, W] = useElementWidth<HTMLDivElement>(360);
  const px = tickGap / tickUnit;
  const [draft, setDraftState] = useState<number | null>(null);
  const draftRef = useRef<number | null>(null);
  const setDraft = (v: number | null) => { draftRef.current = v; setDraftState(v); };
  const drag = useRef<{ x: number; v: number; moved: boolean } | null>(null);
  const shown = draft ?? value;
  const spring = useSpring(value, { stiffness: 320, damping: 36, mass: 0.7 });
  const x = useMotionValue(0);

  useEffect(() => {
    const place = (v: number) => x.set(W / 2 - (v - min) * px);
    place(spring.get());
    return spring.on('change', place);
  }, [W, px, min, spring, x]);

  useEffect(() => { if (draft === null) spring.set(value); }, [value, draft, spring]);
  useEffect(() => { onDraft?.(draft); }, [draft]); // eslint-disable-line react-hooks/exhaustive-deps

  const ticks = useMemo(() => {
    const out: { x: number; t: number; major: boolean; mid: boolean }[] = [];
    const first = Math.ceil(min / tickUnit) * tickUnit;
    for (let t = first; t <= max; t += tickUnit) {
      const k = Math.round(t / tickUnit);
      out.push({ x: (t - min) * px, t, major: k % majorEvery === 0, mid: k % (majorEvery / 2) === 0 });
    }
    return out;
  }, [min, max, tickUnit, majorEvery, px]);

  const snapTo = (v: number) => clamp(Math.round(v / dragSnap) * dragSnap, min, max);
  const commit = (v: number) => { if (v !== value) onCommit(v); };

  const onPointerDown = (e: PointerEvent<HTMLDivElement>) => {
    if (disabled) return;
    e.currentTarget.setPointerCapture(e.pointerId);
    drag.current = { x: e.clientX, v: shown, moved: false };
  };
  const onPointerMove = (e: PointerEvent<HTMLDivElement>) => {
    const d = drag.current;
    if (!d) return;
    const dx = e.clientX - d.x;
    if (Math.abs(dx) > 3) d.moved = true;
    if (!d.moved) return;
    const next = snapTo(d.v - dx / px);
    setDraft(next);
    spring.jump(next);
  };
  const onPointerUp = (e: PointerEvent<HTMLDivElement>) => {
    const d = drag.current;
    drag.current = null;
    if (!d) return;
    if (d.moved) {
      if (draftRef.current !== null) commit(draftRef.current);
    } else {
      const r = e.currentTarget.getBoundingClientRect();
      commit(snapTo(value + (e.clientX - r.left - W / 2) / px));
    }
    setDraft(null);
  };
  const onKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    if (disabled) return;
    const big = tickUnit * majorEvery;
    const map: Record<string, number> = {
      ArrowRight: value + dragSnap, ArrowUp: value + dragSnap, ArrowLeft: value - dragSnap,
      ArrowDown: value - dragSnap, PageUp: value + big, PageDown: value - big, Home: min, End: max
    };
    const next = map[e.key];
    if (next === undefined) return;
    e.preventDefault();
    commit(clamp(next, min, max));
  };

  const dark = tone === 'dark';
  const tickColor = dark ? 'rgba(247,248,250,' : 'rgba(17,19,21,';
  const width = (max - min) * px;

  return (
    <div
      ref={ref}
      role="slider"
      tabIndex={disabled ? -1 : 0}
      aria-label={ariaLabel}
      aria-valuemin={min}
      aria-valuemax={max}
      aria-valuenow={shown}
      aria-valuetext={`${fmtInt(shown)} ${unit}`}
      aria-disabled={disabled}
      onPointerDown={onPointerDown}
      onPointerMove={onPointerMove}
      onPointerUp={onPointerUp}
      onPointerCancel={onPointerUp}
      onKeyDown={onKeyDown}
      className={`relative h-[58px] w-full touch-none select-none rounded-xl ${disabled ? 'cursor-not-allowed opacity-50' : 'cursor-ew-resize'}`}
    >
      <div className="tape-mask absolute inset-0 overflow-hidden">
        <motion.svg width={width + 2} height={58} style={{ x }} className="absolute left-0 top-0 overflow-visible" aria-hidden>
          {ticks.map((tk) => {
            const h = tk.major ? 22 : tk.mid ? 15 : 9;
            return (
              <g key={tk.t}>
                <line
                  x1={tk.x} x2={tk.x} y1={22 - h / 2} y2={22 + h / 2}
                  stroke={`${tickColor}${tk.major ? 0.55 : tk.mid ? 0.32 : 0.2})`}
                  strokeWidth={tk.major ? 1.4 : 1}
                  shapeRendering="geometricPrecision"
                />
                {tk.major && (
                  <text x={tk.x} y={50} textAnchor="middle" fontSize="9.5" fill={`${tickColor}0.38)`} fontFamily="JetBrains Mono, monospace">
                    {tk.t >= 1000 ? `${tk.t / 1000}K` : tk.t}
                  </text>
                )}
              </g>
            );
          })}
        </motion.svg>
      </div>
      <div className="pointer-events-none absolute left-1/2 top-[4px] -translate-x-1/2 flex flex-col items-center">
        <span className="h-[36px] w-[2.5px] rounded-full bg-[var(--sage)] shadow-[0_0_0_3px_rgba(16,185,129,0.12)]" />
      </div>
    </div>
  );
}
