import { useEffect, useMemo, useRef, useState } from 'react';
import { Bar, BarChart, Brush, CartesianGrid, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts';
import {
  Archive, ChevronDown, ChevronUp, Clock3, FileSearch, GitBranch, ScrollText, ShieldCheck, StickyNote,
} from 'lucide-react';
import { api, type TimelineFilter } from '../lib/api';
import { useAsync, useDebounced, useSelectedCase } from '../lib/hooks';
import { eventTypeLabel, flagLabel, fmtDate, fmtTime, SEVERITY_COLOR } from '../lib/format';
import type { Severity, TimelineEvent } from '../lib/types';
import { Badge, Card, cx, EmptyState, ErrorBox, KeyValue, Loading, PageHeader, SeverityBadge, Spinner, Tabs } from '../components/ui';
import { CasePicker } from '../components/CasePicker';
import { axisProps, ChartTooltip, gridProps, LegendItem } from '../components/charts';

const SOURCES = [
  { id: 'log', label: 'Log', icon: ScrollText },
  { id: 'evidence', label: 'Delil', icon: FileSearch },
  { id: 'archive', label: 'Arşiv girdisi', icon: Archive },
  { id: 'integrity', label: 'Bütünlük', icon: ShieldCheck },
  { id: 'note', label: 'Not', icon: StickyNote },
] as const;

const sourceIcon = (s: string) => SOURCES.find((x) => x.id === s)?.icon ?? Clock3;

export default function TimelinePage() {
  const { caseId, setCaseId, cases } = useSelectedCase();
  const [sources, setSources] = useState<string[]>(SOURCES.map((s) => s.id));
  const [minSeverity, setMinSeverity] = useState<string>('');
  const [scope, setScope] = useState<'significant' | 'all'>('significant');
  const [search, setSearch] = useState('');
  const [range, setRange] = useState<{ from?: string; to?: string }>({});
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const dSearch = useDebounced(search);
  const listRef = useRef<HTMLDivElement>(null);

  useEffect(() => { setRange({}); setSelectedId(null); }, [caseId]);

  // Histogram tüm aralık için, liste seçili aralık için ayrı istenir
  const baseFilter: TimelineFilter = { sources: sources.join(','), minSeverity: minSeverity || undefined, search: dSearch || undefined, scope, limit: 2000 };
  const overview = useAsync((s) => (caseId ? api.timeline(caseId, baseFilter, s) : Promise.resolve(null)), [caseId, JSON.stringify(baseFilter)]);
  const list = useAsync((s) => (caseId ? api.timeline(caseId, { ...baseFilter, ...range }, s) : Promise.resolve(null)), [caseId, JSON.stringify(baseFilter), range.from, range.to]);

  const events = list.data?.events ?? [];
  const selected = events.find((e) => e.id === selectedId) ?? null;
  const selectedIndex = selected ? events.indexOf(selected) : -1;

  const move = (delta: number) => {
    if (events.length === 0) return;
    const next = events[Math.max(0, Math.min(events.length - 1, (selectedIndex < 0 ? -1 : selectedIndex) + delta))];
    setSelectedId(next.id);
    document.getElementById(`tl-${next.id}`)?.scrollIntoView({ block: 'nearest', behavior: 'smooth' });
  };

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if ((e.target as HTMLElement)?.tagName === 'INPUT' || (e.target as HTMLElement)?.tagName === 'SELECT') return;
      if (e.key === 'ArrowDown' || e.key === 'j') { e.preventDefault(); move(1); }
      if (e.key === 'ArrowUp' || e.key === 'k') { e.preventDefault(); move(-1); }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  });

  const grouped = useMemo(() => {
    const g: { day: string; items: TimelineEvent[] }[] = [];
    for (const e of events) {
      const day = e.timestamp.slice(0, 10);
      if (g[g.length - 1]?.day !== day) g.push({ day, items: [] });
      g[g.length - 1].items.push(e);
    }
    return g;
  }, [events]);

  const hist = overview.data?.histogram ?? [];
  const histData = hist.map((b) => ({ ...b, other: b.count - b.critical, label: b.start }));

  return (
    <div className="space-y-6">
      <PageHeader icon={<Clock3 size={20} />} title="Timeline Reconstruction"
        actions={<CasePicker cases={cases} value={caseId} onChange={setCaseId} />} />

      <Card bodyClass="space-y-4">
        <div className="flex flex-wrap items-center gap-2">
          {SOURCES.map(({ id, label, icon: Icon }) => {
            const on = sources.includes(id);
            return (
              <button key={id} onClick={() => setSources((s) => (on ? s.filter((x) => x !== id) : [...s, id]))}
                className={cx('inline-flex items-center gap-1.5 rounded-lg border px-2.5 py-1.5 text-xs transition',
                  on ? 'border-teal-500/50 bg-teal-500/10 text-teal-200' : 'border-ink-600 text-slate-500 hover:text-slate-300')}>
                <Icon size={13} /> {label}
              </button>
            );
          })}
          <select className="input w-auto py-1.5" value={minSeverity} onChange={(e) => setMinSeverity(e.target.value)}>
            <option value="">Önem: tümü</option><option value="Low">≥ Düşük</option><option value="Medium">≥ Orta</option><option value="High">≥ Yüksek</option><option value="Critical">Kritik</option>
          </select>
          <Tabs value={scope} onChange={setScope} items={[{ id: 'significant', label: 'Önemli loglar' }, { id: 'all', label: 'Tüm loglar' }]} />
          <input className="input w-64 py-1.5" placeholder="Başlık/ayrıntıda ara…" value={search} onChange={(e) => setSearch(e.target.value)} />
          {(range.from || range.to) && <button className="btn-ghost py-1.5 text-xs" onClick={() => setRange({})}>Aralığı sıfırla</button>}
        </div>

        {overview.loading && !overview.data ? <Loading /> : hist.length > 0 && (
          <div>
            <div className="mb-1 flex flex-wrap items-center justify-between gap-2 text-xs text-slate-500">
              <span>Olay yoğunluğu · alttaki kaydırıcıyla zaman aralığı seçin</span>
              <div className="flex gap-3"><LegendItem color="var(--series-1)" label="Olay" /><LegendItem color="var(--status-critical)" label="Yüksek/Kritik" /></div>
            </div>
            <div className="h-44">
              <ResponsiveContainer>
                <BarChart data={histData} margin={{ top: 4, right: 8, left: -18, bottom: 0 }} barCategoryGap={1}>
                  <CartesianGrid {...gridProps} />
                  <XAxis dataKey="label" {...axisProps} tickFormatter={(v: string) => fmtDate(v, false).slice(5)} minTickGap={40} />
                  <YAxis {...axisProps} allowDecimals={false} />
                  <Tooltip cursor={{ fill: 'rgba(45,212,191,.06)' }} content={({ active, payload }) => {
                    const p = payload?.[0]?.payload;
                    return <ChartTooltip active={active} title={p && fmtDate(p.start, false)} rows={p ? [
                      { label: 'Olay', value: p.count, color: 'var(--series-1)' }, { label: 'Yüksek/Kritik', value: p.critical, color: 'var(--status-critical)' },
                    ] : []} />;
                  }} />
                  <Bar dataKey="other" stackId="a" fill="var(--series-1)" animationDuration={700} />
                  <Bar dataKey="critical" stackId="a" fill="var(--status-critical)" radius={[3, 3, 0, 0]} animationDuration={900} />
                  <Brush dataKey="label" height={20} stroke="#2dd4bf" fill="#080d18" travellerWidth={8} tickFormatter={(v: string) => fmtDate(v, false).slice(5)}
                    onChange={(r: { startIndex?: number; endIndex?: number }) => {
                      if (r.startIndex == null || r.endIndex == null) return;
                      const from = hist[r.startIndex]?.start;
                      const nextBucket = hist[r.endIndex + 1]?.start;
                      setRange(r.startIndex === 0 && r.endIndex === hist.length - 1 ? {} : { from, to: nextBucket ?? overview.data?.end ?? undefined });
                    }} />
                </BarChart>
              </ResponsiveContainer>
            </div>
          </div>
        )}
      </Card>

      <div className="grid grid-cols-1 gap-6 xl:grid-cols-[1fr,420px]">
        <Card title={list.data ? `${list.data.events.length} olay${list.data.totalBeforeLimit > list.data.events.length ? ` (toplam ${list.data.totalBeforeLimit}, ilk ${list.data.events.length})` : ''}` : 'Olaylar'}
 bodyClass="p-0"
          actions={<div className="flex gap-1"><button className="btn-ghost px-2 py-1" onClick={() => move(-1)}><ChevronUp size={14} /></button><button className="btn-ghost px-2 py-1" onClick={() => move(1)}><ChevronDown size={14} /></button></div>}>
          <ErrorBox error={list.error} />
          {list.loading && !list.data ? <Loading /> : events.length === 0 ? <EmptyState icon={<Clock3 size={28} />} title="Bu filtrelerle olay yok" /> : (
            <div ref={listRef} className={cx('max-h-[70vh] overflow-y-auto px-4 py-3 transition-opacity', list.loading && 'opacity-60')}>
              {grouped.map((g) => (
                <div key={g.day} className="mb-2">
                  <div className="sticky top-0 z-10 -mx-4 mb-2 border-b border-ink-700 bg-ink-850/95 px-4 py-1.5 font-mono text-xs text-teal-400 backdrop-blur">{g.day}</div>
                  <ol className="relative ml-3 border-l border-ink-600">
                    {g.items.map((e) => {
                      const Icon = sourceIcon(e.source);
                      const active = e.id === selectedId;
                      return (
                        <li key={e.id} id={`tl-${e.id}`} className="relative pl-6">
                          <span className="absolute -left-[7px] top-3 h-3.5 w-3.5 rounded-full border-2 border-ink-850" style={{ background: SEVERITY_COLOR[e.severity] }} />
                          <button onClick={() => setSelectedId(e.id)} className={cx('my-1 w-full rounded-lg border px-3 py-2 text-left transition',
                            active ? 'border-teal-500/60 bg-teal-500/10' : 'border-transparent hover:border-ink-600 hover:bg-ink-800/60')}>
                            <div className="flex items-center gap-2 text-xs">
                              <span className="font-mono text-slate-400">{fmtTime(e.timestamp)}</span>
                              <Icon size={12} className="text-slate-500" />
                              <span className="text-slate-500">{eventTypeLabel[e.type] ?? e.type}</span>
                              <span className="ml-auto"><SeverityBadge severity={e.severity} /></span>
                            </div>
                            <div className="mt-0.5 truncate text-sm text-slate-100">{e.title}</div>
                            {e.tags.length > 0 && <div className="mt-1 flex flex-wrap gap-1">{e.tags.slice(0, 4).map((t) => <Badge key={t}>{flagLabel[t] ?? t}</Badge>)}</div>}
                          </button>
                        </li>
                      );
                    })}
                  </ol>
                </div>
              ))}
            </div>
          )}
        </Card>

        <div className="xl:sticky xl:top-20 xl:self-start">
          {selected ? <EventPanel caseId={caseId!} event={selected} onSelect={(id) => { setSelectedId(id); document.getElementById(`tl-${id}`)?.scrollIntoView({ block: 'center', behavior: 'smooth' }); }} /> : (
            <Card><EmptyState icon={<GitBranch size={28} />} title="Bir olay seçin">Seçilen olayla aynı IP, kullanıcı, dosya adı veya zaman penceresini paylaşan deliller burada ilişkilendirilir.</EmptyState></Card>
          )}
        </div>
      </div>
    </div>
  );
}

function EventPanel({ caseId, event, onSelect }: { caseId: number; event: TimelineEvent; onSelect: (id: string) => void }) {
  const [windowMin, setWindowMin] = useState(30);
  const related = useAsync(() => api.related(caseId, event.id, windowMin), [caseId, event.id, windowMin]);
  return (
    <div className="space-y-4">
      <Card title="Olay ayrıntısı" subtitle={<span className="font-mono">{event.id}</span>}>
        <div className="mb-3 flex items-start justify-between gap-2">
          <div className="text-sm font-medium text-white">{event.title}</div>
          <SeverityBadge severity={event.severity as Severity} />
        </div>
        <KeyValue items={[
          ['Zaman (UTC)', <span className="font-mono">{fmtDate(event.timestamp)}</span>],
          ['Kaynak', event.source],
          ['Tür', eventTypeLabel[event.type] ?? event.type],
          ['IP', event.ip ? <span className="font-mono text-sky-300">{event.ip}</span> : '—'],
          ['Kullanıcı', event.user ?? '—'],
          ['Ayrıntı', <span className="break-all font-mono text-xs text-slate-300">{event.detail}</span>],
          ...(event.keywords.length ? [['Dosya adları', event.keywords.join(', ')] as [string, string]] : []),
        ]} />
      </Card>
      <Card title="İlişkili olaylar" actions={
        <select className="input w-auto py-1 text-xs" value={windowMin} onChange={(e) => setWindowMin(Number(e.target.value))}>
          {[5, 15, 30, 60, 240, 1440].map((m) => <option key={m} value={m}>±{m >= 60 ? `${m / 60} sa` : `${m} dk`}</option>)}
        </select>
      } bodyClass="p-2">
        {related.loading && !related.data ? <div className="flex justify-center py-6"><Spinner /></div> : !related.data?.length ? <EmptyState title="İlişkili olay bulunamadı" /> : (
          <ul className="max-h-[50vh] space-y-1 overflow-y-auto">
            {related.data.map((r) => (
              <li key={r.event.id}>
                <button onClick={() => onSelect(r.event.id)} className="w-full rounded-lg px-2.5 py-2 text-left transition hover:bg-ink-800">
                  <div className="flex items-center gap-2 text-xs">
                    <span className="font-mono text-slate-400">{fmtDate(r.event.timestamp).slice(5)}</span>
                    <span className="h-1.5 w-1.5 rounded-full" style={{ background: SEVERITY_COLOR[r.event.severity] }} />
                    <span className="ml-auto font-mono text-[10px] text-slate-600">skor {r.score}</span>
                  </div>
                  <div className="truncate text-sm text-slate-200">{r.event.title}</div>
                  <div className="mt-1 flex flex-wrap gap-1">{r.reasons.map((x) => <Badge key={x} tone="blue">{x}</Badge>)}</div>
                </button>
              </li>
            ))}
          </ul>
        )}
      </Card>
    </div>
  );
}
