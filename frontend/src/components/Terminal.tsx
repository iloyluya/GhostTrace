import { useEffect, useRef } from 'react';
import type { Activity } from '../lib/types';
import { cx } from './ui';

/** İşlem günlüğünü terminal görünümünde gösterir (en yeni en altta). */
export function Terminal({ lines, height = 'h-72', title = 'ops.log — canlı akış' }: { lines: Activity[]; height?: string; title?: string }) {
  const ref = useRef<HTMLDivElement>(null);
  const ordered = [...lines].sort((a, b) => a.id - b.id);

  useEffect(() => {
    const el = ref.current;
    if (el) el.scrollTop = el.scrollHeight;
  }, [ordered.length]);

  return (
    <div className="overflow-hidden rounded-xl border border-ink-600/70 bg-[#04070d] shadow-inner">
      <div className="flex items-center gap-2 border-b border-ink-700 bg-ink-900 px-3 py-2">
        <span className="h-2.5 w-2.5 rounded-full bg-alert-500/70" />
        <span className="h-2.5 w-2.5 rounded-full bg-amber-400/70" />
        <span className="h-2.5 w-2.5 rounded-full bg-teal-400/70" />
        <span className="ml-2 font-mono text-[11px] text-slate-500">{title}</span>
      </div>
      <div ref={ref} className={cx('overflow-y-auto px-3 py-2 font-mono text-[11.5px] leading-[1.65]', height)}>
        {ordered.length === 0 && <div className="text-slate-600">$ bekleniyor…</div>}
        {ordered.map((l) => (
          <div key={l.id} className="flex gap-2 whitespace-pre-wrap break-all">
            <span className="shrink-0 text-slate-600">{new Date(l.timestamp).toISOString().slice(11, 19)}</span>
            <span className={cx('shrink-0 font-semibold',
              l.level === 'ERROR' ? 'text-alert-400' : l.level === 'WARN' ? 'text-amber-300' : 'text-teal-400')}>
              {l.level.padEnd(5)}
            </span>
            <span className="shrink-0 text-sky-400/80">[{l.category}]</span>
            <span className={cx(l.level === 'ERROR' ? 'text-alert-400' : 'text-slate-300')}>{l.message}</span>
          </div>
        ))}
        <div className="text-teal-400">$ <span className="inline-block h-3 w-1.5 translate-y-0.5 animate-pulse bg-teal-400" /></div>
      </div>
    </div>
  );
}
