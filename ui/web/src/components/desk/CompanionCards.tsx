import type { ReactNode } from 'react';
import { AlertTriangle, ArrowUpRight } from 'lucide-react';
import { isCapabilityWritable, type AncState, type DeviceDescriptor, type EqState, type TelemetryMetric, type TelemetryState } from '@unihub/shared';
import { useHub } from '../hub/HubContext';
import { CATEGORY_LABEL, batteryOf, capOf, isDeviceDegraded, modelName } from '../hub/deviceText';
import { AncSwitch } from '../capability/AncControlModule';
import { PRESET_LABEL } from '../capability/EqCurveModule';
import { fmtMetric, metricSpan } from '../capability/TelemetryModule';
import { BatteryPill, Chip } from '../ui/Primitives';
import { Sparkline } from '../ui/Sparkline';

interface ShellProps {
  title: string;
  right?: ReactNode;
  degraded?: boolean;
  onExpand: () => void;
  expandLabel: string;
  children: ReactNode;
}

function CompanionShell({ title, right, degraded, onExpand, expandLabel, children }: ShellProps) {
  return (
    <section className={`gallery-card flex min-w-0 flex-col gap-3.5 rounded-[24px] px-5 pb-4 pt-5 ${degraded ? 'ring-1 ring-[rgba(220,38,38,0.35)]' : ''}`}>
      <header className="flex items-center justify-between gap-2">
        <h3 className="flex min-w-0 items-center gap-1.5 truncate text-[15px] font-semibold tracking-[-0.01em] text-[var(--ink)]">
          {degraded && <AlertTriangle className="h-3.5 w-3.5 shrink-0 text-[var(--red)]" />}
          <span className="truncate">{title}</span>
        </h3>
        <div className="flex shrink-0 items-center gap-1.5">
          {right}
          <button type="button" onClick={onExpand} aria-label={expandLabel} title={expandLabel} className="inline-flex h-7 w-7 items-center justify-center rounded-full border border-[var(--line)] text-[var(--ink-2)] transition-colors hover:border-[var(--line-strong)] hover:text-[var(--ink)] cursor-pointer">
            <ArrowUpRight className="h-3.5 w-3.5" />
          </button>
        </div>
      </header>
      {children}
    </section>
  );
}

/** Acoustic companion: first device exposing an EQ capability. */
export function AcousticCompanion({ device }: { device: DeviceDescriptor }) {
  const { mutate, focusDevice } = useHub();
  const eq = capOf<EqState>(device, 'eq');
  const anc = capOf<AncState>(device, 'anc');
  const battery = batteryOf(device);
  if (!eq) return null;
  const s = eq.state;
  return (
    <CompanionShell
      title={`${CATEGORY_LABEL[device.category]} · ${modelName(device)}`}
      degraded={isDeviceDegraded(device)}
      right={battery && <span className="hidden xl:block"><BatteryPill percent={battery.percent} charging={battery.charging} /></span>}
      onExpand={() => focusDevice(device.id, true)}
      expandLabel="展开完整 10 段 EQ 与平衡调节"
    >
      <button type="button" onClick={() => focusDevice(device.id, true)} className="relative -mx-1 block rounded-2xl px-1 text-left cursor-pointer" aria-label="打开完整均衡器">
        <div className="pointer-events-none absolute inset-0 grid grid-cols-4">
          {[0, 1, 2, 3].map((i) => <span key={i} className="border-r border-[var(--line)] last:border-r-0" />)}
        </div>
        <Sparkline values={s.bands.map((b) => b.gainDb)} minSpan={6} stroke="var(--sage-deep)" height={62} fillOpacity={0.2} strokeWidth={2} />
        <span className="absolute bottom-0.5 left-1/2 -translate-x-1/2 whitespace-nowrap text-[11.5px] text-[var(--ink-3)]">
          {PRESET_LABEL[s.presetName] ?? s.presetName} EQ
        </span>
      </button>
      {anc && (
        <AncSwitch
          state={anc.state}
          writable={isCapabilityWritable(anc, device.handleState)}
          onPatch={(p, silent) => void mutate(device.id, 'anc', p, silent)}
        />
      )}
    </CompanionShell>
  );
}

function MetricRow({ device, primary, power, stroke }: { device: DeviceDescriptor; primary: TelemetryMetric; power?: TelemetryMetric; stroke: string }) {
  const { focusDevice } = useHub();
  return (
    <button type="button" onClick={() => focusDevice(device.id, true)} className="flex min-w-0 flex-col gap-1 rounded-xl text-left cursor-pointer" aria-label={`查看 ${device.shortName} 全部传感器`}>
      <div className="flex items-baseline gap-2.5">
        <span className="shrink-0 text-[13px] font-semibold text-[var(--ink)]">{device.shortName}</span>
        <span className="num truncate text-[12.5px] text-[var(--ink-2)]">
          {fmtMetric(primary)}{primary.unit}{power ? ` · ${fmtMetric(power)}${power.unit}` : ''}
        </span>
      </div>
      <Sparkline values={primary.history} minSpan={metricSpan(primary)} stroke={stroke} height={26} fillOpacity={0.16} />
    </button>
  );
}

/** Host monitoring companion: every telemetry provider, read-only, fixed decimals. */
export function HostCompanion({ devices }: { devices: DeviceDescriptor[] }) {
  const { focusDevice } = useHub();
  const rows = devices
    .map((d) => ({ d, t: capOf<TelemetryState>(d, 'telemetry')?.state }))
    .filter((r): r is { d: DeviceDescriptor; t: TelemetryState } => !!r.t);
  if (!rows.length) return null;
  const providers = Array.from(new Set(rows.map((r) => r.d.transportLabel.split(' ')[0]!.toUpperCase()))).slice(0, 2);
  return (
    <CompanionShell
      title="主机监测 · READ-ONLY T1"
      degraded={rows.some((r) => isDeviceDegraded(r.d))}
      right={<span className="hidden xl:block"><Chip>{providers.join(' + ')}</Chip></span>}
      onExpand={() => focusDevice(rows[0]!.d.id, true)}
      expandLabel="展开全部传感器、风扇曲线与灯光桥接"
    >
      <div className="flex flex-col gap-3">
        {rows.slice(0, 2).map(({ d, t }, i) => {
          const primary = t.metrics.find((m) => m.group === 'thermal') ?? t.metrics[0]!;
          const power = t.metrics.find((m) => m.group === 'power');
          return <MetricRow key={d.id} device={d} primary={primary} power={power} stroke={i === 0 ? 'var(--ink)' : 'var(--sage-deep)'} />;
        })}
      </div>
    </CompanionShell>
  );
}
