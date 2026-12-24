import type { DpiState } from '@unihub/shared';
import { ToggleRow } from '../ui/Field';
import { DpiConsole } from './DpiConsole';

interface DpiStageModuleProps {
  state: DpiState;
  writable: boolean;
  onPatch: (patch: Record<string, unknown>, silent?: boolean) => void;
}

export function DpiStageModule({ state, writable, onPatch }: DpiStageModuleProps) {
  return (
    <div className="flex flex-col gap-4">
      <DpiConsole state={state} writable={writable} onPatch={onPatch} tone="light" compact />
      <div className="grid gap-2 sm:grid-cols-2">
        <ToggleRow
          label="独立 X/Y 轴"
          engrave="X/Y SPLIT"
          hint="横纵轴使用不同灵敏度"
          checked={state.independentXY}
          disabled={!writable}
          onChange={(v) => onPatch({ independentXY: v })}
        />
        <div className="flex items-center justify-between rounded-2xl bg-[var(--wash)]/70 px-3.5 py-2.5 text-[12px] text-[var(--ink-3)]">
          <span>硬件范围</span>
          <span className="num font-semibold text-[var(--ink)]">{state.min} – {state.max.toLocaleString('en-US')} DPI</span>
        </div>
      </div>
    </div>
  );
}
