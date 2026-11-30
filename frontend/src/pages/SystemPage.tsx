import { useEffect, useMemo, useState } from 'react';
import { Activity as ActivityIcon, Ban, Cpu, RefreshCw } from 'lucide-react';
import { api } from '../lib/api';
import { useAsync } from '../lib/hooks';
import { useRealtime } from '../lib/realtime';
import { fmtBytes, fmtDate } from '../lib/format';
import type { Activity, Job } from '../lib/types';
import { Badge, Card, EmptyState, KeyValue, Loading, PageHeader, ProgressBar, Tabs, useToast } from '../components/ui';
import { Terminal } from '../components/Terminal';

export default function SystemPage() {
  const toast = useToast();
  const { activity: live, jobs: liveJobs } = useRealtime();
  const [level, setLevel] = useState<'all' | 'WARN' | 'ERROR'>('all');
  const [category, setCategory] = useState('');
  const history = useAsync(() => api.activity({ take: 400, level: level === 'all' ? undefined : level, category: category || undefined }), [level, category]);
  const jobs = useAsync(() => api.jobs(), []);
  const info = useAsync(() => api.systemInfo(), []);

  useEffect(() => { const t = window.setInterval(() => jobs.reload(), 5000); return () => window.clearInterval(t); }, [jobs.reload]); // eslint-disable-line react-hooks/exhaustive-deps

  const lines = useMemo(() => {
    const map = new Map<number, Activity>();
    for (const a of history.data ?? []) map.set(a.id, a);
    for (const a of live) {
      if (level !== 'all' && a.level !== level) continue;
      if (category && a.category !== category) continue;
      map.set(a.id, a);
    }
    return [...map.values()].sort((a, b) => b.id - a.id).slice(0, 500);
  }, [history.data, live, level, category]);

  const allJobs = useMemo(() => {
    const map = new Map<string, Job>();
    for (const j of jobs.data ?? []) map.set(j.id, j);
    for (const j of Object.values(liveJobs)) map.set(j.id, j);
    return [...map.values()].sort((a, b) => b.startedAt.localeCompare(a.startedAt)).slice(0, 30);
  }, [jobs.data, liveJobs]);

  const categories = ['evidence', 'analysis', 'integrity', 'logs', 'case', 'report', 'challenge', 'api', 'seed'];
  const i = info.data;

  return (
    <div className="space-y-6">
      <PageHeader icon={<ActivityIcon size={20} />} title="İşlem Günlükleri & Sistem" />

      <Card title="İşlem günlüğü" bodyClass="p-0" actions={
        <>
          <Tabs value={level} onChange={setLevel} items={[{ id: 'all', label: 'Tümü' }, { id: 'WARN', label: 'Uyarı' }, { id: 'ERROR', label: 'Hata' }]} />
          <select className="input w-auto py-1.5" value={category} onChange={(e) => setCategory(e.target.value)}>
            <option value="">Tüm kategoriler</option>{categories.map((c) => <option key={c}>{c}</option>)}
          </select>
          <button className="btn-ghost px-2.5 py-1.5" onClick={history.reload} title="Yenile"><RefreshCw size={14} /></button>
        </>
      }>
        {history.loading && !history.data ? <Loading /> : <Terminal lines={lines} height="h-[420px]" title="operations.log" />}
      </Card>

      <div className="grid grid-cols-1 gap-6 xl:grid-cols-2">
        <Card title="Arka plan işleri" bodyClass="p-0">
          {allJobs.length === 0 ? <EmptyState title="İş yok" /> : (
            <ul className="max-h-[420px] divide-y divide-ink-700 overflow-y-auto">
              {allJobs.map((j) => (
                <li key={j.id} className="px-4 py-3">
                  <div className="flex items-center gap-2 text-sm">
                    <Badge tone={j.state === 'Running' ? 'blue' : j.state === 'Completed' ? 'teal' : j.state === 'Cancelled' ? 'slate' : 'red'}>{j.state}</Badge>
                    <span className="truncate text-slate-200">{j.description}</span>
                    <span className="ml-auto font-mono text-[11px] text-slate-600">{j.id}</span>
                    {j.state === 'Running' && <button className="text-slate-500 hover:text-alert-400" title="İptal et" onClick={() => api.cancelJob(j.id).then(() => toast('İptal isteği gönderildi', 'info')).catch((e) => toast(e.message, 'error'))}><Ban size={14} /></button>}
                  </div>
                  <div className="mt-2 flex items-center gap-3"><ProgressBar value={j.percent} tone={j.state === 'Failed' ? 'red' : 'teal'} /><span className="w-20 shrink-0 text-right font-mono text-[11px] text-slate-500">{j.processed}/{j.total}</span></div>
                  <div className="mt-1 flex justify-between text-[11px] text-slate-500"><span className="truncate">{j.message}</span><span className="shrink-0 font-mono">{fmtDate(j.startedAt).slice(11)}</span></div>
                </li>
              ))}
            </ul>
          )}
        </Card>

        <Card title="Çalışma zamanı" actions={<Cpu size={15} className="text-slate-500" />}>
          {!i ? <Loading /> : (
            <div className="space-y-4">
              <KeyValue items={[
                ['Runtime', i.runtime], ['İşletim sistemi', i.os], ['İşlemci', `${i.processors} mantıksal çekirdek`],
                ['Bellek (working set)', `${i.workingSetMb} MB`], ['Thread sayısı', i.threads], ['Başlangıç', fmtDate(i.startedAt)],
                ['Çalışma klasörü', <span className="break-all font-mono text-xs">{i.workspace.root}</span>], ['Klasör boyutu', fmtBytes(i.workspace.sizeBytes)],
              ]} />
              <div>
                <div className="label mb-2">Güvenlik ve eşzamanlılık sınırları</div>
                <div className="grid grid-cols-2 gap-2 text-xs">
                  {[
                    ['Maks. dosya boyutu', fmtBytes(i.limits.maxUploadBytes)], ['Paralel analiz', i.limits.maxParallelAnalyses],
                    ['Hex sayfa sınırı', `${i.limits.hexPageMaxBytes} B`], ['Olağan dışı saat', `${i.limits.offHoursStart}:00 – ${i.limits.offHoursEnd}:00`],
                    ['Brute-force eşiği', `${i.limits.bruteForceThreshold} / ${i.limits.bruteForceWindowMinutes} dk`], ['Tekrar eşiği', i.limits.repeatedEventThreshold],
                  ].map(([k, v]) => <div key={k as string} className="flex justify-between rounded border border-ink-700 px-2.5 py-1.5"><span className="text-slate-500">{k}</span><span className="font-mono text-slate-200">{v}</span></div>)}
                </div>
              </div>
              <div>
                <div className="label mb-2">Desteklenen dosya imzaları ({i.signatures.length})</div>
                <div className="flex max-h-40 flex-wrap gap-1 overflow-y-auto">
                  {i.signatures.map((s: any, idx: number) => <span key={idx} title={`${s.magic} @ ${s.offset}`} className="rounded border border-ink-600 px-1.5 py-0.5 text-[11px] text-slate-400">{s.name}</span>)}
                </div>
              </div>
            </div>
          )}
        </Card>
      </div>
    </div>
  );
}
