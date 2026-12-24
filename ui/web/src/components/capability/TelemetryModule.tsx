import type { TelemetryMetric, TelemetryState } from '@unihub/shared';
import { engraving, plainLabel } from '../hub/deviceText';
import { Chip } from '../ui/Primitives';
import { Sparkline } from '../ui/Sparkline';

export const fmtMetric = (m: TelemetryMetric) => m.value.toFixed(m.decimals);
/** Smallest vertical window for a metric: 2.5% of its physical range. */
export const metricSpan = (m: TelemetryMetric) => (m.max - m.min) * 0.025;

function MetricTile({ m }: { m: TelemetryMetric }) {
  const warn = m.warnThreshold !== undefined && m.value >= m.warnThreshold;
  const stroke = warn ? 'var(--red)' : m.group === 'thermal' ? 'var(--ink)' : 'var(--sage-deep)';
  return (
    <div className={`flex min-w-0 flex-col gap-2 rounded-2xl px-4 pb-3 pt-3.5 ${warn ? 'bg-[var(--red-tint)]' : 'bg-[var(--wash)]/70'}`}>
      <div className="flex items-baseline justify-between gap-2">
        <span className="truncate text-[12.5px] text-[var(--ink-2)]">{plainLabel(m.label)}</span>
        <span className="engrave shrink-0 !text-[9.5px] text-[var(--ink-3)]">{engraving(m.label)}</span>
      </div>
      <div className="flex items-baseline gap-1">
        <span className="num text-[26px] font-semibold leading-none tracking-[-0.03em] text-[var(--ink)]">{fmtMetric(m)}</span>
        <span className="text-[12px] text-[var(--ink-3)]">{m.unit}</span>
      </div>
      <Sparkline values={m.history} minSpan={metricSpan(m)} stroke={stroke} height={34} fillOpacity={0.14} />
    </div>
  );
}

export function TelemetryModule({ state }: { state: TelemetryState }) {
  return (
    <div className="flex flex-col gap-3">
      <div className="flex flex-wrap items-center gap-2">
        <Chip tone="sage">READ-ONLY · {state.provider}</Chip>
        <Chip className="num">采样 {state.pollIntervalMs} ms</Chip>
      </div>
      <div className="grid grid-cols-2 gap-2 lg:grid-cols-3">
        {state.metrics.map((m) => <MetricTile key={m.id} m={m} />)}
      </div>
    </div>
  );
}
