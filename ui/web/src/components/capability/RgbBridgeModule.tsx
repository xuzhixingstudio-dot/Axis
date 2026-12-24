import type { RgbState } from '@unihub/shared';
import { Chip } from '../ui/Primitives';
import { plainLabel } from '../hub/deviceText';

const STATUS: Record<RgbState['bridgeStatus'], { label: string; tone: 'sage' | 'amber' | 'neutral' }> = {
  connected: { label: '已连接 · CONNECTED', tone: 'sage' },
  standby: { label: '待命 · STANDBY', tone: 'amber' },
  disconnected: { label: '未连接 · OFFLINE', tone: 'neutral' }
};

/** OpenRGB SDK bridge: read-only status, zones and handle hygiene. */
export function RgbBridgeModule({ state }: { state: RgbState }) {
  const status = STATUS[state.bridgeStatus];
  return (
    <div className="flex flex-col gap-3">
      <div className="flex flex-wrap items-center gap-2">
        <Chip tone={status.tone}>{status.label}</Chip>
        <Chip>{state.bridgeName}</Chip>
      </div>
      <div className="flex flex-col gap-2">
        {state.zones.map((z) => (
          <div key={z.id} className="flex items-center justify-between gap-3 rounded-2xl bg-[var(--wash)]/70 px-3.5 py-2.5">
            <div className="flex min-w-0 items-center gap-2.5">
              <span className="h-3.5 w-3.5 shrink-0 rounded-full ring-2 ring-white" style={{ background: z.colorHex }} />
              <span className="truncate text-[13px] text-[var(--ink)]">{z.name}</span>
            </div>
            <span className="mono shrink-0 text-[11px] text-[var(--ink-3)]">{z.ledCount} LED · {z.mode}</span>
          </div>
        ))}
      </div>
      <p className="text-[11.5px] leading-relaxed text-[var(--ink-3)]">{plainLabel(state.handleNote)}</p>
    </div>
  );
}
