import type { BatteryState } from '@unihub/shared';
import { Chip } from '../ui/Primitives';
import { Readout } from '../ui/Field';

const WIRELESS: Record<BatteryState['wirelessState'], string> = {
  active: '无线活动 · ACTIVE',
  'idle-sleep': '设备休眠 · SLEEP',
  wired: '有线供电 · WIRED',
  'receiver-only': '仅接收器在线 · RECEIVER'
};

export function BatteryModule({ state }: { state: BatteryState }) {
  const color = state.percent <= 20 ? 'var(--red)' : state.percent <= 40 ? 'var(--amber)' : 'var(--sage-deep)';
  return (
    <div className="flex flex-col gap-4">
      <div className="flex items-end justify-between gap-3">
        <Readout value={state.percent} unit={state.charging ? '% · 充电中' : '%'} caption={state.connectionLabel} />
        <Chip tone={state.wirelessState === 'idle-sleep' ? 'neutral' : 'sage'}>{WIRELESS[state.wirelessState]}</Chip>
      </div>
      <div className="relative h-2 overflow-hidden rounded-full bg-[var(--wash-2)]">
        <div className="absolute inset-y-0 left-0 rounded-full transition-[width] duration-500" style={{ width: `${state.percent}%`, background: color }} />
      </div>
      <dl className="grid grid-cols-2 gap-2 text-[12px]">
        <div className="rounded-2xl bg-[var(--wash)]/70 px-3 py-2">
          <dt className="text-[var(--ink-3)]">预计续航</dt>
          <dd className="num mt-0.5 font-semibold text-[var(--ink)]">{state.estimatedHoursLeft ?? '—'} h</dd>
        </div>
        <div className="rounded-2xl bg-[var(--wash)]/70 px-3 py-2">
          <dt className="text-[var(--ink-3)]">电芯电压</dt>
          <dd className="num mt-0.5 font-semibold text-[var(--ink)]">{state.voltageMv ? (state.voltageMv / 1000).toFixed(2) : '—'} V</dd>
        </div>
      </dl>
    </div>
  );
}
