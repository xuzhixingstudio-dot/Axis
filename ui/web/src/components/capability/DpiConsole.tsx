import { useState } from 'react';
import type { DpiState } from '@unihub/shared';
import { fmtInt } from '../hub/deviceText';
import { PrecisionRuler } from '../ui/PrecisionRuler';
import type { Tone } from '../ui/Primitives';

interface DpiConsoleProps {
  state: DpiState;
  writable: boolean;
  onPatch: (patch: Record<string, unknown>, silent?: boolean) => void;
  tone?: Tone;
  compact?: boolean;
}

/**
 * Shared DPI instrument: oversized tabular readout + tape ruler + stage capsules + ±1 trim.
 * The readout, needle and active stage capsule are always the same number.
 */
export function DpiConsole({ state, writable, onPatch, tone = 'dark', compact }: DpiConsoleProps) {
  const [draft, setDraft] = useState<number | null>(null);
  const active = state.stages.find((s) => s.index === state.activeStageIndex) ?? state.stages[0]!;
  const shown = draft ?? active.value;
  const dark = tone === 'dark';
  const rulerMax = Math.min(state.max, Math.max(12800, Math.ceil((Math.max(...state.stages.map((s) => s.value)) * 1.5) / 1600) * 1600));

  const setValue = (value: number) => {
    const v = Math.min(state.max, Math.max(state.min, Math.round(value)));
    if (v === active.value) return;
    onPatch({ stages: state.stages.map((s) => (s.index === active.index ? { ...s, value: v } : s)) }, true);
  };

  const pill = (on: boolean) =>
    `num h-9 min-w-[52px] rounded-full border px-3 text-[13px] font-medium transition-colors duration-150 disabled:cursor-not-allowed disabled:opacity-40 cursor-pointer ${
      on
        ? dark ? 'border-transparent bg-[var(--bone)] text-[var(--ink)]' : 'border-transparent bg-[var(--ink)] text-[var(--bone)]'
        : dark ? 'border-white/[0.14] text-[#C9CDD3] hover:border-white/30 hover:text-[var(--bone)]' : 'border-[var(--line-strong)] bg-white text-[var(--ink-2)] hover:text-[var(--ink)]'
    }`;

  const trim = (
    <div className="flex items-center gap-2" role="group" aria-label="DPI 微调">
      <button type="button" disabled={!writable || active.value <= state.min} onClick={() => setValue(active.value - 1)} className={pill(false)} aria-label="DPI 减 1">-1</button>
      <button type="button" disabled={!writable || active.value >= state.max} onClick={() => setValue(active.value + 1)} className={pill(false)} aria-label="DPI 加 1">+1</button>
    </div>
  );

  return (
    <div className="@container flex min-w-0 flex-col gap-4">
      <div className="flex items-start gap-2">
        <span
          className={`num font-semibold leading-[0.9] tracking-[-0.045em] ${dark ? 'text-[var(--bone)]' : 'text-[var(--ink)]'} ${
            compact ? 'text-[56px]' : 'text-[clamp(60px,6.6vw,92px)]'
          }`}
          aria-live="polite"
        >
          {fmtInt(shown)}
        </span>
        <span className={`mt-2 text-[14px] font-medium ${dark ? 'text-[var(--titanium)]' : 'text-[var(--ink-3)]'}`}>DPI</span>
        <div className="ml-auto mt-1 @[400px]:hidden">{trim}</div>
      </div>

      <PrecisionRuler
        value={active.value}
        min={state.min}
        max={rulerMax}
        tickUnit={100}
        majorEvery={8}
        tickGap={9}
        dragSnap={50}
        disabled={!writable}
        tone={tone}
        unit="DPI"
        ariaLabel="DPI 精密标尺"
        onDraft={setDraft}
        onCommit={setValue}
      />

      <div className="flex flex-wrap items-center justify-between gap-x-3 gap-y-2.5">
        <div className="flex flex-wrap items-center gap-1.5" role="group" aria-label="DPI 档位">
          {state.stages.map((s) => (
            <button
              key={s.index}
              type="button"
              disabled={!writable}
              aria-pressed={s.index === state.activeStageIndex}
              onClick={() => s.index !== state.activeStageIndex && onPatch({ activeStageIndex: s.index }, true)}
              className={pill(s.index === state.activeStageIndex)}
            >
              {s.index === active.index ? Math.round(shown) : s.value}
            </button>
          ))}
        </div>
        <div className="hidden @[400px]:block">{trim}</div>
      </div>
    </div>
  );
}
