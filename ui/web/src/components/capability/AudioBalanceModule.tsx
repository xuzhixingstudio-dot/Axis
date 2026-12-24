import { useState } from 'react';
import type { AudioBalanceState } from '@unihub/shared';
import { RangeSlider } from '../ui/RangeSlider';

interface AudioBalanceModuleProps {
  state: AudioBalanceState;
  writable: boolean;
  onPatch: (patch: Record<string, unknown>, silent?: boolean) => void;
}

const describe = (v: number) => (v === 0 ? '均衡' : v < 0 ? `游戏 ${Math.abs(v)}%` : `语音 ${v}%`);

export function AudioBalanceModule({ state, writable, onPatch }: AudioBalanceModuleProps) {
  const [draft, setDraft] = useState<number | null>(null);
  const shown = draft ?? state.balance;
  return (
    <div className="flex flex-col gap-4">
      <div className="flex items-end justify-between">
        <div>
          <div className="text-[12px] text-[var(--ink-3)]">游戏</div>
          <div className="engrave mt-0.5 text-[var(--ink-2)]">GAME</div>
        </div>
        <div className="num text-[28px] font-semibold tracking-[-0.03em] text-[var(--ink)]">{describe(shown)}</div>
        <div className="text-right">
          <div className="text-[12px] text-[var(--ink-3)]">语音</div>
          <div className="engrave mt-0.5 text-[var(--ink-2)]">CHAT</div>
        </div>
      </div>
      <div className="relative">
        <span className="pointer-events-none absolute left-1/2 top-1/2 h-4 w-px -translate-x-1/2 -translate-y-1/2 bg-[var(--ink-4)]" />
        <RangeSlider
          ariaLabel="游戏与语音平衡"
          value={state.balance}
          min={-100}
          max={100}
          step={5}
          origin={0}
          disabled={!writable}
          valueText={describe}
          onDraft={setDraft}
          onCommit={(v) => onPatch({ balance: v }, true)}
        />
      </div>
      <div className="flex justify-between text-[11px] text-[var(--ink-3)]">
        <span className="truncate">{state.gameChannelLabel}</span>
        <span className="truncate text-right">{state.chatChannelLabel}</span>
      </div>
    </div>
  );
}
