import type { ComponentType } from 'react';
import type { DeviceCategory } from '@unihub/shared';

/**
 * Logo-free matte silhouettes, drawn for the charcoal island.
 * Purely categorical: one per DeviceCategory, never per brand.
 */
function Defs() {
  return (
    <defs>
      <linearGradient id="sil-body" x1="0" y1="0" x2="1" y2="1">
        <stop offset="0%" stopColor="#2A2E33" />
        <stop offset="55%" stopColor="#16181B" />
        <stop offset="100%" stopColor="#0B0C0E" />
      </linearGradient>
      <linearGradient id="sil-sheen" x1="0" y1="0" x2="0" y2="1">
        <stop offset="0%" stopColor="#FFFFFF" stopOpacity="0.16" />
        <stop offset="40%" stopColor="#FFFFFF" stopOpacity="0.02" />
        <stop offset="100%" stopColor="#FFFFFF" stopOpacity="0" />
      </linearGradient>
      <radialGradient id="sil-shadow" cx="0.5" cy="0.5" r="0.5">
        <stop offset="0%" stopColor="#000" stopOpacity="0.55" />
        <stop offset="100%" stopColor="#000" stopOpacity="0" />
      </radialGradient>
    </defs>
  );
}

const edge = { stroke: 'rgba(255,255,255,0.09)', strokeWidth: 1 };
const seam = { stroke: 'rgba(0,0,0,0.65)', strokeWidth: 1.4, fill: 'none' };
const hi = { stroke: 'rgba(255,255,255,0.08)', strokeWidth: 1, fill: 'none' };

function Pointer() {
  return (
    <g>
      <ellipse cx="100" cy="246" rx="64" ry="10" fill="url(#sil-shadow)" />
      <path d="M100 14 C 140 14 162 46 164 98 C 166 150 160 196 142 220 C 128 238 72 238 58 220 C 40 196 34 150 36 98 C 38 46 60 14 100 14 Z" fill="url(#sil-body)" {...edge} />
      <path d="M100 14 C 140 14 162 46 164 98 C 166 150 160 196 142 220 C 128 238 72 238 58 220 C 40 196 34 150 36 98 C 38 46 60 14 100 14 Z" fill="url(#sil-sheen)" />
      <path d="M100 16 L100 98" {...seam} />
      <path d="M40 104 C 70 112 130 112 160 104" {...seam} />
      <rect x="92" y="38" width="16" height="36" rx="8" fill="#0A0B0C" stroke="rgba(255,255,255,0.1)" />
      <path d="M95 46 H105 M95 52 H105 M95 58 H105 M95 64 H105" stroke="rgba(255,255,255,0.07)" />
      <path d="M37 116 C 34 128 34 140 36 150" stroke="rgba(255,255,255,0.12)" strokeWidth="3" strokeLinecap="round" fill="none" />
      <path d="M58 40 C 70 24 86 18 98 17" {...hi} />
    </g>
  );
}

function Headphones() {
  return (
    <g>
      <ellipse cx="100" cy="240" rx="70" ry="9" fill="url(#sil-shadow)" />
      <path d="M38 140 C 32 60 70 26 100 26 C 130 26 168 60 162 140" fill="none" stroke="#1E2125" strokeWidth="14" strokeLinecap="round" />
      <path d="M44 128 C 42 70 72 36 100 36 C 128 36 158 70 156 128" fill="none" stroke="rgba(255,255,255,0.07)" strokeWidth="1" />
      <rect x="22" y="118" width="48" height="96" rx="22" fill="url(#sil-body)" {...edge} />
      <rect x="130" y="118" width="48" height="96" rx="22" fill="url(#sil-body)" {...edge} />
      <rect x="22" y="118" width="48" height="96" rx="22" fill="url(#sil-sheen)" />
      <rect x="130" y="118" width="48" height="96" rx="22" fill="url(#sil-sheen)" />
      <path d="M62 132 V200 M138 132 V200" stroke="rgba(0,0,0,0.6)" strokeWidth="2" />
    </g>
  );
}

function Monitor() {
  return (
    <g>
      <ellipse cx="100" cy="236" rx="60" ry="8" fill="url(#sil-shadow)" />
      <rect x="8" y="40" width="184" height="114" rx="8" fill="url(#sil-body)" {...edge} />
      <rect x="15" y="47" width="170" height="96" rx="3" fill="#07080A" />
      <rect x="15" y="47" width="170" height="96" rx="3" fill="url(#sil-sheen)" opacity="0.6" />
      <path d="M92 154 L86 214 H114 L108 154 Z" fill="#17191C" {...edge} />
      <rect x="58" y="214" width="84" height="10" rx="5" fill="url(#sil-body)" {...edge} />
    </g>
  );
}

function Gpu() {
  return (
    <g>
      <ellipse cx="100" cy="226" rx="84" ry="9" fill="url(#sil-shadow)" />
      <rect x="4" y="66" width="192" height="120" rx="12" fill="url(#sil-body)" {...edge} />
      <rect x="4" y="66" width="192" height="120" rx="12" fill="url(#sil-sheen)" />
      {[46, 100, 154].map((cx) => (
        <g key={cx}>
          <circle cx={cx} cy="126" r="25" fill="#0A0B0D" stroke="rgba(255,255,255,0.08)" />
          <circle cx={cx} cy="126" r="6" fill="#1D2024" />
          <path d={`M${cx} 101 A25 25 0 0 1 ${cx + 25} 126`} stroke="rgba(255,255,255,0.06)" fill="none" />
        </g>
      ))}
      <rect x="36" y="186" width="70" height="8" rx="2" fill="#1A1C1F" />
    </g>
  );
}

function Board() {
  return (
    <g>
      <ellipse cx="100" cy="230" rx="78" ry="9" fill="url(#sil-shadow)" />
      <rect x="18" y="24" width="164" height="192" rx="10" fill="url(#sil-body)" {...edge} />
      <rect x="18" y="24" width="164" height="192" rx="10" fill="url(#sil-sheen)" />
      <rect x="66" y="58" width="68" height="68" rx="6" fill="#0B0C0E" stroke="rgba(255,255,255,0.12)" />
      <rect x="80" y="72" width="40" height="40" rx="3" fill="#1B1E22" />
      {[146, 156, 166, 176].map((x) => <rect key={x} x={x - 4} y="40" width="5" height="96" rx="2" fill="#0D0E10" />)}
      <rect x="34" y="150" width="132" height="10" rx="2" fill="#0D0E10" />
      <rect x="34" y="174" width="132" height="10" rx="2" fill="#0D0E10" />
    </g>
  );
}

function Gamepad() {
  return (
    <g>
      <ellipse cx="100" cy="210" rx="82" ry="9" fill="url(#sil-shadow)" />
      <path d="M50 70 H150 C 176 70 192 96 196 140 C 200 182 184 196 168 190 C 152 184 142 158 128 154 H72 C 58 158 48 184 32 190 C 16 196 0 182 4 140 C 8 96 24 70 50 70 Z" fill="url(#sil-body)" {...edge} />
      <path d="M50 70 H150 C 176 70 192 96 196 140 C 200 182 184 196 168 190 C 152 184 142 158 128 154 H72 C 58 158 48 184 32 190 C 16 196 0 182 4 140 C 8 96 24 70 50 70 Z" fill="url(#sil-sheen)" />
      <circle cx="74" cy="134" r="15" fill="#0A0B0D" stroke="rgba(255,255,255,0.1)" />
      <circle cx="126" cy="134" r="15" fill="#0A0B0D" stroke="rgba(255,255,255,0.1)" />
      <path d="M40 100 h18 M49 91 v18" stroke="rgba(255,255,255,0.18)" strokeWidth="5" strokeLinecap="round" />
      {[[152, 92], [166, 104], [152, 116], [138, 104]].map(([x, y]) => <circle key={`${x}-${y}`} cx={x} cy={y} r="5" fill="#0C0D0F" stroke="rgba(255,255,255,0.12)" />)}
      <rect x="78" y="82" width="44" height="22" rx="6" fill="#0C0D10" stroke="rgba(255,255,255,0.06)" />
    </g>
  );
}

function Session() {
  return (
    <g>
      <ellipse cx="100" cy="226" rx="72" ry="9" fill="url(#sil-shadow)" />
      <rect x="40" y="30" width="120" height="186" rx="16" fill="url(#sil-body)" {...edge} />
      <rect x="40" y="30" width="120" height="186" rx="16" fill="url(#sil-sheen)" />
      <circle cx="100" cy="150" r="40" fill="#0A0B0D" stroke="rgba(255,255,255,0.1)" />
      <circle cx="100" cy="150" r="16" fill="#1A1D21" />
      <circle cx="100" cy="72" r="16" fill="#0A0B0D" stroke="rgba(255,255,255,0.1)" />
    </g>
  );
}

const SHAPES: Record<DeviceCategory, ComponentType> = {
  pointer: Pointer,
  audio: Headphones,
  display: Monitor,
  gpu: Gpu,
  system: Board,
  controller: Gamepad,
  session: Session
};

export function DeviceSilhouette({ category, className = '' }: { category: DeviceCategory; className?: string }) {
  const Shape = SHAPES[category];
  return (
    <svg viewBox="0 0 200 256" className={className} aria-hidden>
      <Defs />
      <Shape />
    </svg>
  );
}
