import { FlaskConical, RotateCcw } from 'lucide-react';
import {
  isCapabilityWritable,
  type CapabilityId, type DisplayDdcState, type HubSnapshot, type MutationResult, type SnapshotDiffEntry
} from '@unihub/shared';
import { useHub } from '../hub/HubContext';
import { plainLabel } from '../hub/deviceText';
import { Chip } from '../ui/Primitives';

const SOURCE: Record<SnapshotDiffEntry['source'], { label: string; tone: 'neutral' | 'sage' | 'red' }> = {
  'user-push': { label: '手动修改', tone: 'neutral' },
  'scene-push': { label: '场景写入', tone: 'sage' },
  'readback-degrade': { label: '回读降级', tone: 'red' }
};

/** Why a diff entry cannot be written back right now (mirrors the daemon's restore guard), or null. */
export function restoreBlock(snapshot: HubSnapshot, d: SnapshotDiffEntry): string | null {
  const device = snapshot.devices.find((x) => x.id === d.deviceId);
  const cap = device?.capabilities.find((c) => c.id === d.capabilityId);
  if (!device || !cap) return '设备离线';
  if (device.handleState === 'maintenance-locked') return '维护锁';
  if (device.handleState === 'released') return '设备已释放';
  const key = d.id.slice(d.deviceId.length + d.capabilityId.length + 2);
  const vcp = cap.id === 'displayDdc' ? (cap.state as DisplayDdcState).controls.find((c) => c.code === key) : undefined;
  if (cap.health === 'degraded' || vcp?.health === 'degraded') return '降级只读锁';
  if (!isCapabilityWritable(cap, device.handleState) || (vcp && vcp.access !== 'write')) return '当前不可写';
  return null;
}

export function DiffLedger() {
  const { snapshot, client, pushToast } = useHub();
  const diffs = snapshot.diffs;
  const restorable = diffs.filter((d) => d.source !== 'readback-degrade' && !restoreBlock(snapshot, d));
  const report = (res: MutationResult) => pushToast(res.ok ? 'success' : res.message.startsWith('已应用') ? 'amber' : 'danger', res.message);
  return (
    <section className="gallery-card flex min-w-0 flex-col gap-4 rounded-[24px] p-6">
      <header className="flex items-start justify-between gap-3">
        <div>
          <div className="engrave text-[var(--ink-3)]">PULL-FIRST BASELINE DIFF</div>
          <h2 className="mt-1 text-[17px] font-semibold text-[var(--ink)]">与首次拉取基线的差异 <span className="num text-[var(--ink-3)]">{diffs.length}</span></h2>
        </div>
        <button type="button" disabled={!restorable.length} onClick={() => void client.restoreAllBaselines().then(report)} className="inline-flex h-8 items-center gap-1.5 rounded-full bg-[var(--ink)] px-3.5 text-[12.5px] font-medium text-[var(--bone)] disabled:cursor-not-allowed disabled:opacity-30 cursor-pointer">
          <RotateCcw className="h-3.5 w-3.5" />全部还原
        </button>
      </header>
      {diffs.length === 0 ? (
        <div className="rounded-2xl bg-[var(--wash)]/70 px-4 py-8 text-center text-[13px] text-[var(--ink-3)]">所有设备都与首次拉取的硬件基线一致</div>
      ) : (
        <ul className="soft-scroll flex max-h-[360px] flex-col gap-2 overflow-y-auto pr-1">
          {diffs.map((d) => {
            const src = SOURCE[d.source];
            const block = d.source === 'readback-degrade' ? null : restoreBlock(snapshot, d);
            return (
              <li key={d.id} className={`flex items-center justify-between gap-3 rounded-2xl px-4 py-3 ${d.source === 'readback-degrade' ? 'bg-[var(--red-tint)]' : 'bg-[var(--wash)]/70'}`}>
                <div className="min-w-0">
                  <div className="flex items-center gap-2">
                    <span className="truncate text-[13px] font-medium text-[var(--ink)]">{d.deviceName} · {d.fieldLabel}</span>
                    <Chip tone={src.tone} className="!px-2 !py-0">{src.label}</Chip>
                  </div>
                  <div className="num mt-1 truncate text-[12px] text-[var(--ink-3)]">
                    {plainLabel(d.baselineValue)} → <span className="font-medium text-[var(--ink)]">{plainLabel(d.currentValue)}</span> · {d.changedAt}
                  </div>
                </div>
                {d.source === 'readback-degrade' ? (
                  <span className="shrink-0 text-[11.5px] text-[#B42318]">需重新校验</span>
                ) : (
                  <div className="flex shrink-0 items-center gap-2">
                    {block && <span className="text-[11.5px] text-[#9A5405]">{block}，暂不可还原</span>}
                    <button type="button" disabled={!!block} title={block ?? undefined} onClick={() => void client.restoreBaselineEntry(d.id).then(report)} className="h-7 shrink-0 rounded-full border border-[var(--line-strong)] bg-white px-3 text-[12px] font-medium text-[var(--ink)] disabled:cursor-not-allowed disabled:opacity-35 cursor-pointer">还原</button>
                  </div>
                )}
              </li>
            );
          })}
        </ul>
      )}
    </section>
  );
}

interface Target { deviceId: string; capId: CapabilityId; vcp?: string; label: string }

/** Every currently-writable capability (and VCP) is a valid test target, derived from live descriptors. */
export function readbackTargets(snapshot: HubSnapshot): Target[] {
  const out: Target[] = [];
  for (const d of snapshot.devices) {
    for (const c of d.capabilities) {
      if (!isCapabilityWritable(c, d.handleState)) continue;
      if (c.id === 'displayDdc') {
        for (const v of (c.state as DisplayDdcState).controls) {
          if (v.access === 'write' && v.health === 'healthy') out.push({ deviceId: d.id, capId: c.id, vcp: v.code, label: `${d.shortName} · ${v.name} VCP ${v.code}` });
        }
      } else {
        out.push({ deviceId: d.id, capId: c.id, label: `${d.shortName} · ${plainLabel(c.label)}` });
      }
    }
  }
  return out;
}

export function ReadbackLab() {
  const { snapshot, simulateReadback } = useHub();
  const targets = readbackTargets(snapshot);
  return (
    <section className="gallery-card flex min-w-0 flex-col gap-4 rounded-[24px] p-6">
      <header>
        <div className="engrave text-[var(--ink-3)]">WRITE → READBACK → AUTO READ-LOCK</div>
        <h2 className="mt-1 text-[17px] font-semibold text-[var(--ink)]">写后回读降级实验室</h2>
        <p className="mt-1.5 text-[12.5px] leading-relaxed text-[var(--ink-3)]">
          任意写入后回读不一致，该能力立即标记为降级并锁回只读，告警会同步出现在设备胶囊、卡片标题与顶部提醒。选择一项模拟失配：
        </p>
      </header>
      {targets.length === 0 ? (
        <div className="rounded-2xl bg-[var(--wash)]/70 px-4 py-6 text-center text-[13px] text-[var(--ink-3)]">当前没有可写能力（已全部降级、暂停接管或处于维护锁）</div>
      ) : (
        <div className="soft-scroll grid max-h-[360px] grid-cols-1 gap-2 overflow-y-auto pr-1 sm:grid-cols-2">
          {targets.map((t) => (
            <button
              key={t.deviceId + t.capId + (t.vcp ?? '')}
              type="button"
              onClick={() => simulateReadback(t.deviceId, t.capId, t.vcp)}
              className="group flex items-center justify-between gap-2 rounded-2xl border border-[var(--line)] bg-white px-3.5 py-2.5 text-left text-[12.5px] text-[var(--ink)] transition-colors hover:border-[rgba(220,38,38,0.35)] cursor-pointer"
            >
              <span className="truncate">{t.label}</span>
              <FlaskConical className="h-3.5 w-3.5 shrink-0 text-[var(--ink-4)] transition-colors group-hover:text-[var(--red)]" />
            </button>
          ))}
        </div>
      )}
    </section>
  );
}
