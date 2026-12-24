import { motion } from 'framer-motion';
import type { DisplayNode, DisplayTopologyState } from '@unihub/shared';
import { DETENT_SPRING } from '../../motion/springs';
import { Chip } from '../ui/Primitives';
import { useElementWidth } from '../ui/useElementWidth';
import { plainLabel } from '../hub/deviceText';

interface DisplayTopologyModuleProps {
  state: DisplayTopologyState;
  writable: boolean;
  onPatch: (patch: Record<string, unknown>, silent?: boolean) => void;
}

export const hdrPatch = (d: DisplayNode) => ({ hdrUpdate: { id: d.id, enabled: !d.hdrEnabled } });

/** Desktop-coordinate canvas: every rectangle sits at its true DisplayConfig position and size. */
function TopologyCanvas({ state, writable, onPatch }: DisplayTopologyModuleProps) {
  const [ref, W] = useElementWidth<HTMLDivElement>(640);
  const ds = state.displays;
  const minX = Math.min(...ds.map((d) => d.x));
  const minY = Math.min(...ds.map((d) => d.y));
  const maxX = Math.max(...ds.map((d) => d.x + d.width));
  const maxY = Math.max(...ds.map((d) => d.y + d.height));
  const pad = 14;
  const scale = (W - pad * 2) / (maxX - minX);
  const H = (maxY - minY) * scale + pad * 2;

  return (
    <div ref={ref} className="relative w-full overflow-hidden rounded-[20px] bg-[var(--wash)]/70" style={{ height: H }}>
      <div className="pointer-events-none absolute inset-0 opacity-60 [background-image:radial-gradient(rgba(17,19,21,0.08)_1px,transparent_1px)] [background-size:16px_16px]" />
      {ds.map((d) => (
        <motion.div
          key={d.id}
          layout
          transition={DETENT_SPRING}
          className={`absolute flex flex-col justify-between rounded-[10px] p-2.5 ${
            d.active
              ? 'border-[2.5px] border-[var(--ink)] bg-white shadow-[0_10px_24px_-14px_rgba(17,19,21,0.5)]'
              : `border-[1.5px] ${d.isVirtual ? 'border-dashed' : ''} border-[var(--ink-4)] bg-white/50`
          }`}
          style={{ left: pad + (d.x - minX) * scale, top: pad + (d.y - minY) * scale, width: d.width * scale - 4, height: d.height * scale - 4 }}
        >
          <div className="flex items-start justify-between gap-1">
            <span className={`truncate text-[11.5px] font-medium ${d.active ? 'text-[var(--ink)]' : 'text-[var(--ink-3)]'}`}>{d.name.replace(/\s*\(.*\)$/, '')}</span>
            {d.active && <span className="mt-0.5 h-2 w-2 shrink-0 rounded-full bg-[var(--sage)]" />}
          </div>
          <div className="flex items-end justify-between gap-1">
            <span className="mono truncate text-[10px] text-[var(--ink-3)]">{d.active ? `${d.resolution} · ${d.refreshHz}Hz` : d.isVirtual ? 'VIRTUAL · 待机' : '待机 · STANDBY'}</span>
            {d.primary && d.active && <span className="engrave shrink-0 rounded bg-[var(--ink)] px-1.5 py-0.5 !text-[9px] text-[var(--bone)]">主屏</span>}
          </div>
          {d.hdrSupported && d.active && (
            <button
              type="button"
              disabled={!writable}
              aria-pressed={d.hdrEnabled}
              onClick={() => onPatch(hdrPatch(d))}
              className={`absolute left-1/2 top-1/2 -translate-x-1/2 -translate-y-1/2 h-6 rounded-full border px-2.5 text-[10.5px] font-semibold transition-colors disabled:cursor-not-allowed disabled:opacity-40 cursor-pointer ${
                d.hdrEnabled ? 'border-transparent bg-[var(--ink)] text-[var(--bone)]' : 'border-[var(--line-strong)] bg-white text-[var(--ink-2)]'
              }`}
            >
              HDR {d.hdrEnabled ? 'ON' : 'OFF'}
            </button>
          )}
        </motion.div>
      ))}
    </div>
  );
}

export function DisplayTopologyModule(props: DisplayTopologyModuleProps) {
  const { state, writable, onPatch } = props;
  return (
    <div className="flex flex-col gap-3.5">
      <div className="flex flex-wrap items-center gap-2">
        <Chip tone="sage">DISPLAYCONFIG · TRUE COORDINATES</Chip>
        {state.remoteStreamDetected && <Chip tone="amber">远程串流中 · 实体屏已暂停</Chip>}
      </div>
      <TopologyCanvas {...props} />
      <div className="grid gap-2 sm:grid-cols-2">
        {state.presets.map((p) => {
          const active = p.id === state.activePresetId;
          return (
            <button
              key={p.id}
              type="button"
              disabled={!writable || active}
              aria-pressed={active}
              onClick={() => onPatch({ presetId: p.id })}
              className={`flex flex-col items-start gap-1 rounded-2xl border px-4 py-3 text-left transition-colors cursor-pointer disabled:cursor-default ${
                active ? 'border-transparent bg-[var(--ink)] text-[var(--bone)]' : 'border-[var(--line)] bg-white hover:border-[var(--line-strong)] disabled:opacity-50'
              }`}
            >
              <span className="flex w-full items-center justify-between gap-2 text-[13px] font-medium">
                {plainLabel(p.name)}
                {active && <span className="h-2 w-2 rounded-full bg-[var(--sage)]" />}
              </span>
              <span className={`text-[11.5px] ${active ? 'text-[var(--titanium)]' : 'text-[var(--ink-3)]'}`}>{p.description}</span>
            </button>
          );
        })}
      </div>
    </div>
  );
}
