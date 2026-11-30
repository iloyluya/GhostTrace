import { Briefcase } from 'lucide-react';
import type { CaseSummary } from '../lib/types';
import { statusLabel } from '../lib/format';

/** Modül sayfalarında çalışılacak vakayı seçer. */
export function CasePicker({ cases, value, onChange }: { cases: CaseSummary[]; value: number | null; onChange: (id: number) => void }) {
  return (
    <label className="flex min-w-[260px] items-center gap-2 rounded-lg border border-ink-600 bg-ink-900 px-3 py-1.5 text-sm focus-within:border-teal-500/60">
      <Briefcase size={15} className="shrink-0 text-teal-400" />
      <span className="sr-only">Vaka seç</span>
      <select
        className="w-full min-w-0 bg-transparent py-0.5 text-slate-100 outline-none"
        value={value ?? ''}
        onChange={(e) => onChange(Number(e.target.value))}
      >
        {cases.length === 0 && <option value="">Vaka yok</option>}
        {cases.map((c) => (
          <option key={c.id} value={c.id} className="bg-ink-900">
            {c.caseNumber} · {c.title.length > 42 ? c.title.slice(0, 40) + '…' : c.title} {c.isDemo ? '[ÖRNEK]' : ''} ({statusLabel[c.status]})
          </option>
        ))}
      </select>
    </label>
  );
}
