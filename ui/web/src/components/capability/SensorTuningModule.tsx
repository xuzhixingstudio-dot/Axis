import type { MouseSensorState } from '@unihub/shared';
import { Field, ToggleRow } from '../ui/Field';
import { Segmented } from '../ui/Primitives';

interface SensorTuningModuleProps {
  state: MouseSensorState;
  writable: boolean;
  onPatch: (patch: Record<string, unknown>, silent?: boolean) => void;
}

export function SensorTuningModule({ state, writable, onPatch }: SensorTuningModuleProps) {
  return (
    <div className="flex flex-col gap-3">
      <Field label="抬升距离" engrave="LOD">
        <Segmented
          ariaLabel="抬升距离"
          stretch
          size="sm"
          disabled={!writable}
          value={state.lodMm}
          options={[1, 2, 3].map((v) => ({ value: v as 1 | 2 | 3, label: `${v} mm` }))}
          onChange={(v) => onPatch({ lodMm: v })}
        />
      </Field>
      <ToggleRow label="移动同步" engrave="MOTION SYNC" checked={state.motionSync} disabled={!writable} onChange={(v) => onPatch({ motionSync: v })} />
      <ToggleRow label="直线修正" engrave="ANGLE SNAP" checked={state.angleSnapping} disabled={!writable} onChange={(v) => onPatch({ angleSnapping: v })} />
      <ToggleRow label="非对称追踪" engrave="ASYM CUT-OFF" checked={state.asymmetricCutOff} disabled={!writable} onChange={(v) => onPatch({ asymmetricCutOff: v })} />
    </div>
  );
}
