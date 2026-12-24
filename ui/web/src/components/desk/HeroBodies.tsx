import { useState, type ReactElement } from 'react';
import {
  isCapabilityWritable,
  type AncState, type AudioRoutingState, type DeviceDescriptor, type DisplayDdcState,
  type DisplayTopologyState, type DpiState, type EqState, type GamepadTuningState,
  type PollingRateState, type TelemetryState
} from '@unihub/shared';
import { useHub } from '../hub/HubContext';
import { capOf, plainLabel } from '../hub/deviceText';
import { DpiConsole } from '../capability/DpiConsole';
import { PollingSwitch } from '../capability/PollingRateModule';
import { AncSwitch } from '../capability/AncControlModule';
import { PRESET_LABEL } from '../capability/EqCurveModule';
import { TriggerRow } from '../capability/GamepadTuningModule';
import { fmtMetric, metricSpan } from '../capability/TelemetryModule';
import { routing } from '../capability/AudioRoutingModule';
import { DeadzoneRadar } from '../ui/DeadzoneRadar';
import { RangeSlider } from '../ui/RangeSlider';
import { Sparkline } from '../ui/Sparkline';

type Body = (p: { device: DeviceDescriptor }) => ReactElement | null;

function useCap<T>(device: DeviceDescriptor, id: Parameters<typeof capOf>[1]) {
  const { mutate } = useHub();
  const cap = capOf<T>(device, id);
  const writable = !!cap && isCapabilityWritable(cap, device.handleState);
  const patch = (p: Record<string, unknown>, silent = false) => void mutate(device.id, id, p, silent);
  return { cap, writable, patch };
}

function BigReadout({ value, unit, caption, text }: { value: string; unit: string; caption: string; text?: boolean }) {
  return (
    <div className="flex flex-col gap-2">
      <div className="flex items-start gap-2">
        <span className={`num font-semibold leading-[0.95] tracking-[-0.04em] text-[var(--bone)] ${text ? 'whitespace-nowrap text-[clamp(32px,3.4vw,48px)]' : 'text-[clamp(52px,5.6vw,80px)]'}`}>{value}</span>
        <span className="mt-2 text-[14px] font-medium text-[var(--titanium)]">{unit}</span>
      </div>
      <span className="text-[13px] text-[var(--titanium)]">{caption}</span>
    </div>
  );
}

const PointerBody: Body = ({ device }) => {
  const dpi = useCap<DpiState>(device, 'dpi');
  const poll = useCap<PollingRateState>(device, 'pollingRate');
  if (!dpi.cap) return null;
  return (
    <div className="flex flex-col gap-4">
      <DpiConsole state={dpi.cap.state} writable={dpi.writable} onPatch={dpi.patch} tone="dark" />
      {poll.cap && (
        <div className="flex items-center gap-3">
          <span className="text-[12px] text-[var(--titanium)]">回报率<span className="engrave ml-1.5">HZ</span></span>
          <PollingSwitch state={poll.cap.state} writable={poll.writable} onPatch={poll.patch} tone="dark" size="sm" />
        </div>
      )}
    </div>
  );
};

const DisplayBody: Body = ({ device }) => {
  const ddc = useCap<DisplayDdcState>(device, 'displayDdc');
  const [draft, setDraft] = useState<number | null>(null);
  if (!ddc.cap) return null;
  const controls = ddc.cap.state.controls;
  const bright = controls.find((c) => c.code === '0x10');
  const input = controls.find((c) => c.enumOptions && c.access !== 'read');
  const ok = (c: typeof bright) => !!c && ddc.writable && c.access === 'write' && c.health === 'healthy';
  return (
    <div className="flex flex-col gap-5">
      {bright && <BigReadout value={String(draft ?? bright.value)} unit="%" caption={`亮度 · VCP ${bright.code}${bright.health === 'degraded' ? ' · 已降级只读' : ''}`} />}
      {bright && (
        <RangeSlider tone="dark" ariaLabel="亮度 VCP 0x10" value={bright.value} min={bright.min} max={bright.max} disabled={!ok(bright)} accent={bright.health === 'degraded' ? 'red' : 'sage'} onDraft={setDraft} onCommit={(v) => ddc.patch({ vcpUpdate: { code: bright.code, value: v } }, true)} />
      )}
      {input?.enumOptions && (
        <div className="flex flex-wrap gap-2">
          {input.enumOptions.map((o) => (
            <button key={o.value} type="button" disabled={!ok(input)} aria-pressed={o.value === input.value} onClick={() => o.value !== input.value && ddc.patch({ vcpUpdate: { code: input.code, value: o.value } })}
              className={`h-8 rounded-full border px-3.5 text-[12.5px] transition-colors disabled:opacity-40 cursor-pointer ${o.value === input.value ? 'border-transparent bg-[var(--bone)] text-[var(--ink)]' : 'border-white/[0.14] text-[#C9CDD3] hover:text-[var(--bone)]'}`}>
              {o.label}
            </button>
          ))}
        </div>
      )}
    </div>
  );
};

const HeadsetBody: Body = ({ device }) => {
  const eq = useCap<EqState>(device, 'eq');
  const anc = useCap<AncState>(device, 'anc');
  if (!eq.cap) return null;
  const s = eq.cap.state;
  return (
    <div className="flex flex-col gap-4">
      <BigReadout text value={PRESET_LABEL[s.presetName] ?? s.presetName} unit="EQ" caption={`十段均衡 · ${s.minDb}…+${s.maxDb} dB`} />
      <div className="rounded-2xl bg-white/[0.03] px-1 py-3">
        <Sparkline values={s.bands.map((b) => b.gainDb)} minSpan={6} stroke="var(--sage)" height={64} fillOpacity={0.22} strokeWidth={2.2} />
      </div>
      {anc.cap && <AncSwitch state={anc.cap.state} writable={anc.writable} onPatch={anc.patch} tone="dark" />}
    </div>
  );
};

const TelemetryBody: Body = ({ device }) => {
  const { cap } = useCap<TelemetryState>(device, 'telemetry');
  if (!cap) return null;
  const [lead, ...rest] = cap.state.metrics;
  if (!lead) return null;
  return (
    <div className="flex flex-col gap-4">
      <BigReadout value={fmtMetric(lead)} unit={lead.unit} caption={`${plainLabel(lead.label)} · READ-ONLY`} />
      <Sparkline values={lead.history} minSpan={metricSpan(lead)} stroke="var(--sage)" height={56} fillOpacity={0.2} strokeWidth={2} />
      <div className="grid grid-cols-2 gap-x-5 gap-y-2 sm:grid-cols-4">
        {rest.slice(0, 4).map((m) => (
          <div key={m.id} className="min-w-0">
            <div className="truncate text-[11px] text-[var(--titanium)]">{plainLabel(m.label)}</div>
            <div className="num text-[16px] font-semibold text-[var(--bone)]">{fmtMetric(m)}<span className="ml-1 text-[11px] font-normal text-[var(--titanium)]">{m.unit}</span></div>
          </div>
        ))}
      </div>
    </div>
  );
};

const ControllerBody: Body = ({ device }) => {
  const g = useCap<GamepadTuningState>(device, 'gamepadTuning');
  if (!g.cap) return null;
  return (
    <div className="flex flex-col gap-4">
      <div className="flex items-center justify-around">
        <DeadzoneRadar percent={g.cap.state.leftDeadzonePercent} label="L 死区" tone="dark" size={132} />
        <DeadzoneRadar percent={g.cap.state.rightDeadzonePercent} label="R 死区" tone="dark" size={132} />
      </div>
      <TriggerRow state={g.cap.state} writable={g.writable} onPatch={g.patch} tone="dark" />
    </div>
  );
};

const RoutingBody: Body = ({ device }) => {
  const r = useCap<AudioRoutingState>(device, 'audioRouting');
  const [draft, setDraft] = useState<number | null>(null);
  if (!r.cap) return null;
  const ep = r.cap.state.endpoints.find((e) => e.isDefaultPlayback);
  if (!ep) return null;
  return (
    <div className="flex flex-col gap-5">
      <BigReadout value={String(draft ?? ep.volumePercent)} unit="%" caption={`默认播放 · ${ep.name}`} />
      <RangeSlider tone="dark" accent="studio" ariaLabel="默认播放音量" value={ep.volumePercent} min={0} max={100} disabled={!r.writable} onDraft={setDraft} onCommit={(v) => routing.volume(r.patch, r.cap!.state, ep.id, v)} />
    </div>
  );
};

const TopologyBody: Body = ({ device }) => {
  const t = useCap<DisplayTopologyState>(device, 'displayTopology');
  if (!t.cap) return null;
  const s = t.cap.state;
  const active = s.presets.find((p) => p.id === s.activePresetId);
  return (
    <div className="flex flex-col gap-5">
      <BigReadout value={String(s.displays.filter((d) => d.active).length)} unit="屏" caption={active ? plainLabel(active.name) : '自定义布局'} />
      <div className="flex flex-wrap gap-2">
        {s.presets.map((p) => (
          <button key={p.id} type="button" disabled={!t.writable} aria-pressed={p.id === s.activePresetId} onClick={() => p.id !== s.activePresetId && t.patch({ presetId: p.id })}
            className={`h-8 rounded-full border px-3.5 text-[12.5px] transition-colors disabled:opacity-40 cursor-pointer ${p.id === s.activePresetId ? 'border-transparent bg-[var(--bone)] text-[var(--ink)]' : 'border-white/[0.14] text-[#C9CDD3] hover:text-[var(--bone)]'}`}>
            {plainLabel(p.name)}
          </button>
        ))}
      </div>
    </div>
  );
};

/** Capability-driven choice of the island's hero instrument. */
export function pickHeroBody(device: DeviceDescriptor): Body | null {
  const has = (id: Parameters<typeof capOf>[1]) => !!capOf(device, id);
  if (has('dpi')) return PointerBody;
  if (has('displayDdc')) return DisplayBody;
  if (has('eq')) return HeadsetBody;
  if (has('gamepadTuning')) return ControllerBody;
  if (has('telemetry')) return TelemetryBody;
  if (has('audioRouting')) return RoutingBody;
  if (has('displayTopology')) return TopologyBody;
  return null;
}
