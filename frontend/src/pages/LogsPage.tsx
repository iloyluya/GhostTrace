import { useEffect, useMemo, useRef, useState } from 'react';
import { Bar, BarChart, CartesianGrid, ReferenceArea, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts';
import { ChevronLeft, ChevronRight, Filter, ScrollText, Trash2, Upload, X } from 'lucide-react';
import { api, type LogFilter } from '../lib/api';
import { useAsync, useDebounced, useSelectedCase } from '../lib/hooks';
import { useRealtime } from '../lib/realtime';
import { eventTypeLabel, flagLabel, flagSeverity, fmtBytes, fmtDate, fmtNum } from '../lib/format';
import type { LogStats } from '../lib/types';
import { Badge, Card, ConfirmDialog, cx, EmptyState, ErrorBox, Loading, PageHeader, ProgressBar, SeverityBadge, StatCard, useToast } from '../components/ui';
import { CasePicker } from '../components/CasePicker';
import { axisProps, ChartTooltip, gridProps, LegendItem } from '../components/charts';
import { AlertOctagon, Globe2, KeyRound, ListTree } from 'lucide-react';

const EMPTY: LogFilter = { page: 1, pageSize: 50 };

const sevTone = (f: string) => ({ Critical: 'red', High: 'orange', Medium: 'amber', Low: 'teal', Info: 'slate' } as const)[flagSeverity(f)];

export default function LogsPage() {
  const toast = useToast();
  const { caseId, setCaseId, cases, selected } = useSelectedCase();
  const { revision } = useRealtime();
  const [filter, setFilter] = useState<LogFilter>(EMPTY);
  const [text, setText] = useState({ ip: '', user: '', search: '' });
  const dText = useDebounced(text);
  const [logFileId, setLogFileId] = useState<number | undefined>();
  const [format, setFormat] = useState('auto');
  const [year, setYear] = useState<string>('');
  const [uploadPct, setUploadPct] = useState<number | null>(null);
  const [deleting, setDeleting] = useState<number | null>(null);
  const fileRef = useRef<HTMLInputElement>(null);

  useEffect(() => { setFilter(EMPTY); setText({ ip: '', user: '', search: '' }); setLogFileId(undefined); }, [caseId]);

  const files = useAsync(() => (caseId ? api.logFiles(caseId) : Promise.resolve([])), [caseId]);
  const stats = useAsync(() => (caseId ? api.logStats(caseId, logFileId) : Promise.resolve(null)), [caseId, logFileId]);
  const query = { ...filter, ...dText, logFileId };
  const entries = useAsync((s) => (caseId ? api.logEntries(caseId, query, s) : Promise.resolve(null)), [caseId, JSON.stringify(query)]);

  useEffect(() => { if (revision > 0) { files.reload(); stats.reload(); } }, [revision]); // eslint-disable-line react-hooks/exhaustive-deps

  const upload = async (file: File) => {
    if (!caseId) return;
    setUploadPct(0);
    try {
      const r = await api.uploadLog(caseId, file, format, year ? Number(year) : undefined, setUploadPct);
      toast(`${r.fileName}: ${r.parsedLines} satır ayrıştırıldı (${r.format}), ${r.flaggedCount} işaretli`, 'success');
      files.reload(); stats.reload(); entries.reload();
    } catch (e) {
      toast((e as Error).message, 'error');
    } finally {
      setUploadPct(null);
    }
  };

  const set = (p: Partial<LogFilter>) => setFilter((f) => ({ ...f, ...p, page: p.page ?? 1 }));
  const activeFilters = [filter.eventType, filter.flag, filter.severity, filter.from, filter.to, text.ip, text.user, text.search, filter.flaggedOnly].filter(Boolean).length;
  const totalPages = entries.data ? Math.max(1, Math.ceil(entries.data.totalCount / (filter.pageSize ?? 50))) : 1;

  return (
    <div className="space-y-6">
      <PageHeader icon={<ScrollText size={20} />} title="Log Investigation"
        actions={<CasePicker cases={cases} value={caseId} onChange={setCaseId} />} />

      <Card title="Log yükle" actions={
        <div className="flex flex-wrap items-center gap-2">
          <select className="input w-auto py-1.5" value={format} onChange={(e) => setFormat(e.target.value)} title="Format">
            <option value="auto">Otomatik tespit</option><option value="linux">Linux syslog</option><option value="windows">Windows Event CSV</option>
            <option value="apache">Apache/Nginx</option><option value="generic">Genel ISO-8601</option>
          </select>
          <input className="input w-28 py-1.5" placeholder="Yıl (syslog)" value={year} onChange={(e) => setYear(e.target.value.replace(/\D/g, '').slice(0, 4))} />
          <button className="btn-primary" disabled={!caseId || uploadPct !== null || selected?.status === 'Archived'} onClick={() => fileRef.current?.click()}><Upload size={15} /> Dosya seç</button>
          <input ref={fileRef} type="file" hidden accept=".log,.txt,.csv,text/*" onChange={(e) => { const f = e.target.files?.[0]; if (f) upload(f); e.target.value = ''; }} />
        </div>
      }>
        {uploadPct !== null && <div className="mb-4"><ProgressBar value={uploadPct} /><div className="mt-1 text-xs text-slate-400">Yükleniyor %{uploadPct.toFixed(0)} — ardından sunucuda ayrıştırma ve anormallik analizi…</div></div>}
        {files.data && files.data.length > 0 ? (
          <div className="flex flex-wrap gap-2">
            <button onClick={() => setLogFileId(undefined)} className={cx('rounded-lg border px-3 py-2 text-left text-xs transition', !logFileId ? 'border-teal-500/50 bg-teal-500/10 text-teal-200' : 'border-ink-600 text-slate-400 hover:border-ink-500')}>
              <div className="font-medium">Tüm dosyalar</div><div className="text-slate-500">{files.data.reduce((s, f) => s + f.parsedLines, 0)} kayıt</div>
            </button>
            {files.data.map((f) => (
              <div key={f.id} className={cx('group flex items-start gap-2 rounded-lg border px-3 py-2 text-xs transition', logFileId === f.id ? 'border-teal-500/50 bg-teal-500/10' : 'border-ink-600 hover:border-ink-500')}>
                <button className="text-left" onClick={() => setLogFileId(f.id)}>
                  <div className="font-medium text-slate-200">{f.fileName}</div>
                  <div className="text-slate-500">{f.format} · {f.parsedLines}/{f.totalLines} satır · {fmtBytes(f.sizeBytes)} · {f.parseDurationMs.toFixed(0)} ms</div>
                  <div className="font-mono text-[10px] text-slate-600">sha256 {f.sha256.slice(0, 16)}…</div>
                </button>
                <button className="text-slate-600 opacity-0 transition group-hover:opacity-100 hover:text-alert-400" title="Sil" onClick={() => setDeleting(f.id)}><Trash2 size={13} /></button>
              </div>
            ))}
          </div>
        ) : <div className="text-sm text-slate-500">Bu vakada log dosyası yok. Örnek loglar için <a href="/challenges" className="text-teal-400">Challenge Mode</a> senaryolarına bakın.</div>}
      </Card>

      {stats.data && stats.data.total > 0 && <StatsSection s={stats.data} onFilter={(p) => { if (p.ip !== undefined) setText((t) => ({ ...t, ip: p.ip! })); set(p); }} />}

      <Card title="Log kayıtları" subtitle={entries.data ? `${fmtNum(entries.data.totalCount)} kayıt eşleşti` : undefined} bodyClass="p-0"
        actions={activeFilters > 0 && <button className="btn-ghost py-1.5 text-xs" onClick={() => { setFilter(EMPTY); setText({ ip: '', user: '', search: '' }); }}><X size={13} /> Filtreleri temizle ({activeFilters})</button>}>
        <div className="grid grid-cols-2 gap-2 border-b border-ink-700 p-4 md:grid-cols-4 xl:grid-cols-8">
          <input className="input py-1.5" type="datetime-local" title="Başlangıç (UTC)" value={filter.from?.slice(0, 16) ?? ''} onChange={(e) => set({ from: e.target.value ? e.target.value + ':00Z' : undefined })} />
          <input className="input py-1.5" type="datetime-local" title="Bitiş (UTC)" value={filter.to?.slice(0, 16) ?? ''} onChange={(e) => set({ to: e.target.value ? e.target.value + ':59Z' : undefined })} />
          <select className="input py-1.5" value={filter.eventType ?? ''} onChange={(e) => set({ eventType: e.target.value || undefined })}>
            <option value="">Olay türü (tümü)</option>
            {Object.entries(eventTypeLabel).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </select>
          <input className="input py-1.5 font-mono" placeholder="Kaynak IP" value={text.ip} onChange={(e) => { setText((t) => ({ ...t, ip: e.target.value })); set({}); }} />
          <input className="input py-1.5" placeholder="Kullanıcı adı" value={text.user} onChange={(e) => { setText((t) => ({ ...t, user: e.target.value })); set({}); }} />
          <select className="input py-1.5" value={filter.flag ?? ''} onChange={(e) => set({ flag: e.target.value || undefined })}>
            <option value="">Bayrak (tümü)</option>
            {Object.entries(flagLabel).filter(([k]) => !['EXT_MISMATCH', 'TAMPERED', 'EXECUTABLE'].includes(k)).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </select>
          <input className="input py-1.5" placeholder="Mesajda ara…" value={text.search} onChange={(e) => { setText((t) => ({ ...t, search: e.target.value })); set({}); }} />
          <label className="flex items-center gap-2 rounded-lg border border-ink-600 px-3 text-xs text-slate-300">
            <input type="checkbox" className="accent-teal-500" checked={!!filter.flaggedOnly} onChange={(e) => set({ flaggedOnly: e.target.checked })} />
            <Filter size={13} /> Sadece işaretli
          </label>
        </div>

        <ErrorBox error={entries.error} />
        {entries.loading && !entries.data ? <Loading /> : !entries.data || entries.data.items.length === 0 ? (
          <EmptyState icon={<ScrollText size={28} />} title="Kayıt yok">Filtreleri değiştirin veya log yükleyin.</EmptyState>
        ) : (
          <div className={cx('overflow-x-auto transition-opacity', entries.loading && 'opacity-60')}>
            <table className="w-full text-sm">
              <thead className="table-head"><tr><th>Zaman (UTC)</th><th>Olay</th><th>Kaynak IP</th><th>Kullanıcı</th><th>Mesaj</th><th>Bayraklar</th><th>Önem</th></tr></thead>
              <tbody>
                {entries.data.items.map((e) => (
                  <tr key={e.id} className={cx('table-row', e.severity === 'Critical' && 'bg-alert-500/[0.06]')}>
                    <td className="whitespace-nowrap font-mono text-xs text-slate-400">{fmtDate(e.timestamp)}<div className="text-[10px] text-slate-600">satır {e.lineNumber}</div></td>
                    <td className="whitespace-nowrap">
                      <div className="text-slate-200">{eventTypeLabel[e.eventType] ?? e.eventType}</div>
                      <div className="font-mono text-[11px] text-slate-500">{[e.eventCode, e.process, e.host].filter(Boolean).join(' · ')}</div>
                    </td>
                    <td>{e.sourceIp ? <button className="font-mono text-xs text-sky-300 hover:underline" onClick={() => { setText((t) => ({ ...t, ip: e.sourceIp! })); set({}); }}>{e.sourceIp}</button> : <span className="text-slate-600">—</span>}</td>
                    <td>{e.userName ? <button className="text-xs text-slate-200 hover:text-teal-300 hover:underline" onClick={() => { setText((t) => ({ ...t, user: e.userName! })); set({}); }}>{e.userName}</button> : <span className="text-slate-600">—</span>}</td>
                    <td className="max-w-[460px]"><div className="line-clamp-2 break-all font-mono text-xs text-slate-300" title={e.message}>{e.message}</div></td>
                    <td><div className="flex max-w-[220px] flex-wrap gap-1">{e.flags.map((f) => <Badge key={f} tone={sevTone(f)}>{flagLabel[f] ?? f}</Badge>)}</div></td>
                    <td><SeverityBadge severity={e.severity} /></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        {entries.data && entries.data.totalCount > 0 && (
          <div className="flex items-center justify-between border-t border-ink-700 px-4 py-3 text-xs text-slate-400">
            <span>Sayfa {filter.page} / {totalPages}</span>
            <div className="flex items-center gap-2">
              <select className="input w-auto py-1" value={filter.pageSize} onChange={(e) => set({ pageSize: Number(e.target.value) })}>{[25, 50, 100, 250].map((n) => <option key={n} value={n}>{n} / sayfa</option>)}</select>
              <button className="btn-ghost px-2 py-1" disabled={(filter.page ?? 1) <= 1} onClick={() => set({ page: (filter.page ?? 1) - 1 })}><ChevronLeft size={14} /></button>
              <button className="btn-ghost px-2 py-1" disabled={(filter.page ?? 1) >= totalPages} onClick={() => set({ page: (filter.page ?? 1) + 1 })}><ChevronRight size={14} /></button>
            </div>
          </div>
        )}
      </Card>

      <ConfirmDialog open={deleting !== null} onClose={() => setDeleting(null)} danger title="Log dosyasını sil" confirmLabel="Sil"
        message="Dosya ve ayrıştırılmış tüm kayıtları silinecek."
        onConfirm={async () => { await api.deleteLogFile(deleting!); toast('Log dosyası silindi', 'success'); setLogFileId(undefined); files.reload(); stats.reload(); entries.reload(); }} />
    </div>
  );
}

function StatsSection({ s, onFilter }: { s: LogStats; onFilter: (p: Partial<LogFilter> & { ip?: string }) => void }) {
  const offRanges = useMemo(() => {
    // Ardışık olağan dışı saatleri tek gölge bant olarak birleştir
    const ranges: [number, number][] = [];
    for (const h of s.byHour) {
      if (!h.offHours) continue;
      const last = ranges[ranges.length - 1];
      if (last && last[1] === h.hour - 1) last[1] = h.hour; else ranges.push([h.hour, h.hour]);
    }
    return ranges;
  }, [s]);
  const hourData = s.byHour.map((h) => ({ ...h, normal: h.count - h.flagged }));

  return (
    <div className="space-y-6">
      <div className="grid grid-cols-2 gap-4 xl:grid-cols-4">
        <StatCard label="Toplam olay" value={fmtNum(s.total)} icon={<ListTree size={18} />} accent="blue" hint={`${fmtDate(s.firstEvent, false)} → ${fmtDate(s.lastEvent, false)}`} />
        <StatCard label="İşaretli olay" value={fmtNum(s.flagged)} icon={<AlertOctagon size={18} />} accent="red" hint={`%${s.total ? ((s.flagged / s.total) * 100).toFixed(1) : 0} oran`} />
        <StatCard label="Başarısız giriş" value={fmtNum(s.failedLogins)} icon={<KeyRound size={18} />} accent="amber" />
        <StatCard label="Benzersiz IP / kullanıcı" value={`${s.uniqueIps} / ${s.uniqueUsers}`} icon={<Globe2 size={18} />} />
      </div>
      <div className="grid grid-cols-1 gap-6 xl:grid-cols-3">
        <Card className="xl:col-span-2" title="Saatlik dağılım (UTC)"
          actions={<div className="flex gap-3"><LegendItem color="var(--series-1)" label="Normal" /><LegendItem color="var(--status-critical)" label="İşaretli" /></div>}>
          <div className="h-60">
            <ResponsiveContainer>
              <BarChart data={hourData} margin={{ top: 6, right: 6, left: -16, bottom: 0 }} barCategoryGap={2}>
                <CartesianGrid {...gridProps} />
                {offRanges.map(([a, b]) => <ReferenceArea key={a} x1={a} x2={b} fill="#94a3b8" fillOpacity={0.1} ifOverflow="extendDomain" />)}
                <XAxis dataKey="hour" {...axisProps} tickFormatter={(h: number) => String(h).padStart(2, '0')} interval={1} />
                <YAxis {...axisProps} allowDecimals={false} />
                <Tooltip cursor={{ fill: 'rgba(45,212,191,.06)' }} content={({ active, payload }) => {
                  const p = payload?.[0]?.payload;
                  return <ChartTooltip active={active} title={p && `${String(p.hour).padStart(2, '0')}:00 – ${String(p.hour).padStart(2, '0')}:59${p.offHours ? ' · olağan dışı' : ''}`}
                    rows={p ? [{ label: 'Toplam', value: p.count }, { label: 'Normal', value: p.normal, color: 'var(--series-1)' }, { label: 'İşaretli', value: p.flagged, color: 'var(--status-critical)' }] : []} />;
                }} />
                <Bar dataKey="normal" stackId="a" fill="var(--series-1)" animationDuration={800} />
                <Bar dataKey="flagged" stackId="a" fill="var(--status-critical)" radius={[4, 4, 0, 0]} animationDuration={1000}
                  onClick={() => onFilter({ flaggedOnly: true })} cursor="pointer" />
              </BarChart>
            </ResponsiveContainer>
          </div>
        </Card>
        <Card title="Anormallik bayrakları">
          <ul className="space-y-1.5">
            {s.byFlag.length === 0 && <li className="text-sm text-slate-500">İşaretli olay yok.</li>}
            {s.byFlag.map((f) => (
              <li key={f.key}>
                <button className="flex w-full items-center justify-between rounded-md px-2 py-1.5 text-sm transition hover:bg-ink-800" onClick={() => onFilter({ flag: f.key })}>
                  <Badge tone={sevTone(f.key)}>{flagLabel[f.key] ?? f.key}</Badge>
                  <span className="font-mono tabular-nums text-slate-300">{f.count}</span>
                </button>
              </li>
            ))}
          </ul>
          <div className="label mb-2 mt-5">En aktif IP'ler</div>
          <ul className="space-y-1">
            {s.topIps.slice(0, 6).map((ip) => (
              <li key={ip.key}>
                <button className="group flex w-full items-center gap-2 text-left text-xs" onClick={() => onFilter({ ip: ip.key })}>
                  <span className="w-28 shrink-0 font-mono text-sky-300 group-hover:underline">{ip.key}</span>
                  <span className="h-1.5 flex-1 overflow-hidden rounded-full bg-ink-700"><span className="block h-full rounded-full bg-[var(--series-1)]" style={{ width: `${(ip.count / s.topIps[0].count) * 100}%` }} /></span>
                  <span className="w-8 text-right tabular-nums text-slate-400">{ip.count}</span>
                </button>
              </li>
            ))}
          </ul>
        </Card>
      </div>
    </div>
  );
}
