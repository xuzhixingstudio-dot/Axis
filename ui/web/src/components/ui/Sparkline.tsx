import { useId } from 'react';

interface SparklineProps {
  values: number[];
  /** Minimum vertical span in data units, so sensor noise never looks like a cliff. */
  minSpan?: number;
  stroke?: string;
  fillOpacity?: number;
  height?: number;
  className?: string;
  strokeWidth?: number;
}

/** Catmull-Rom → cubic Bézier path through normalised points. */
export function smoothPath(pts: { x: number; y: number }[]): string {
  if (!pts.length) return '';
  let d = `M${pts[0]!.x.toFixed(2)} ${pts[0]!.y.toFixed(2)}`;
  for (let i = 0; i < pts.length - 1; i++) {
    const p0 = pts[Math.max(0, i - 1)]!;
    const p1 = pts[i]!;
    const p2 = pts[i + 1]!;
    const p3 = pts[Math.min(pts.length - 1, i + 2)]!;
    const c1x = p1.x + (p2.x - p0.x) / 6;
    const c1y = p1.y + (p2.y - p0.y) / 6;
    const c2x = p2.x - (p3.x - p1.x) / 6;
    const c2y = p2.y - (p3.y - p1.y) / 6;
    d += ` C${c1x.toFixed(2)} ${c1y.toFixed(2)} ${c2x.toFixed(2)} ${c2y.toFixed(2)} ${p2.x.toFixed(2)} ${p2.y.toFixed(2)}`;
  }
  return d;
}

/**
 * Full-bleed waveform. The SVG stretches to 100% of its container width
 * (preserveAspectRatio none + non-scaling stroke) and the vertical axis
 * rescales to the data window with headroom, so the line always breathes.
 */
export function Sparkline({
  values, minSpan = 1, stroke = 'var(--ink)', fillOpacity = 0.1, height = 40, className = '', strokeWidth = 1.75
}: SparklineProps) {
  const gid = useId().replace(/:/g, '');
  const W = 100;
  const H = 40;
  if (values.length < 2) return <div style={{ height }} className={className} />;
  const lo0 = Math.min(...values);
  const hi0 = Math.max(...values);
  const span = Math.max(hi0 - lo0, minSpan);
  const mid = (hi0 + lo0) / 2;
  const lo = mid - span * 0.7;
  const hi = mid + span * 0.7;
  const pts = values.map((v, i) => ({
    x: (i / (values.length - 1)) * W,
    y: H - ((v - lo) / (hi - lo)) * H
  }));
  const line = smoothPath(pts);
  return (
    <svg
      viewBox={`0 0 ${W} ${H}`}
      preserveAspectRatio="none"
      className={`block w-full overflow-visible ${className}`}
      style={{ height }}
      aria-hidden
    >
      <defs>
        <linearGradient id={`sp-${gid}`} x1="0" y1="0" x2="0" y2="1">
          <stop offset="0%" stopColor={stroke} stopOpacity={fillOpacity} />
          <stop offset="100%" stopColor={stroke} stopOpacity={0} />
        </linearGradient>
      </defs>
      <path d={`${line} L${W} ${H} L0 ${H} Z`} fill={`url(#sp-${gid})`} />
      <path d={line} fill="none" stroke={stroke} strokeWidth={strokeWidth} vectorEffect="non-scaling-stroke" strokeLinejoin="round" strokeLinecap="round" />
    </svg>
  );
}
