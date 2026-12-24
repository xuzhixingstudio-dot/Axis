import { useState } from 'react';
import type { AudioEndpoint, AudioRoutingState } from '@unihub/shared';
import { engraving } from '../hub/deviceText';
import { Chip, Switch } from '../ui/Primitives';
import { RangeSlider } from '../ui/RangeSlider';

type Patch = (patch: Record<string, unknown>, silent?: boolean) => void;

interface AudioRoutingModuleProps {
  state: AudioRoutingState;
  writable: boolean;
  onPatch: Patch;
}

export const ENDPOINT_KIND: Record<AudioEndpoint['category'], string> = {
  'studio-monitor': '监听音箱',
  'headset-game': '耳机 · 游戏',
  'headset-chat': '耳机 · 语音',
  hdmi: 'HDMI 音频',
  interface: '音频接口'
};

/** Endpoint mutations go through whole-array identity checks on the daemon side. */
export const routing = {
  playback: (onPatch: Patch, id: string) => onPatch({ setDefaultPlaybackId: id }),
  comm: (onPatch: Patch, id: string) => onPatch({ setDefaultCommId: id }),
  volume: (onPatch: Patch, s: AudioRoutingState, id: string, v: number) =>
    onPatch({ endpoints: s.endpoints.map((e) => (e.id === id ? { ...e, volumePercent: v } : e)) }, true),
  mute: (onPatch: Patch, s: AudioRoutingState, id: string, muted: boolean) =>
    onPatch({ endpoints: s.endpoints.map((e) => (e.id === id ? { ...e, muted } : e)) })
};

/** Fixed-width role toggles: labels never change width, so nothing shifts on switch. */
export function RoleButtons({ ep, writable, onPatch, tone = 'light' }: { ep: AudioEndpoint; writable: boolean; onPatch: Patch; tone?: 'light' | 'dark' }) {
  const btn = (on: boolean) =>
    `h-7 w-[52px] rounded-full border text-[12px] font-medium transition-colors disabled:cursor-not-allowed cursor-pointer ${
      on
        ? tone === 'dark' ? 'border-transparent bg-[var(--bone)] text-[var(--ink)]' : 'border-transparent bg-[var(--ink)] text-[var(--bone)]'
        : tone === 'dark' ? 'border-white/[0.14] text-[var(--titanium)] hover:text-[var(--bone)]' : 'border-[var(--line-strong)] bg-white text-[var(--ink-2)] hover:text-[var(--ink)] disabled:opacity-45'
    }`;
  return (
    <div className="flex shrink-0 items-center gap-1.5">
      <button type="button" aria-pressed={ep.isDefaultPlayback} disabled={!writable} title="设为默认播放 · PLAYBACK" onClick={() => !ep.isDefaultPlayback && routing.playback(onPatch, ep.id)} className={btn(ep.isDefaultPlayback)}>播放</button>
      <button type="button" aria-pressed={ep.isDefaultComm} disabled={!writable} title="设为默认通信 · COMMS" onClick={() => !ep.isDefaultComm && routing.comm(onPatch, ep.id)} className={btn(ep.isDefaultComm)}>通信</button>
    </div>
  );
}

function EndpointRow({ ep, state, writable, onPatch }: { ep: AudioEndpoint } & AudioRoutingModuleProps) {
  const [draft, setDraft] = useState<number | null>(null);
  const lead = ep.isDefaultPlayback;
  return (
    <div className={`flex flex-col gap-3 rounded-[20px] px-4 py-3.5 ${lead ? 'ink-bar on-dark' : 'border border-[var(--line)] bg-white'}`}>
      <div className="flex items-center justify-between gap-3">
        <div className="min-w-0">
          <div className={`truncate text-[14px] font-medium ${lead ? 'text-[var(--bone)]' : 'text-[var(--ink)]'}`}>{ep.name}</div>
          <div className={`mt-0.5 flex items-center gap-2 text-[11.5px] ${lead ? 'text-[var(--titanium)]' : 'text-[var(--ink-3)]'}`}>
            <span>{ENDPOINT_KIND[ep.category]}</span>
            <span className="mono">{ep.sampleRateLabel}</span>
          </div>
        </div>
        <div className="flex items-center gap-2">
          {ep.readOnlyGuard && <span className="hidden xl:block"><Chip tone={lead ? 'dark' : 'neutral'}>{engraving(ep.readOnlyGuard)}</Chip></span>}
          <RoleButtons ep={ep} writable={writable} onPatch={onPatch} tone={lead ? 'dark' : 'light'} />
        </div>
      </div>
      <div className="flex items-center gap-3">
        <div className="flex-1">
          <RangeSlider
            ariaLabel={`${ep.name} 音量`}
            tone={lead ? 'dark' : 'light'}
            accent="studio"
            value={ep.volumePercent}
            min={0}
            max={100}
            disabled={!writable || ep.muted}
            onDraft={setDraft}
            onCommit={(v) => routing.volume(onPatch, state, ep.id, v)}
          />
        </div>
        <span className={`num w-10 text-right text-[13px] font-semibold ${lead ? 'text-[var(--bone)]' : 'text-[var(--ink)]'}`}>{ep.muted ? '静音' : `${draft ?? ep.volumePercent}%`}</span>
        <Switch label={`${ep.name} 输出开关（关 = 静音）`} tone={lead ? 'dark' : 'light'} checked={!ep.muted} disabled={!writable} onChange={(on) => routing.mute(onPatch, state, ep.id, !on)} />
      </div>
    </div>
  );
}

export function AudioRoutingModule(props: AudioRoutingModuleProps) {
  const { state } = props;
  return (
    <div className="flex flex-col gap-2.5">
      <div className="flex flex-wrap items-center gap-2">
        <Chip tone="sage">CORE AUDIO · MMDEVICE</Chip>
        {state.policyConfigGateEnabled && <Chip>兼容性门禁 · POLICYCONFIG GATE</Chip>}
      </div>
      {state.endpoints.map((ep) => <EndpointRow key={ep.id} ep={ep} {...props} />)}
    </div>
  );
}
