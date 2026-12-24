import type { FanChannel, FanCurveState } from '@unihub/shared';
import { ShieldCheck } from 'lucide-react';
import { Chip } from '../ui/Primitives';
import { smoothPath } from '../ui/Sparkline';
import { useElementWidth } from '../ui/useElementWidth';

const H = 150;
const PAD = { l: 30, r: 10, t: 10, b: 22 };
const T_MIN = 20;
const T_MAX = 100;
const PUMP_FLOOR = 20;

function CurveChart({ channel }: { channel: FanChannel }) {
  const [ref, W] = useElementWidth<HTMLDivElement>(420);
  const xOf = (t: number) => PAD.l + ((t - T_MIN) / (T_MAX - T_MIN)) * (W - PAD.l - PAD.r);
  const yOf = (d: number) => PAD.t + (1 - d / 100) * (H - PAD.t - PAD.b);
  const pts = channel.points.map((p) => ({ x: xOf(p.tempC), y: yOf(p.dutyPercent) }));
  const line = smoothPath(pts);
  return (
    <div ref={ref} className="w-full">
      <svg width={W} height={H} className="block overflow-visible" role="img" aria-label={`${channel.name} 风扇曲线`}>
        {channel.isPump && (
          <g>
            <rect x={PAD.l} y={yOf(PUMP_FLOOR)} width={W - PAD.l - PAD.r} height={yOf(0) - yOf(PUMP_FLOOR)} fill="var(--red)" opacity={0.08} />
            <line x1={PAD.l} x2={W - PAD.r} y1={yOf(PUMP_FLOOR)} y2={yOf(PUMP_FLOOR)} stroke="var(--red)" strokeDasharray="3 4" opacity={0.6} />
            <text x={W - PAD.r - 4} y={yOf(PUMP_FLOOR / 2) + 3} textAnchor="end" fontSize="10" fill="var(--red)">水泵 0% 禁区 · PUMP FLOOR</text>
          </g>
        )}
        {[0, 50, 100].map((d) => (
          <g key={d}>
            <line x1={PAD.l} x2={W - PAD.r} y1={yOf(d)} y2={yOf(d)} stroke="rgba(17,19,21,0.06)" />
            <text x={PAD.l - 6} y={yOf(d) + 3} textAnchor="end" fontSize="9.5" fill="var(--ink-3)" fontFamily="JetBrains Mono, monospace">{d}%</text>
          </g>
        ))}
        {[30, 50, 70, 90].map((t) => (
          <text key={t} x={xOf(t)} y={H - 6} textAnchor="middle" fontSize="9.5" fill="var(--ink-3)" fontFamily="JetBrains Mono, monospace">{t}°C</text>
        ))}
        <path d={line} fill="none" stroke="var(--ink)" strokeWidth={2} strokeLinecap="round" />
        {pts.map((p, i) => <circle key={i} cx={p.x} cy={p.y} r={3.5} fill="#fff" stroke="var(--ink)" strokeWidth={1.6} />)}
        <line x1={PAD.l} x2={W - PAD.r} y1={yOf(channel.currentDuty)} y2={yOf(channel.currentDuty)} stroke="var(--sage-deep)" strokeWidth={1} strokeDasharray="1 3" />
      </svg>
    </div>
  );
}

/** Tier 2 thermal channels: always read-only here; the six hard gates are surfaced, not bypassed. */
export function ThermalCurveModule({ state }: { state: FanCurveState }) {
  return (
    <div className="flex flex-col gap-4">
      <div className="flex flex-wrap items-center gap-2">
        <Chip tone="sage"><ShieldCheck className="h-3 w-3" />散热看门狗 {state.watchdogActive ? '运行中' : '未运行'} · {state.watchdogTimeoutSec}s WATCHDOG</Chip>
        <Chip>安全门禁 {state.safetyGatesPassed}/{state.safetyGatesTotal} · TIER 2 GATES</Chip>
        <Chip tone="amber">写入锁定 · HARDWARE AUTO</Chip>
      </div>
      <div className="grid gap-3 lg:grid-cols-2">
        {state.channels.map((ch) => (
          <div key={ch.id} className={`flex min-w-0 flex-col gap-2 rounded-2xl p-4 ${ch.isPump ? 'bg-[var(--red-tint)]/50' : 'bg-[var(--wash)]/70'}`}>
            <div className="flex items-baseline justify-between gap-2">
              <span className="truncate text-[13px] font-medium text-[var(--ink)]">{ch.name}</span>
              <span className="num shrink-0 text-[12px] text-[var(--ink-2)]">{ch.currentRpm.toLocaleString('en-US')} RPM · {ch.currentDuty}%</span>
            </div>
            <CurveChart channel={ch} />
          </div>
        ))}
      </div>
    </div>
  );
}
