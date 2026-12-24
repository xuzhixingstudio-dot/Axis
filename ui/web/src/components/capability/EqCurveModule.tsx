import { useId, useRef, useState, type PointerEvent } from 'react';
import type { EqState } from '@unihub/shared';
import { useHub } from '../hub/HubContext';
import { Chip } from '../ui/Primitives';
import { RangeSlider } from '../ui/RangeSlider';
import { smoothPath } from '../ui/Sparkline';
import { useAnimatedSeries } from '../ui/useAnimatedSeries';
import { useElementWidth } from '../ui/useElementWidth';

/** Preset gain tables (UI-side library; the device only receives explicit band values). */
export const PRESET_CURVES: Record<string, number[]> = {
  'Flat Reference': [0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
  'FPS Footsteps Precision': [-2, -1.5, -0.5, 0, 1, 2, 3.5, 4, 2.5, 1],
  'Cinema Warm': [3.5, 3, 2, 0.5, -0.5, -0.5, 0.5, 1.5, 2, 1.5],
  'Vocal Clarity': [-1.5, -1, 0, 1.5, 2.5, 3, 2.5, 1, 0, -0.5]
};

export const PRESET_LABEL: Record<string, string> = {
  'Flat Reference': '平直参考',
  'FPS Footsteps Precision': 'FPS 脚步声',
  'Cinema Warm': '影院暖声',
  'Vocal Clarity': '清晰人声',
  Custom: '自定义'
};

interface EqCurveModuleProps {
  state: EqState;
  writable: boolean;
  onPatch: (patch: Record<string, unknown>, silent?: boolean) => void;
}

const H = 176;
const PAD = 16;
const fmtDb = (v: number) => `${v > 0 ? '+' : ''}${v.toFixed(1)}`;

export function EqCurveModule({ state, writable, onPatch }: EqCurveModuleProps) {
  const { competitive } = useHub();
  const gid = useId().replace(/:/g, '');
  const [ref, W] = useElementWidth<HTMLDivElement>(560);
  const [draft, setDraftState] = useState<number[] | null>(null);
  const draftRef = useRef<number[] | null>(null);
  const setDraft = (v: number[] | null) => { draftRef.current = v; setDraftState(v); };
  const dragBand = useRef<number | null>(null);
  const n = state.bands.length;
  const target = state.bands.map((b) => b.gainDb);
  const animated = useAnimatedSeries(target, state.presetName, competitive);
  const gains = draft ?? animated;
  const range = state.maxDb - state.minDb;
  const xOf = (i: number) => ((i + 0.5) / n) * W;
  const yOf = (db: number) => PAD + ((state.maxDb - db) / range) * (H - PAD * 2);
  const dbOf = (y: number) => {
    const raw = state.maxDb - ((y - PAD) / (H - PAD * 2)) * range;
    return Math.min(state.maxDb, Math.max(state.minDb, Math.round(raw * 2) / 2));
  };

  const pts = gains.map((g, i) => ({ x: xOf(i), y: yOf(g) }));
  const full = [{ x: 0, y: pts[0]!.y }, ...pts, { x: W, y: pts[n - 1]!.y }];
  const line = smoothPath(full);
  const zeroY = yOf(0);

  const commit = (next: number[]) => {
    setDraft(null);
    if (next.every((g, i) => g === target[i])) return;
    onPatch({ presetName: 'Custom', bands: state.bands.map((b, i) => ({ ...b, gainDb: next[i]! })) }, true);
  };
  const applyPreset = (name: string) => {
    const curve = PRESET_CURVES[name];
    if (!curve || !writable) return;
    onPatch({ presetName: name, bands: state.bands.map((b, i) => ({ ...b, gainDb: curve[i] ?? 0 })) });
  };

  const svgY = (e: PointerEvent<SVGSVGElement>) => e.clientY - e.currentTarget.getBoundingClientRect().top;
  const onDown = (e: PointerEvent<SVGSVGElement>) => {
    if (!writable) return;
    const x = e.clientX - e.currentTarget.getBoundingClientRect().left;
    const band = Math.min(n - 1, Math.max(0, Math.floor((x / W) * n)));
    dragBand.current = band;
    e.currentTarget.setPointerCapture(e.pointerId);
    const next = [...target];
    next[band] = dbOf(svgY(e));
    setDraft(next);
  };
  const onMove = (e: PointerEvent<SVGSVGElement>) => {
    const band = dragBand.current;
    if (band === null || !draftRef.current) return;
    const next = [...draftRef.current];
    next[band] = dbOf(svgY(e));
    setDraft(next);
  };
  const onUp = () => {
    if (dragBand.current === null) return;
    dragBand.current = null;
    if (draftRef.current) commit(draftRef.current);
  };

  return (
    <div className="flex flex-col gap-4">
      <div className="flex flex-wrap items-center gap-1.5">
        {state.presets.map((p) => {
          const active = state.presetName === p;
          return (
            <button
              key={p}
              type="button"
              disabled={!writable}
              onClick={() => !active && applyPreset(p)}
              className={`h-7 rounded-full border px-3 text-[12px] font-medium transition-colors disabled:cursor-not-allowed disabled:opacity-45 cursor-pointer ${
                active ? 'border-transparent bg-[var(--ink)] text-[var(--bone)]' : 'border-[var(--line-strong)] bg-white text-[var(--ink-2)] hover:text-[var(--ink)]'
              }`}
            >
              {PRESET_LABEL[p] ?? p}
            </button>
          );
        })}
        <Chip tone={state.presetName === 'Custom' ? 'sage' : 'neutral'} className={state.presetName === 'Custom' ? '' : 'opacity-50'}>
          自定义 · CUSTOM
        </Chip>
      </div>

      <div ref={ref} className="relative w-full">
        <svg
          width={W}
          height={H}
          className={`block touch-none select-none overflow-visible ${writable ? 'cursor-ns-resize' : 'cursor-not-allowed'}`}
          onPointerDown={onDown}
          onPointerMove={onMove}
          onPointerUp={onUp}
          onPointerCancel={onUp}
          role="img"
          aria-label="十段均衡曲线，可直接拖拽节点"
        >
          <defs>
            <linearGradient id={`eq-${gid}`} x1="0" y1="0" x2="0" y2="1">
              <stop offset="0%" stopColor="var(--sage-deep)" stopOpacity="0.22" />
              <stop offset="100%" stopColor="var(--sage-deep)" stopOpacity="0" />
            </linearGradient>
          </defs>
          <rect x={0} y={0} width={W} height={H} rx={16} fill="var(--wash)" opacity={0.55} />
          {[state.maxDb, state.maxDb / 2, 0, state.minDb / 2, state.minDb].map((db) => (
            <g key={db}>
              <line x1={0} x2={W} y1={yOf(db)} y2={yOf(db)} stroke={db === 0 ? 'rgba(17,19,21,0.22)' : 'rgba(17,19,21,0.06)'} strokeDasharray={db === 0 ? undefined : '2 5'} />
              <text x={6} y={yOf(db) - 4} fontSize="9.5" fill="var(--ink-3)" fontFamily="JetBrains Mono, monospace">{db > 0 ? `+${db}` : db}</text>
            </g>
          ))}
          {pts.map((p, i) => <line key={i} x1={p.x} x2={p.x} y1={PAD} y2={H - PAD} stroke="rgba(17,19,21,0.045)" />)}
          <path d={`${line} L${W} ${zeroY} L0 ${zeroY} Z`} fill={`url(#eq-${gid})`} />
          <path d={line} fill="none" stroke="var(--sage-deep)" strokeWidth={2.2} strokeLinecap="round" />
          {pts.map((p, i) => (
            <g key={state.bands[i]!.frequencyHz}>
              <circle cx={p.x} cy={p.y} r={dragBand.current === i ? 8 : 5.5} fill="#fff" stroke="var(--ink)" strokeWidth={2} />
              {dragBand.current === i && (
                <text x={p.x} y={p.y - 14} textAnchor="middle" fontSize="11" fontWeight="600" fill="var(--ink)" fontFamily="Inter, sans-serif">{fmtDb(gains[i]!)} dB</text>
              )}
            </g>
          ))}
        </svg>
      </div>

      <div className="grid" style={{ gridTemplateColumns: `repeat(${n}, minmax(0, 1fr))` }}>
        {state.bands.map((b, i) => (
          <div key={b.frequencyHz} className="flex flex-col items-center gap-2">
            <span className={`num text-[11px] font-medium ${gains[i]! === 0 ? 'text-[var(--ink-3)]' : 'text-[var(--ink)]'}`}>{fmtDb(gains[i]!)}</span>
            <div className="h-[104px]">
              <RangeSlider
                orientation="vertical"
                value={target[i]!}
                min={state.minDb}
                max={state.maxDb}
                step={0.5}
                origin={0}
                disabled={!writable}
                ariaLabel={`${b.label} Hz 增益`}
                valueText={(v) => `${fmtDb(v)} dB`}
                onDraft={(v) => {
                  if (v === null) { setDraft(null); return; }
                  const next = [...target];
                  next[i] = v;
                  setDraft(next);
                }}
                onCommit={(v) => {
                  const next = [...target];
                  next[i] = v;
                  commit(next);
                }}
              />
            </div>
            <span className="mono text-[10px] text-[var(--ink-3)]">{b.label}</span>
          </div>
        ))}
      </div>
      <p className="text-[11.5px] text-[var(--ink-3)]">直接拖拽曲线节点或下方推子微调，松手后写入并回读校验 · DRAG · 0.5 dB STEP</p>
    </div>
  );
}
