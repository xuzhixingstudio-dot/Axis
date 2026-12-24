import { useState } from 'react';
import { motion } from 'framer-motion';
import { Hand, Lock, RotateCcw } from 'lucide-react';
import type { SceneRule } from '@unihub/shared';
import { CHASSIS_SPRING } from '../../motion/springs';
import { useHub } from '../hub/HubContext';
import { engraving, plainLabel } from '../hub/deviceText';
import { Chip } from '../ui/Primitives';
import { ViewHeader } from './ViewHeader';

const TRIGGER: Record<SceneRule['triggerType'], string> = {
  'foreground-app': 'FOREGROUND APP',
  'device-event': 'DEVICE EVENT',
  'remote-stream': 'REMOTE STREAM',
  schedule: 'SCHEDULE',
  hotkey: 'HOTKEY'
};

function SceneCard({ scene, locked, busy, onRun }: { scene: SceneRule; locked: boolean; busy: boolean; onRun: (enter: boolean) => void }) {
  const on = scene.active;
  return (
    <motion.article
      layout="position"
      transition={CHASSIS_SPRING}
      className={`relative flex min-w-0 flex-col gap-4 overflow-hidden rounded-[24px] p-6 ${on ? 'hero-island on-dark' : 'gallery-card'}`}
    >
      <header className="flex items-start justify-between gap-3">
        <div className="min-w-0">
          <div className={`engrave ${on ? 'text-[var(--titanium)]' : 'text-[var(--ink-3)]'}`}>{TRIGGER[scene.triggerType]}</div>
          <h3 className={`mt-1 text-[19px] font-semibold tracking-[-0.02em] ${on ? 'text-[var(--bone)]' : 'text-[var(--ink)]'}`}>{plainLabel(scene.name)}</h3>
          <p className={`mt-1 text-[12.5px] ${on ? 'text-[var(--titanium)]' : 'text-[var(--ink-3)]'}`}>{scene.triggerLabel}</p>
        </div>
        <span className={`mt-1 inline-flex items-center gap-1.5 whitespace-nowrap rounded-full px-2.5 py-1 text-[11.5px] ${on ? 'bg-[rgba(16,185,129,0.16)] text-[#6EE7B7]' : 'bg-[var(--wash)] text-[var(--ink-3)]'}`}>
          <span className={`h-1.5 w-1.5 rounded-full ${on ? 'bg-[var(--sage)]' : 'bg-[var(--ink-4)]'}`} />
          {on ? '生效中' : '待命'}
        </span>
      </header>
      <ul className="flex flex-col gap-1.5">
        {scene.actions.map((a) => (
          <li key={a} className={`flex items-baseline justify-between gap-3 rounded-xl px-3 py-2 text-[12.5px] ${on ? 'bg-white/[0.04] text-[#D6D9DE]' : 'bg-[var(--wash)]/70 text-[var(--ink-2)]'}`}>
            <span className="truncate">{plainLabel(a)}</span>
            <span className={`engrave shrink-0 !text-[9.5px] ${on ? 'text-[var(--titanium)]' : 'text-[var(--ink-3)]'}`}>{engraving(a)}</span>
          </li>
        ))}
      </ul>
      <div className="mt-auto flex flex-wrap items-center justify-between gap-2">
        <div className="flex flex-wrap items-center gap-2">
          {on && scene.userOverridden && <Chip tone="amber"><Hand className="h-3 w-3" />用户手动覆盖优先</Chip>}
          {on && scene.rollbackReady && <Chip tone="dark">退出即回滚 · ROLLBACK READY</Chip>}
          {locked && !on && <Chip tone="amber"><Lock className="h-3 w-3" />维护期锁止</Chip>}
        </div>
        <button
          type="button"
          disabled={busy || (locked && !on)}
          onClick={() => onRun(!on)}
          className={`inline-flex h-9 w-[132px] items-center justify-center gap-1.5 rounded-full text-[13px] font-medium transition-colors disabled:cursor-not-allowed disabled:opacity-40 cursor-pointer ${
            on ? 'bg-[var(--bone)] text-[var(--ink)]' : 'bg-[var(--ink)] text-[var(--bone)]'
          }`}
        >
          {on ? <><RotateCcw className="h-3.5 w-3.5" />退出并回滚</> : '一键触发'}
        </button>
      </div>
    </motion.article>
  );
}

export function ScenesView() {
  const { snapshot, client, pushToast } = useHub();
  const [busy, setBusy] = useState(false);
  const { maintenance } = snapshot.runtime;
  const locked = maintenance.active && maintenance.sceneWritesSuspended;

  const run = async (scene: SceneRule, enter: boolean) => {
    setBusy(true);
    try {
      const res = enter ? await client.activateScene(scene.id) : await client.deactivateScene();
      if (res.ok) {
        pushToast(enter ? 'success' : 'info', enter ? `已触发 · ${plainLabel(res.message)}` : res.message);
      } else if (!enter) {
        // Partial skips (maintenance / degraded read-lock) must never read as a clean rollback.
        pushToast('amber', `已退出场景，但部分项未回滚：${res.message}`);
      } else {
        const entered = res.message.startsWith(scene.name);
        pushToast('amber', entered ? `已触发，但上一场景部分项未回滚：${res.message}` : `场景未触发：${res.message}`);
      }
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="flex flex-col gap-6">
      <ViewHeader
        engrave="SCENE ENGINE · ROLLBACK · USER OVERRIDE FIRST"
        title="场景联动"
        desc="同一时间只运行一个场景；退出时逐项回滚到触发前的状态。你在场景运行中手动改过的项，以你的设置为准，不会被回滚覆盖。"
        right={maintenance.active ? <Chip tone="amber"><Lock className="h-3 w-3" />{locked ? '全局维护中 · 场景写入已暂停' : `维护中 · ${maintenance.targetLabel}`}</Chip> : undefined}
      />
      <div className="grid grid-cols-1 gap-6 lg:grid-cols-2">
        {snapshot.scenes.map((s) => <SceneCard key={s.id} scene={s} locked={locked} busy={busy} onRun={(enter) => void run(s, enter)} />)}
      </div>
    </div>
  );
}
