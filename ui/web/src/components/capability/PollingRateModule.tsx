import type { PollingRateState } from '@unihub/shared';
import { Segmented, type Tone } from '../ui/Primitives';
import { Readout } from '../ui/Field';

interface PollingRateModuleProps {
  state: PollingRateState;
  writable: boolean;
  onPatch: (patch: Record<string, unknown>, silent?: boolean) => void;
}

const CONNECTION: Record<PollingRateState['activeConnection'], string> = {
  '2.4GHz': '2.4 GHz 无线',
  wired: '有线',
  bluetooth: '蓝牙'
};

/** Shared quick switch used by both the light card and the charcoal island. */
export function PollingSwitch({ state, writable, onPatch, tone = 'light', size = 'md' }: PollingRateModuleProps & { tone?: Tone; size?: 'sm' | 'md' }) {
  const options = state.supportedHz
    .filter((hz) => hz >= 500)
    .map((hz) => ({ value: hz, label: hz >= 1000 ? `${hz / 1000}K` : String(hz), hint: `${hz} Hz` }));
  return (
    <Segmented
      ariaLabel="回报率"
      tone={tone}
      size={size}
      options={options}
      value={state.currentHz}
      disabled={!writable}
      onChange={(hz) => onPatch({ currentHz: hz }, true)}
    />
  );
}

export function PollingRateModule(props: PollingRateModuleProps) {
  const { state } = props;
  return (
    <div className="flex flex-col gap-4">
      <Readout
        value={state.currentHz.toLocaleString('en-US')}
        unit="Hz"
        caption={`${CONNECTION[state.activeConnection]} · 无线上限 ${state.wirelessMaxHz.toLocaleString('en-US')} Hz`}
      />
      <PollingSwitch {...props} />
    </div>
  );
}
