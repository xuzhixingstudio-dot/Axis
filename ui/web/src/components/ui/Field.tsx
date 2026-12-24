import type { ReactNode } from 'react';
import { Switch } from './Primitives';

interface FieldProps {
  label: string;
  engrave?: string;
  value?: ReactNode;
  children?: ReactNode;
  className?: string;
}

/** Labelled control row: 中文标签 + ENGRAVING · value on the right, control beneath. */
export function Field({ label, engrave, value, children, className = '' }: FieldProps) {
  return (
    <div className={`flex flex-col gap-2.5 ${className}`}>
      <div className="flex items-baseline justify-between gap-3">
        <span className="text-[13px] text-[var(--ink)]">
          {label}
          {engrave && <span className="engrave ml-2 text-[var(--ink-3)]">{engrave}</span>}
        </span>
        {value !== undefined && <span className="num text-[13px] font-semibold text-[var(--ink)]">{value}</span>}
      </div>
      {children}
    </div>
  );
}

interface ToggleRowProps {
  label: string;
  engrave?: string;
  hint?: string;
  checked: boolean;
  disabled?: boolean;
  onChange: (v: boolean) => void;
}

export function ToggleRow({ label, engrave, hint, checked, disabled, onChange }: ToggleRowProps) {
  return (
    <div className="flex items-center justify-between gap-4 rounded-2xl bg-[var(--wash)]/70 px-3.5 py-2.5">
      <div className="min-w-0">
        <div className="text-[13px] text-[var(--ink)]">
          {label}
          {engrave && <span className="engrave ml-2 text-[var(--ink-3)]">{engrave}</span>}
        </div>
        {hint && <div className="mt-0.5 text-[11.5px] text-[var(--ink-3)]">{hint}</div>}
      </div>
      <Switch checked={checked} disabled={disabled} onChange={onChange} label={label} />
    </div>
  );
}

/** Big tabular readout used inside light cards. */
export function Readout({ value, unit, caption }: { value: ReactNode; unit?: string; caption?: ReactNode }) {
  return (
    <div className="flex flex-col">
      <div className="flex items-baseline gap-1.5">
        <span className="num text-[34px] font-semibold leading-none tracking-[-0.03em] text-[var(--ink)]">{value}</span>
        {unit && <span className="text-[13px] text-[var(--ink-3)]">{unit}</span>}
      </div>
      {caption && <div className="mt-1.5 text-[12px] text-[var(--ink-3)]">{caption}</div>}
    </div>
  );
}
