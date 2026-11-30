import type { ReactNode } from 'react';

/** Grafiklerde ortak eksen/ızgara stili: geri planda kalan, ince. */
export const axisProps = {
  stroke: 'var(--chart-axis)',
  tick: { fill: 'var(--chart-axis)', fontSize: 11 },
  tickLine: false,
  axisLine: { stroke: 'var(--chart-grid)' },
} as const;

export const gridProps = { stroke: 'var(--chart-grid)', strokeDasharray: '0', vertical: false } as const;

interface TooltipRow { label: string; value: ReactNode; color?: string }

/** Recharts için özel tooltip kutusu. Değerler metin renginde, seri rengi yalnızca işaretçide. */
export function ChartTooltip({ active, title, rows }: { active?: boolean; title?: ReactNode; rows: TooltipRow[] }) {
  if (!active) return null;
  return (
    <div className="min-w-[150px] rounded-lg border border-ink-600 bg-ink-900/95 px-3 py-2 text-xs shadow-xl backdrop-blur">
      {title && <div className="mb-1.5 font-medium text-slate-200">{title}</div>}
      {rows.map((r) => (
        <div key={r.label} className="flex items-center justify-between gap-4 py-0.5">
          <span className="flex items-center gap-1.5 text-slate-400">
            {r.color && <span className="h-2 w-2 rounded-sm" style={{ background: r.color }} />}
            {r.label}
          </span>
          <span className="font-mono tabular-nums text-slate-100">{r.value}</span>
        </div>
      ))}
    </div>
  );
}

export function LegendItem({ color, label }: { color: string; label: string }) {
  return (
    <span className="inline-flex items-center gap-1.5 text-xs text-slate-400">
      <span className="h-2.5 w-2.5 rounded-sm" style={{ background: color }} /> {label}
    </span>
  );
}
