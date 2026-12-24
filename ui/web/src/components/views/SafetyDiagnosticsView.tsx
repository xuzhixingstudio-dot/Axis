import { useState } from 'react';
import { AnimatePresence, motion } from 'framer-motion';
import { Check, Download, ShieldCheck } from 'lucide-react';
import type { ConflictProcess } from '@unihub/shared';
import { CHASSIS_SPRING } from '../../motion/springs';
import { useHub } from '../hub/HubContext';
import { plainLabel } from '../hub/deviceText';
import { Chip } from '../ui/Primitives';
import { DiffLedger, ReadbackLab } from './SafetyPanels';
import { ViewHeader } from './ViewHeader';

const IMPACT: Record<ConflictProcess['impact'], { label: string; tone: 'red' | 'amber' | 'neutral' }> = {
  high: { label: '高影响', tone: 'red' },
  medium: { label: '中影响', tone: 'amber' },
  low: { label: '低影响', tone: 'neutral' }
};

const KIND: Record<ConflictProcess['type'], string> = {
  service: '服务', driver: '驱动', process: '进程', 'scheduled-task': '计划任务'
};

const STATUS: Record<ConflictProcess['status'], string> = { running: '运行中', stopped: '已停止', installed: '已安装' };

export function SafetyDiagnosticsView() {
  const { snapshot, client } = useHub();
  const [json, setJson] = useState<string | null>(null);
  const [copied, setCopied] = useState(false);
  const ac = snapshot.runtime.antiCheatCompliance;

  const exportDiag = async () => {
    const text = await client.exportRedactedDiagnostics();
    setJson(text);
    try {
      await navigator.clipboard.writeText(text);
      setCopied(true);
      window.setTimeout(() => setCopied(false), 2000);
    } catch {
      /* Clipboard is optional outside secure contexts; the preview below still shows the bundle. */
    }
  };

  return (
    <div className="flex flex-col gap-6">
      <ViewHeader
        engrave="SAFETY INVARIANTS · BASELINE · CONFLICT RADAR"
        title="安全与诊断"
        desc="首次拉取基线对比、写后回读降级、官方软件与驱动冲突，以及可分享的脱敏诊断包。"
        right={
          <button type="button" onClick={() => void exportDiag()} className="inline-flex h-10 w-[188px] items-center justify-center gap-2 rounded-full bg-[var(--ink)] text-[13px] font-medium text-[var(--bone)] cursor-pointer">
            {copied ? <Check className="h-4 w-4 text-[var(--sage)]" /> : <Download className="h-4 w-4" />}
            {copied ? '已复制脱敏诊断' : '导出脱敏诊断 JSON'}
          </button>
        }
      />

      <section className="hero-island on-dark flex flex-col gap-4 rounded-[24px] p-6">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <div className="flex items-center gap-3">
            <span className="inline-flex h-9 w-9 items-center justify-center rounded-full bg-[rgba(16,185,129,0.16)]"><ShieldCheck className="h-4.5 w-4.5 text-[var(--sage)]" /></span>
            <div>
              <div className="text-[16px] font-semibold text-[var(--bone)]">反作弊与内核驱动合规{ac.verified ? '已核验' : '待核验'}</div>
              <div className="mt-0.5 text-[12.5px] text-[var(--titanium)]">{ac.kernelDriverPolicy}</div>
            </div>
          </div>
          <Chip tone="dark" className="!text-[#6EE7B7]">ZERO WINRING0 · LHM + PAWNIO</Chip>
        </div>
        <div className="flex flex-wrap gap-2">
          {ac.detectedEngines.map((e) => <Chip key={e} tone="dark">已识别反作弊 · {e}</Chip>)}
          <Chip tone="dark">零固件刷写 · 零软件宏 · 零游戏注入覆盖层</Chip>
        </div>
      </section>

      <div className="grid grid-cols-1 gap-6 xl:grid-cols-2">
        <DiffLedger />
        <ReadbackLab />
      </div>

      <section className="gallery-card flex flex-col gap-4 rounded-[24px] p-6">
        <header className="flex items-end justify-between gap-3">
          <div>
            <div className="engrave text-[var(--ink-3)]">CONFLICT PROCESS & DRIVER RADAR</div>
            <h2 className="mt-1 text-[17px] font-semibold text-[var(--ink)]">冲突进程与驱动雷达</h2>
          </div>
          <span className="num text-[12px] text-[var(--ink-3)]">已追踪 {snapshot.conflicts.length} 项</span>
        </header>
        <div className="flex flex-col gap-2">
          {snapshot.conflicts.map((c) => {
            const impact = IMPACT[c.impact];
            return (
              <div key={c.name} className="grid grid-cols-1 items-center gap-2 rounded-2xl bg-[var(--wash)]/70 px-4 py-3 md:grid-cols-[minmax(0,1fr)_minmax(0,1fr)_auto]">
                <div className="min-w-0">
                  <div className="mono truncate text-[12.5px] font-medium text-[var(--ink)]" title={c.name}>{c.name}</div>
                  <div className="mt-0.5 text-[11.5px] text-[var(--ink-3)]">{KIND[c.type]} · {STATUS[c.status]} · {c.affectedScope}</div>
                </div>
                <div className="text-[12.5px] text-[var(--ink-2)]">{plainLabel(c.recommendation)}</div>
                <Chip tone={impact.tone}>{impact.label}</Chip>
              </div>
            );
          })}
        </div>
      </section>

      <AnimatePresence>
        {json && (
          <motion.section initial={{ opacity: 0, y: 8 }} animate={{ opacity: 1, y: 0 }} exit={{ opacity: 0 }} transition={CHASSIS_SPRING} className="gallery-card flex flex-col gap-3 rounded-[24px] p-6">
            <div className="flex items-center justify-between">
              <div>
                <div className="engrave text-[var(--ink-3)]">REDACTED DIAGNOSTICS · SERIALS & USERNAMES STRIPPED</div>
                <h2 className="mt-1 text-[17px] font-semibold text-[var(--ink)]">脱敏诊断包预览</h2>
              </div>
              <button type="button" onClick={() => setJson(null)} className="h-8 rounded-full border border-[var(--line-strong)] px-3.5 text-[12.5px] cursor-pointer">收起</button>
            </div>
            <pre className="soft-scroll mono max-h-72 overflow-auto rounded-2xl bg-[var(--wash)] p-4 text-[11.5px] leading-relaxed text-[var(--ink-2)]">{json}</pre>
          </motion.section>
        )}
      </AnimatePresence>
    </div>
  );
}
