import type { AncState } from '@unihub/shared';
import { Field, ToggleRow } from '../ui/Field';
import { Segmented, type Tone } from '../ui/Primitives';
import { RangeSlider } from '../ui/RangeSlider';

interface AncControlModuleProps {
  state: AncState;
  writable: boolean;
  onPatch: (patch: Record<string, unknown>, silent?: boolean) => void;
}

export const ANC_OPTIONS: { value: AncState['mode']; label: string; hint: string }[] = [
  { value: 'anc', label: '主动降噪 ANC', hint: 'Active Noise Cancelling' },
  { value: 'ambient', label: '通透', hint: 'Ambient Sound' },
  { value: 'off', label: '关闭', hint: 'Off' }
];

/** Three-way ANC capsule shared by the card, the companion and the island. */
export function AncSwitch({ state, writable, onPatch, tone = 'light' }: AncControlModuleProps & { tone?: Tone }) {
  return (
    <Segmented
      ariaLabel="降噪模式"
      stretch
      size="sm"
      tone={tone}
      disabled={!writable}
      value={state.mode}
      options={ANC_OPTIONS}
      onChange={(mode) => onPatch({ mode })}
    />
  );
}

export function AncControlModule(props: AncControlModuleProps) {
  const { state, writable, onPatch } = props;
  return (
    <div className="flex flex-col gap-4">
      <AncSwitch {...props} />
      <Field label="通透强度" engrave="AMBIENT" value={`${state.ambientLevel}%`}>
        <RangeSlider
          ariaLabel="通透强度"
          value={state.ambientLevel}
          min={0}
          max={100}
          disabled={!writable || state.mode !== 'ambient'}
          onCommit={(v) => onPatch({ ambientLevel: v }, true)}
        />
      </Field>
      <Field label="麦克风侧音" engrave="SIDETONE" value={`${state.micSidetone}%`}>
        <RangeSlider ariaLabel="麦克风侧音" value={state.micSidetone} min={0} max={100} disabled={!writable} accent="studio" onCommit={(v) => onPatch({ micSidetone: v }, true)} />
      </Field>
      <ToggleRow label="麦克风静音" engrave="MIC MUTE" checked={state.micMuted} disabled={!writable} onChange={(v) => onPatch({ micMuted: v })} />
    </div>
  );
}
