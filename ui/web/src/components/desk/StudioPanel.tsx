import { useState } from 'react';
import { AlertTriangle, ArrowRight } from 'lucide-react';
import {
  isCapabilityWritable,
  type AudioRoutingState, type DeviceDescriptor, type DisplayDdcState, type DisplayNode, type DisplayTopologyState
} from '@unihub/shared';
import { useHub } from '../hub/HubContext';
import { capOf, engraving, findCapability, modelName } from '../hub/deviceText';
import { RoleButtons, routing } from '../capability/AudioRoutingModule';
import { hdrPatch } from '../capability/DisplayTopologyModule';
import { Chip, SectionLabel } from '../ui/Primitives';
import { RangeSlider } from '../ui/RangeSlider';

function AudioSection() {
  const { snapshot, mutate, goTo } = useHub();
  const [draft, setDraft] = useState<number | null>(null);
  const found = findCapability<AudioRoutingState>(snapshot, 'audioRouting');
  if (!found) return null;
  const { device, cap } = found;
  const writable = isCapabilityWritable(cap, device.handleState);
  const onPatch = (p: Record<string, unknown>, silent?: boolean) => void mutate(device.id, 'audioRouting', p, silent);
  const lead = cap.state.endpoints.find((e) => e.isDefaultPlayback);
  const others = cap.state.endpoints.filter((e) => e !== lead).sort((a, b) => Number(b.isDefaultComm) - Number(a.isDefaultComm)).slice(0, 3);

  return (
    <div className="flex flex-col gap-3">
      <SectionLabel right={<button type="button" onClick={() => goTo('av')} className="inline-flex items-center gap-1 text-[12px] text-[var(--ink-3)] hover:text-[var(--ink)] cursor-pointer">全部 {cap.state.endpoints.length} 个端点<ArrowRight className="h-3 w-3" /></button>}>
        音频路由 · AUDIO
      </SectionLabel>
      {lead && (
        <div className="ink-bar on-dark flex flex-col gap-3.5 rounded-[18px] px-5 py-4">
          <div className="flex items-center justify-between gap-3">
            <span className="truncate text-[15px] font-semibold text-[var(--bone)]">{lead.name}</span>
            <span className="hidden shrink-0 xl:block"><Chip tone="dark">{lead.readOnlyGuard ? engraving(lead.readOnlyGuard) : 'DEFAULT OUT'}</Chip></span>
          </div>
          <div className="flex items-center gap-4">
            <div className="flex-1">
              <RangeSlider tone="dark" accent="studio" ariaLabel={`${lead.name} 音量`} value={lead.volumePercent} min={0} max={100} disabled={!writable || lead.muted} onDraft={setDraft} onCommit={(v) => routing.volume(onPatch, cap.state, lead.id, v)} />
            </div>
            <span className="num w-11 text-right text-[14px] font-semibold text-[var(--bone)]">{lead.muted ? '静音' : `${draft ?? lead.volumePercent}%`}</span>
          </div>
        </div>
      )}
      {others.map((ep) => (
        <div key={ep.id} className="flex h-[52px] items-center justify-between gap-3 rounded-[16px] border border-[var(--line-strong)] bg-white px-4">
          <span className="truncate text-[14px] font-medium text-[var(--ink)]">{ep.name}</span>
          <RoleButtons ep={ep} writable={writable} onPatch={onPatch} />
        </div>
      ))}
    </div>
  );
}

function matchDdc(devices: DeviceDescriptor[], node?: DisplayNode) {
  const withDdc = devices.filter((d) => capOf(d, 'displayDdc'));
  return withDdc.find((d) => node && (d.displayName.includes(node.name) || node.name.includes(modelName(d))));
}

function DisplayOutline({ node, caption }: { node: DisplayNode; caption: string }) {
  return (
    <div className="flex min-w-0 flex-1 flex-col items-center gap-2.5">
      <div
        className={`relative w-full rounded-[12px] transition-colors ${node.active ? 'border-[3px] border-[var(--ink)] bg-[var(--wash)]' : `border-2 border-[var(--ink-4)]/60 bg-[var(--wash)]/60 ${node.isVirtual ? 'border-dashed' : ''}`}`}
        style={{ aspectRatio: `${node.width} / ${node.height}`, maxHeight: 132 }}
      >
        {node.active && <span className="absolute right-2.5 top-2.5 h-2.5 w-2.5 rounded-full bg-[var(--sage)]" />}
        {node.hdrEnabled && node.active && <span className="engrave absolute bottom-2 left-2.5 !text-[9px] text-[var(--ink-3)]">HDR</span>}
      </div>
      <span className={`num truncate text-[12.5px] ${node.active ? 'font-semibold text-[var(--ink)]' : 'text-[var(--ink-3)]'}`}>{caption}</span>
    </div>
  );
}

function DisplaySection() {
  const { snapshot, mutate, goTo } = useHub();
  const [draft, setDraft] = useState<number | null>(null);
  const found = findCapability<DisplayTopologyState>(snapshot, 'displayTopology');
  if (!found) return null;
  const { device, cap } = found;
  const s = cap.state;
  const topoWritable = isCapabilityWritable(cap, device.handleState);
  // Every physical screen plus any active virtual one, active screens first — never hide the live output.
  const shown = s.displays.filter((d) => !d.isVirtual || d.active).sort((a, b) => Number(b.active) - Number(a.active));
  const active = shown.filter((d) => d.active);
  const primary = active.find((d) => d.primary) ?? active[0];
  // Brightness only targets a DDC monitor that is actually lit; never fall back to a sleeping one.
  const ddcNode = [primary, ...active].find((n) => matchDdc(snapshot.devices, n));
  const ddcDevice = matchDdc(snapshot.devices, ddcNode);
  const ddcCap = capOf<DisplayDdcState>(ddcDevice, 'displayDdc');
  const bright = ddcCap?.state.controls.find((c) => c.code === '0x10');
  const brightOk = !!ddcDevice && !!ddcCap && !!bright && isCapabilityWritable(ddcCap, ddcDevice.handleState) && bright.access === 'write' && bright.health === 'healthy';
  const caption = (n: DisplayNode) => {
    const dev = matchDdc(snapshot.devices, n);
    const name = dev ? dev.shortName : n.name.replace(/\s*\(.*\)$/, '');
    if (!n.active) return `${name} · 待机`;
    const b = dev && dev === ddcDevice && bright ? ` · ${draft ?? bright.value}%` : '';
    return `${name} · ${n.refreshHz}Hz${b}`;
  };

  return (
    <div className="flex flex-col gap-3.5">
      <SectionLabel right={<button type="button" onClick={() => goTo('av')} className="inline-flex items-center gap-1 text-[12px] text-[var(--ink-3)] hover:text-[var(--ink)] cursor-pointer">坐标画布<ArrowRight className="h-3 w-3" /></button>}>
        显示拓扑 · DISPLAY
      </SectionLabel>
      <div className="flex items-end gap-3">
        {shown.map((n) => <DisplayOutline key={n.id} node={n} caption={caption(n)} />)}
      </div>
      <div className="flex items-center gap-3">
        <div className="min-w-0 flex-1">
          {!bright || !ddcDevice ? (
            <div className="flex items-center gap-2">
              <div className="flex-1"><RangeSlider ariaLabel="当前活动屏无 DDC/CI 亮度通道" value={0} min={0} max={100} disabled accent="sage" onCommit={() => undefined} /></div>
              <span className="shrink-0 text-[12px] text-[var(--ink-3)]">当前活动屏无 DDC/CI 亮度通道</span>
            </div>
          ) : (
            <RangeSlider ariaLabel={`${ddcDevice.shortName} 亮度 VCP 0x10`} value={bright.value} min={bright.min} max={bright.max} disabled={!brightOk} accent={bright.health === 'degraded' ? 'red' : 'sage'} onDraft={setDraft} onCommit={(v) => void mutate(ddcDevice.id, 'displayDdc', { vcpUpdate: { code: bright.code, value: v } }, true)} />
          )}
        </div>
        <span className="num w-11 text-right text-[14px] font-semibold text-[var(--ink)]">{bright && ddcDevice ? `${draft ?? bright.value}%` : '—'}</span>
        {primary?.hdrSupported && (
          <button type="button" aria-pressed={primary.hdrEnabled} disabled={!topoWritable} onClick={() => void mutate(device.id, 'displayTopology', hdrPatch(primary))}
            className={`h-9 w-[64px] rounded-full border text-[13px] font-semibold transition-colors disabled:opacity-40 cursor-pointer ${primary.hdrEnabled ? 'border-transparent bg-[var(--ink)] text-[var(--bone)]' : 'border-[var(--line-strong)] bg-white text-[var(--ink)]'}`}>
            HDR
          </button>
        )}
      </div>
      {bright?.health === 'degraded' && (
        <div className="flex items-center gap-1.5 text-[12px] text-[#B42318]"><AlertTriangle className="h-3.5 w-3.5" />亮度 VCP 0x10 回读失配，已锁回只读</div>
      )}
    </div>
  );
}

/** Full-height white studio panel: audio routing above, display topology below. */
export function StudioPanel() {
  return (
    <section className="gallery-card flex h-full min-w-0 flex-col gap-6 rounded-[28px] p-6" aria-label="音频与显示工作室">
      <AudioSection />
      <div className="h-px bg-[var(--line)]" />
      <DisplaySection />
    </section>
  );
}
