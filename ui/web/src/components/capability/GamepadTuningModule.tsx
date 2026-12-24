import type { GamepadTuningState } from '@unihub/shared';
import { DeadzoneRadar } from '../ui/DeadzoneRadar';
import { Field } from '../ui/Field';
import { Segmented, type Tone } from '../ui/Primitives';
import { RangeSlider } from '../ui/RangeSlider';

interface GamepadTuningModuleProps {
  state: GamepadTuningState;
  writable: boolean;
  onPatch: (patch: Record<string, unknown>, silent?: boolean) => void;
}

type TriggerMode = GamepadTuningState['leftTriggerMode'];
export const TRIGGER_OPTIONS: { value: TriggerMode; label: string; hint: string }[] = [
  { value: 'off', label: '关闭', hint: 'Off' },
  { value: 'rigid', label: '阻力', hint: 'Rigid' },
  { value: 'pulse', label: '脉冲', hint: 'Pulse' },
  { value: 'hair-trigger', label: '短行程', hint: 'Hair Trigger' }
];

const CURVES: { value: GamepadTuningState['stickCurve']; label: string }[] = [
  { value: 'default', label: '默认' },
  { value: 'quick', label: '快速' },
  { value: 'precise', label: '精准' },
  { value: 'steady', label: '平稳' }
];

export function TriggerRow({ state, writable, onPatch, tone = 'light' }: GamepadTuningModuleProps & { tone?: Tone }) {
  return (
    <div className="grid gap-3 sm:grid-cols-2">
      {(['left', 'right'] as const).map((side) => {
        const key = `${side}TriggerMode` as const;
        return (
          <div key={side} className="flex flex-col gap-2">
            <span className={`text-[12.5px] ${tone === 'dark' ? 'text-[var(--titanium)]' : 'text-[var(--ink-2)]'}`}>
              {side === 'left' ? '左扳机' : '右扳机'}
              <span className="engrave ml-2">{side === 'left' ? 'L2' : 'R2'}</span>
            </span>
            <Segmented ariaLabel={`${side === 'left' ? '左' : '右'}扳机模式`} size="sm" stretch tone={tone} disabled={!writable} value={state[key]} options={TRIGGER_OPTIONS} onChange={(v) => onPatch({ [key]: v })} />
          </div>
        );
      })}
    </div>
  );
}

export function GamepadTuningModule(props: GamepadTuningModuleProps) {
  const { state, writable, onPatch } = props;
  return (
    <div className="flex flex-col gap-5">
      <TriggerRow {...props} />
      <div className="grid gap-4 md:grid-cols-2">
        {(['left', 'right'] as const).map((side) => {
          const key = `${side}DeadzonePercent` as const;
          return (
            <div key={side} className="flex flex-col items-center gap-3 rounded-[20px] bg-[var(--wash)]/50 px-4 py-4">
              <DeadzoneRadar percent={state[key]} label={side === 'left' ? '左摇杆死区 · L STICK' : '右摇杆死区 · R STICK'} size={184} />
              <div className="w-full max-w-[240px]">
                <RangeSlider ariaLabel={`${side === 'left' ? '左' : '右'}摇杆死区`} value={state[key]} min={0} max={30} disabled={!writable} valueText={(v) => `${v}%`} onCommit={(v) => onPatch({ [key]: v }, true)} />
              </div>
            </div>
          );
        })}
      </div>
      <div className="grid gap-4 md:grid-cols-2">
        <Field label="振动强度" engrave="RUMBLE" value={`${state.rumbleIntensity}%`}>
          <RangeSlider ariaLabel="振动强度" value={state.rumbleIntensity} min={0} max={100} accent="studio" disabled={!writable} onCommit={(v) => onPatch({ rumbleIntensity: v }, true)} />
        </Field>
        <Field label="摇杆曲线" engrave="STICK CURVE">
          <Segmented ariaLabel="摇杆曲线" size="sm" stretch disabled={!writable} value={state.stickCurve} options={CURVES} onChange={(v) => onPatch({ stickCurve: v })} />
        </Field>
      </div>
    </div>
  );
}
