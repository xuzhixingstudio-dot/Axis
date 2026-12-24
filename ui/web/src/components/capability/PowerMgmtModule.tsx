import type { PowerManagementState } from '@unihub/shared';
import { Field, ToggleRow } from '../ui/Field';
import { RangeSlider } from '../ui/RangeSlider';

interface PowerMgmtModuleProps {
  state: PowerManagementState;
  writable: boolean;
  onPatch: (patch: Record<string, unknown>, silent?: boolean) => void;
}

export function PowerMgmtModule({ state, writable, onPatch }: PowerMgmtModuleProps) {
  return (
    <div className="flex flex-col gap-4">
      <Field label="空闲休眠" engrave="IDLE SLEEP" value={`${state.idleSleepMinutes} min`}>
        <RangeSlider
          ariaLabel="空闲休眠分钟"
          value={state.idleSleepMinutes}
          min={state.minMinutes}
          max={state.maxMinutes}
          disabled={!writable}
          valueText={(v) => `${v} 分钟`}
          onCommit={(v) => onPatch({ idleSleepMinutes: v }, true)}
        />
      </Field>
      <Field label="低电量阈值" engrave="LOW BATTERY" value={`${state.lowBatteryThreshold}%`}>
        <RangeSlider
          ariaLabel="低电量阈值"
          value={state.lowBatteryThreshold}
          min={5}
          max={50}
          disabled={!writable}
          accent="studio"
          valueText={(v) => `${v}%`}
          onCommit={(v) => onPatch({ lowBatteryThreshold: v }, true)}
        />
      </Field>
      <ToggleRow
        label="低电量自动降频"
        engrave="POWER SAVING"
        hint={`电量低于阈值时回报率降至 ${state.lowBatteryTargetHz.toLocaleString('en-US')} Hz`}
        checked={state.lowBatteryPollingDrop}
        disabled={!writable}
        onChange={(v) => onPatch({ lowBatteryPollingDrop: v })}
      />
    </div>
  );
}
