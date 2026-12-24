import type { ReactNode } from 'react';

export function ViewHeader({ engrave, title, desc, right }: { engrave: string; title: string; desc?: string; right?: ReactNode }) {
  return (
    <div className="flex flex-wrap items-end justify-between gap-4">
      <div>
        <div className="engrave text-[var(--ink-3)]">{engrave}</div>
        <h1 className="mt-1 text-[26px] font-semibold tracking-[-0.03em] text-[var(--ink)]">{title}</h1>
        {desc && <p className="mt-1 max-w-[720px] text-[13px] leading-relaxed text-[var(--ink-3)]">{desc}</p>}
      </div>
      {right}
    </div>
  );
}
