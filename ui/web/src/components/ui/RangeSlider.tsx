import { useEffect, useRef, useState, type KeyboardEvent, type PointerEvent } from 'react';
import type { Tone } from './Primitives';

interface RangeSliderProps {
  value: number;
  min: number;
  max: number;
  step?: number;
  onCommit: (v: number) => void;
  onDraft?: (v: number | null) => void;
  disabled?: boolean;
  tone?: Tone;
  /** 'sage' = full sage fill; 'studio' = bone/ink fill with a sage cap segment (3A-3 audio bar). */
  accent?: 'sage' | 'studio' | 'red';
  orientation?: 'horizontal' | 'vertical';
  /** Value from which the fill grows (bipolar controls). Defaults to min. */
  origin?: number;
  ariaLabel: string;
  valueText?: (v: number) => string;
  className?: string;
}

const clamp = (v: number, lo: number, hi: number) => Math.min(hi, Math.max(lo, v));

/**
 * Accessible pointer slider. Drags update a local draft; the write is committed
 * once on release (or per keyboard step), so hardware never sees a write storm.
 */
export function RangeSlider({
  value, min, max, step = 1, onCommit, onDraft, disabled, tone = 'light', accent = 'sage',
  orientation = 'horizontal', origin, ariaLabel, valueText, className = ''
}: RangeSliderProps) {
  const ref = useRef<HTMLDivElement>(null);
  const [draft, setDraftState] = useState<number | null>(null);
  const draftRef = useRef<number | null>(null);
  const setDraft = (v: number | null) => { draftRef.current = v; setDraftState(v); };
  const shown = draft ?? value;
  const vertical = orientation === 'vertical';
  const snap = (v: number) => clamp(Math.round((v - min) / step) * step + min, min, max);
  const ratio = (v: number) => (max === min ? 0 : (v - min) / (max - min));

  useEffect(() => { onDraft?.(draft); }, [draft]); // eslint-disable-line react-hooks/exhaustive-deps

  const fromPointer = (e: PointerEvent) => {
    const r = ref.current!.getBoundingClientRect();
    const t = vertical ? 1 - (e.clientY - r.top) / r.height : (e.clientX - r.left) / r.width;
    return snap(min + clamp(t, 0, 1) * (max - min));
  };
  const commit = (v: number) => { if (v !== value) onCommit(Number(v.toFixed(4))); };

  const onPointerDown = (e: PointerEvent<HTMLDivElement>) => {
    if (disabled) return;
    e.currentTarget.setPointerCapture(e.pointerId);
    e.currentTarget.focus();
    setDraft(fromPointer(e));
  };
  const onPointerMove = (e: PointerEvent<HTMLDivElement>) => {
    if (draftRef.current === null || disabled) return;
    setDraft(fromPointer(e));
  };
  const onPointerUp = () => {
    const v = draftRef.current;
    if (v === null) return;
    commit(v);
    setDraft(null);
  };
  const onKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    if (disabled) return;
    const big = step * 10;
    const map: Record<string, number> = {
      ArrowRight: value + step, ArrowUp: value + step, ArrowLeft: value - step, ArrowDown: value - step,
      PageUp: value + big, PageDown: value - big, Home: min, End: max
    };
    const next = map[e.key];
    if (next === undefined) return;
    e.preventDefault();
    commit(snap(next));
  };

  const dark = tone === 'dark';
  const r = ratio(shown);
  const o = ratio(clamp(origin ?? min, min, max));
  const lo = Math.min(r, o);
  const hi = Math.max(r, o);
  const fill =
    accent === 'red' ? 'bg-[var(--red)]'
      : accent === 'studio' ? (dark ? 'bg-[var(--bone)]' : 'bg-[var(--ink)]')
        : 'bg-[var(--sage-deep)]';
  const track = dark ? 'bg-white/[0.12]' : 'bg-[var(--wash-2)]';
  const pos = (t: number) => `${t * 100}%`;

  return (
    <div
      ref={ref}
      role="slider"
      tabIndex={disabled ? -1 : 0}
      aria-label={ariaLabel}
      aria-valuemin={min}
      aria-valuemax={max}
      aria-valuenow={shown}
      aria-valuetext={valueText?.(shown)}
      aria-orientation={orientation}
      aria-disabled={disabled}
      onPointerDown={onPointerDown}
      onPointerMove={onPointerMove}
      onPointerUp={onPointerUp}
      onPointerCancel={onPointerUp}
      onKeyDown={onKeyDown}
      className={`group relative touch-none select-none rounded-full ${
        vertical ? 'h-full w-5 mx-auto' : 'w-full h-5'
      } ${disabled ? 'cursor-not-allowed opacity-45' : 'cursor-pointer'} ${className}`}
    >
      <div className={`absolute rounded-full ${track} ${vertical ? 'left-1/2 -translate-x-1/2 w-[5px] inset-y-0' : 'top-1/2 -translate-y-1/2 h-[6px] inset-x-0'}`}>
        <div
          className={`absolute rounded-full ${fill}`}
          style={vertical ? { bottom: pos(lo), top: pos(1 - hi), left: 0, right: 0 } : { left: pos(lo), right: pos(1 - hi), top: 0, bottom: 0 }}
        />
        {accent === 'studio' && !vertical && (
          <div className="absolute top-0 bottom-0 rounded-full bg-[var(--sage)]" style={{ left: `calc(${pos(r)} - 22px)`, width: 22, opacity: r > 0.05 ? 1 : 0 }} />
        )}
      </div>
      <span
        className={`absolute rounded-full border transition-transform duration-150 group-active:scale-110 ${
          dark ? 'bg-[var(--bone)] border-black/40' : 'bg-white border-[rgba(17,18,20,0.18)]'
        } shadow-[0_1px_4px_rgba(17,18,20,0.28)] ${vertical ? 'h-[14px] w-[14px] left-1/2 -translate-x-1/2 translate-y-1/2' : 'h-[16px] w-[16px] top-1/2 -translate-y-1/2 -translate-x-1/2'}`}
        style={vertical ? { bottom: pos(r) } : { left: pos(r) }}
      />
    </div>
  );
}
