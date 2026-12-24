import { useId, type ReactNode } from 'react';
import { motion } from 'framer-motion';
import { GLIDE_SPRING } from '../../motion/springs';

export type Tone = 'light' | 'dark';

interface SegmentedOption<T extends string | number> {
  value: T;
  label: ReactNode;
  hint?: string;
}

interface SegmentedProps<T extends string | number> {
  options: SegmentedOption<T>[];
  value: T;
  onChange: (v: T) => void;
  tone?: Tone;
  disabled?: boolean;
  size?: 'sm' | 'md' | 'lg';
  stretch?: boolean;
  bare?: boolean;
  ariaLabel: string;
}

/** Pill segmented control with a damped layoutId glider. */
export function Segmented<T extends string | number>({
  options, value, onChange, tone = 'light', disabled, size = 'md', stretch, bare, ariaLabel
}: SegmentedProps<T>) {
  const id = useId();
  const dark = tone === 'dark';
  return (
    <div
      role="tablist"
      aria-label={ariaLabel}
      className={`relative inline-flex items-center rounded-full ${bare ? '' : 'p-[3px]'} ${stretch ? 'w-full' : ''} ${
        bare ? '' : dark ? 'bg-white/[0.06] border border-white/[0.06]' : 'bg-[var(--wash)] border border-[var(--line)]'
      } ${disabled ? 'opacity-50' : ''}`}
    >
      {options.map((opt) => {
        const active = opt.value === value;
        return (
          <button
            key={String(opt.value)}
            type="button"
            role="tab"
            aria-selected={active}
            title={opt.hint}
            disabled={disabled}
            onClick={() => !active && onChange(opt.value)}
            className={`relative z-0 whitespace-nowrap rounded-full font-medium transition-colors duration-200 ${
              stretch ? 'flex-1' : ''
            } ${size === 'sm' ? 'h-7 px-2.5 text-[12px]' : size === 'lg' ? 'h-10 px-4 xl:px-5 text-[14px]' : 'h-8 px-4 text-[13px]'} ${
              active
                ? dark ? 'text-[var(--ink)]' : 'text-[var(--bone)]'
                : dark ? 'text-[var(--titanium)] hover:text-[var(--bone)]' : 'text-[var(--ink-2)] hover:text-[var(--ink)]'
            } ${disabled ? 'cursor-not-allowed' : 'cursor-pointer'}`}
          >
            {active && (
              <motion.span
                layoutId={`seg-${id}`}
                transition={GLIDE_SPRING}
                className={`absolute inset-0 -z-10 rounded-full ${
                  dark ? 'bg-[var(--bone)]' : 'bg-[var(--ink)] shadow-[0_4px_12px_-6px_rgba(17,19,21,0.6)]'
                }`}
              />
            )}
            {opt.label}
          </button>
        );
      })}
    </div>
  );
}

interface PillProps {
  children: ReactNode;
  onClick?: () => void;
  tone?: Tone;
  active?: boolean;
  disabled?: boolean;
  title?: string;
  className?: string;
  ariaPressed?: boolean;
}

export function Pill({ children, onClick, tone = 'light', active, disabled, title, className = '', ariaPressed }: PillProps) {
  const dark = tone === 'dark';
  const base = dark
    ? active
      ? 'bg-[var(--bone)] text-[var(--ink)] border-transparent'
      : 'bg-transparent text-[#C9CDD3] border-white/[0.14] hover:border-white/30 hover:text-[var(--bone)]'
    : active
      ? 'bg-[var(--ink)] text-[var(--bone)] border-transparent'
      : 'bg-white text-[var(--ink)] border-[var(--line-strong)] hover:border-[rgba(17,18,20,0.22)]';
  return (
    <button
      type="button"
      title={title}
      aria-pressed={ariaPressed}
      disabled={disabled}
      onClick={onClick}
      className={`inline-flex items-center justify-center gap-1.5 whitespace-nowrap rounded-full border h-8 px-3.5 text-[13px] font-medium transition-[background,border-color,color,transform] duration-150 active:scale-[0.97] disabled:cursor-not-allowed disabled:opacity-40 cursor-pointer ${base} ${className}`}
    >
      {children}
    </button>
  );
}

interface SwitchProps {
  checked: boolean;
  onChange: (v: boolean) => void;
  disabled?: boolean;
  label: string;
  tone?: Tone;
}

export function Switch({ checked, onChange, disabled, label, tone = 'light' }: SwitchProps) {
  return (
    <button
      type="button"
      role="switch"
      aria-checked={checked}
      aria-label={label}
      disabled={disabled}
      onClick={() => onChange(!checked)}
      className={`relative inline-flex h-[22px] w-[38px] shrink-0 items-center rounded-full border transition-colors duration-200 disabled:cursor-not-allowed disabled:opacity-40 cursor-pointer ${
        checked
          ? 'bg-[var(--sage-deep)] border-transparent'
          : tone === 'dark' ? 'bg-white/[0.08] border-white/[0.1]' : 'bg-[var(--wash-2)] border-[var(--line)]'
      }`}
    >
      <motion.span
        layout
        transition={GLIDE_SPRING}
        className={`h-[16px] w-[16px] rounded-full shadow-[0_1px_3px_rgba(0,0,0,0.25)] ${
          checked ? 'ml-[18px] bg-white' : tone === 'dark' ? 'ml-[2px] bg-[var(--titanium)]' : 'ml-[2px] bg-[var(--ink)]'
        }`}
      />
    </button>
  );
}

export function SectionLabel({ children, right, tone = 'light' }: { children: ReactNode; right?: ReactNode; tone?: Tone }) {
  return (
    <div className="flex items-center justify-between gap-3">
      <span className={`text-[12.5px] tracking-[0.01em] ${tone === 'dark' ? 'text-[var(--titanium)]' : 'text-[var(--ink-3)]'}`}>
        {children}
      </span>
      {right}
    </div>
  );
}

type ChipTone = 'neutral' | 'sage' | 'amber' | 'red' | 'dark';
const CHIP_TONES: Record<ChipTone, string> = {
  neutral: 'bg-[var(--wash)] text-[var(--ink-2)] border-[var(--line)]',
  sage: 'bg-[var(--sage-tint)] text-[var(--sage-deep)] border-[rgba(21,128,91,0.14)]',
  amber: 'bg-[var(--amber-tint)] text-[#9A5405] border-[rgba(217,119,6,0.2)]',
  red: 'bg-[var(--red-tint)] text-[#B42318] border-[rgba(220,38,38,0.22)]',
  dark: 'bg-white/[0.05] text-[var(--titanium)] border-white/[0.1]'
};

/** Small engraved chip for English engineering inscriptions. */
export function Chip({ children, tone = 'neutral', className = '' }: { children: ReactNode; tone?: ChipTone; className?: string }) {
  return (
    <span className={`engrave inline-flex items-center gap-1.5 whitespace-nowrap rounded-full border px-2.5 py-[3px] ${CHIP_TONES[tone]} ${className}`}>
      {children}
    </span>
  );
}

export function StatusDot({ className, pulse }: { className: string; pulse?: boolean }) {
  return (
    <span className="relative inline-flex h-2 w-2 shrink-0">
      {pulse && <span className={`absolute inset-0 rounded-full opacity-40 animate-ping ${className}`} />}
      <span className={`relative inline-flex h-2 w-2 rounded-full ${className}`} />
    </span>
  );
}

/** Battery capsule: “▮ 78%”. */
export function BatteryPill({ percent, charging, tone = 'light' }: { percent: number; charging?: boolean; tone?: Tone }) {
  const low = percent <= 20;
  const fill = low ? 'var(--red)' : percent <= 40 ? 'var(--amber)' : 'var(--sage)';
  return (
    <span
      className={`num inline-flex items-center gap-1.5 whitespace-nowrap rounded-full border h-7 px-2.5 text-[12px] font-medium ${
        tone === 'dark' ? 'border-white/[0.1] bg-white/[0.05] text-[var(--sage)]' : 'border-[var(--line-strong)] bg-white text-[var(--ink-2)]'
      }`}
    >
      <span className={`relative inline-flex h-[9px] w-[17px] items-center rounded-[2.5px] border p-[1px] ${tone === 'dark' ? 'border-[var(--sage)]/70' : 'border-[var(--ink-3)]'}`}>
        <span className="h-full rounded-[1px]" style={{ width: `${Math.max(8, percent)}%`, background: fill }} />
      </span>
      {percent}%{charging ? ' ⚡︎' : ''}
    </span>
  );
}
