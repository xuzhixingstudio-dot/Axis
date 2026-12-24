import { useState } from 'react';
import { AlertTriangle, FlaskConical } from 'lucide-react';
import type { DisplayDdcState, VcpControl } from '@unihub/shared';
import { Chip } from '../ui/Primitives';
import { RangeSlider } from '../ui/RangeSlider';
import { plainLabel } from '../hub/deviceText';

interface DisplayDdcModuleProps {
  state: DisplayDdcState;
  writable: boolean;
  onPatch: (patch: Record<string, unknown>, silent?: boolean) => void;
  onSimulateReadbackFail?: (vcpCode: string) => void;
}

function AccessCell({ ctrl }: { ctrl: VcpControl }) {
  if (ctrl.health === 'degraded') return <Chip tone="red"><AlertTriangle className="h-3 w-3" />降级只读</Chip>;
  if (ctrl.access === 'write') return <Chip tone="sage">可写 · VERIFIED</Chip>;
  if (ctrl.access === 'locked') return <Chip tone="amber">锁定 · LOCKED</Chip>;
  return <Chip>只读 · READ</Chip>;
}

function VcpRow({ ctrl, writable, onPatch, onSimulateReadbackFail }: { ctrl: VcpControl } & DisplayDdcModuleProps) {
  const [draft, setDraft] = useState<number | null>(null);
  const canWrite = writable && ctrl.access === 'write' && ctrl.health === 'healthy';
  const write = (value: number, silent = true) => onPatch({ vcpUpdate: { code: ctrl.code, value } }, silent);
  const shown = draft ?? ctrl.value;
  const degraded = ctrl.health === 'degraded';

  return (
    <div
      className={`grid grid-cols-[76px_minmax(0,1fr)] items-center gap-x-4 gap-y-2 rounded-2xl px-3.5 py-3 md:grid-cols-[76px_120px_minmax(0,1fr)_64px_128px] ${
        degraded ? 'bg-[var(--red-tint)]' : 'bg-[var(--wash)]/70'
      }`}
    >
      <span className={`mono w-fit rounded-md px-2 py-1 text-[11px] font-semibold ${degraded ? 'bg-white text-[var(--red)]' : 'bg-white text-[var(--ink)]'}`}>
        VCP {ctrl.code}
      </span>
      <div className="min-w-0">
        <div className="text-[13px] font-medium text-[var(--ink)]">{ctrl.name}</div>
        {ctrl.note && <div className={`truncate text-[11px] ${degraded ? 'text-[#B42318]' : 'text-[var(--ink-3)]'}`} title={ctrl.note}>{plainLabel(ctrl.note)}</div>}
      </div>
      <div className="col-span-2 min-w-0 md:col-span-1">
        {ctrl.enumOptions ? (
          <div className="flex flex-wrap gap-1.5">
            {ctrl.enumOptions.map((opt) => (
              <button
                key={opt.value}
                type="button"
                disabled={!canWrite}
                aria-pressed={opt.value === ctrl.value}
                onClick={() => opt.value !== ctrl.value && write(opt.value, false)}
                className={`h-7 rounded-full border px-3 text-[12px] transition-colors disabled:cursor-not-allowed cursor-pointer ${
                  opt.value === ctrl.value ? 'border-transparent bg-[var(--ink)] text-[var(--bone)]' : 'border-[var(--line-strong)] bg-white text-[var(--ink-2)] disabled:opacity-45'
                }`}
              >
                {opt.label}
              </button>
            ))}
          </div>
        ) : (
          <RangeSlider
            ariaLabel={`${ctrl.name} VCP ${ctrl.code}`}
            value={ctrl.value}
            min={ctrl.min}
            max={ctrl.max}
            disabled={!canWrite}
            accent={degraded ? 'red' : 'sage'}
            onDraft={setDraft}
            onCommit={(v) => write(v)}
          />
        )}
      </div>
      <span className="num hidden text-right text-[14px] font-semibold text-[var(--ink)] md:block">
        {ctrl.enumOptions ? '' : `${shown}${ctrl.unit ?? ''}`}
      </span>
      <div className="col-span-2 flex items-center justify-end gap-2 md:col-span-1">
        {canWrite && onSimulateReadbackFail && (
          <button
            type="button"
            title="模拟写后回读失配 · 验证自动降级锁"
            aria-label={`模拟 VCP ${ctrl.code} 回读失配`}
            onClick={() => onSimulateReadbackFail(ctrl.code)}
            className="inline-flex h-7 w-7 items-center justify-center rounded-full border border-[var(--line-strong)] bg-white text-[var(--amber)] transition-colors hover:border-[var(--amber)] cursor-pointer"
          >
            <FlaskConical className="h-3.5 w-3.5" />
          </button>
        )}
        <AccessCell ctrl={ctrl} />
      </div>
    </div>
  );
}

/** Per-VCP permission matrix: every control carries its own access + readback health. */
export function DisplayDdcModule(props: DisplayDdcModuleProps) {
  const { state } = props;
  const writableCount = state.controls.filter((c) => c.access === 'write' && c.health === 'healthy').length;
  return (
    <div className="flex flex-col gap-3">
      <div className="flex flex-wrap items-center gap-2">
        <Chip>{state.protocol}</Chip>
        <Chip tone="sage">可写 {writableCount} / {state.controls.length}</Chip>
        {state.hasDegradedControls && <Chip tone="red"><AlertTriangle className="h-3 w-3" />存在降级 VCP</Chip>}
      </div>
      <div className="flex flex-col gap-2">
        {state.controls.map((ctrl) => <VcpRow key={ctrl.code} ctrl={ctrl} {...props} />)}
      </div>
    </div>
  );
}
