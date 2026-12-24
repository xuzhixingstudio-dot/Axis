import type { RuntimeStatus } from '@unihub/shared';
import { Segmented, StatusDot } from '../ui/Primitives';
import type { ViewId } from '../hub/HubContext';

interface TopBarProps {
  view: ViewId;
  onView: (v: ViewId) => void;
  runtime: RuntimeStatus;
  alertCount: number;
  onToggleCompetitive: () => void;
  onOpenMaintenance: () => void;
  onToggleHud: () => void;
}

export function BrandMark({ className = '' }: { className?: string }) {
  return (
    <svg viewBox="0 0 32 32" className={className} aria-hidden>
      <path d="M16 2.5 27.7 9.25v13.5L16 29.5 4.3 22.75V9.25Z" fill="none" stroke="currentColor" strokeWidth="2.2" strokeLinejoin="round" />
      <path d="M11 10.5v7.2a5 5 0 0 0 10 0v-7.2" fill="none" stroke="currentColor" strokeWidth="2.2" strokeLinecap="round" />
      <path d="M16 10.5v7" stroke="currentColor" strokeWidth="2.2" strokeLinecap="round" />
    </svg>
  );
}

const VIEWS: { value: ViewId; label: string }[] = [
  { value: 'desk', label: '桌面' },
  { value: 'av', label: '音频与显示' },
  { value: 'scenes', label: '场景' },
  { value: 'safety', label: '安全' }
];

/** Fixed-geometry function capsule: state only recolours the dot, never changes width. */
function FnPill({ label, on, dot, onClick, title }: { label: string; on: boolean; dot: string; onClick: () => void; title: string }) {
  return (
    <button
      type="button"
      aria-pressed={on}
      title={title}
      onClick={onClick}
      className={`inline-flex h-10 shrink-0 items-center gap-1.5 whitespace-nowrap rounded-full border px-3 text-[13px] xl:gap-2 xl:px-4 xl:text-[13.5px] font-medium transition-colors duration-200 cursor-pointer ${
        on ? 'border-transparent bg-[var(--ink)] text-[var(--bone)] shadow-[0_8px_20px_-12px_rgba(17,19,21,0.7)]' : 'border-[var(--line)] bg-white text-[var(--ink)] shadow-[var(--shadow-card)] hover:border-[var(--line-strong)]'
      }`}
    >
      <span className={`h-1.5 w-1.5 rounded-full transition-colors ${on ? dot : 'bg-[var(--ink-4)]'}`} />
      {label}
    </button>
  );
}

export function TopBar({ view, onView, runtime, alertCount, onToggleCompetitive, onOpenMaintenance, onToggleHud }: TopBarProps) {
  return (
    <header className="relative z-30 mx-auto grid h-[84px] w-full max-w-[1400px] shrink-0 grid-cols-[minmax(0,1fr)_auto_minmax(0,1fr)] items-center gap-4 px-6 xl:px-10">
      <div className="flex min-w-0 items-center gap-3.5">
        <div className="flex shrink-0 items-center gap-2.5">
          <BrandMark className="h-8 w-8 text-[var(--ink)]" />
          <span className="text-[21px] font-bold tracking-[-0.03em] text-[var(--ink)]">执一</span>
        </div>
        <span
          title={runtime.antiCheatCompliance.kernelDriverPolicy}
          className="inline-flex h-7 min-w-0 items-center gap-1.5 whitespace-nowrap rounded-full bg-[var(--sage-tint)] px-3 text-[12px] text-[var(--sage-deep)]"
        >
          <StatusDot className="bg-[var(--sage)]" />
          <span className="hidden xl:inline">反作弊合规 ·</span>
          <span className="mono text-[11px] tracking-[0.04em]">ZERO WINRING0</span>
        </span>
      </div>

      <nav className="relative rounded-full bg-white p-1 shadow-[var(--shadow-float)] ring-1 ring-[var(--line)]" aria-label="主视图">
        <Segmented
          ariaLabel="主视图"
          bare
          size="lg"
          value={view}
          onChange={onView}
          options={VIEWS.map((v) => ({
            value: v.value,
            label: (
              <span className="relative inline-flex items-center">
                {v.label}
                {v.value === 'safety' && alertCount > 0 && (
                  <span className="absolute -right-2.5 -top-1 h-2 w-2 rounded-full bg-[var(--red)] ring-2 ring-white" aria-label={`${alertCount} 项降级告警`} />
                )}
              </span>
            )
          }))}
        />
      </nav>

      <div className="flex min-w-0 items-center justify-end gap-2 xl:gap-2.5">
        <FnPill label="竞技零干扰" title="竞技零干扰模式 · 散热看门狗始终保持" on={runtime.competitiveMode} dot="bg-[var(--sage)]" onClick={onToggleCompetitive} />
        <FnPill label="固件维护" title="固件维护模式 · 按厂商或全局硬锁句柄" on={runtime.maintenance.active} dot="bg-[var(--amber)]" onClick={onOpenMaintenance} />
        <FnPill label="悬浮电量" title="非注入式桌面悬浮电量条" on={runtime.floatingHudVisible} dot="bg-[var(--sage)]" onClick={onToggleHud} />
      </div>
    </header>
  );
}
