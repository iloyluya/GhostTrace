import { useEffect, useMemo, useRef } from 'react';
import { Link } from 'react-router-dom';
import { Area, AreaChart, Bar, BarChart, CartesianGrid, Cell, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts';
import { AlertOctagon, FolderOpen, Gauge, HardDrive, ShieldCheck } from 'lucide-react';
import { api } from '../lib/api';
import { useAsync } from '../lib/hooks';
import { useRealtime } from '../lib/realtime';
import { fmtBytes, fmtNum, fmtRelative, flagLabel, flagSeverity, priorityLabel, SEVERITY_COLOR, SERIES, statusLabel } from '../lib/format';
import type { Activity } from '../lib/types';
import { Badge, Card, DemoBadge, EmptyState, ErrorBox, Loading, PageHeader, StatCard } from '../components/ui';
import { Terminal } from '../components/Terminal';
import { axisProps, ChartTooltip, gridProps, LegendItem } from '../components/charts';

export default function DashboardPage() {
  const { revision, activity: live } = useRealtime();
  const { data, error, loading, reload } = useAsync((s) => api.dashboard(s), []);

  useEffect(() => { if (revision > 0) reload(); }, [revision, reload]);

  // Grafikler yalnızca ilk yüklemede animasyonlu; canlı yenilemelerde yeniden çizim animasyonu yok
  const firstLoad = useRef(true);
  useEffect(() => { if (data) firstLoad.current = false; }, [data]);
  const animate = firstLoad.current;

  // Sunucudan gelen son kayıtlar + SignalR ile gelen canlı kayıtlar (kimliğe göre tekilleştirilir)
  const terminalLines = useMemo(() => {
    const map = new Map<number, Activity>();
    for (const a of data?.activity ?? []) map.set(a.id, a);
    for (const a of live) map.set(a.id, a);
    return [...map.values()].sort((a, b) => b.id - a.id).slice(0, 60);
  }, [data, live]);

  if (loading && !data) return <Loading />;
  if (error && !data) return <ErrorBox error={error} />;
  if (!data) return null;
  const t = data.totals;

  return (
    <div className="space-y-6">
      <PageHeader
        icon={<Gauge size={20} />}
        title="Investigation Dashboard"
        actions={<Link to="/cases" className="btn-primary"><FolderOpen size={16} /> Yeni soruşturma</Link>}
      />

      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">
        <StatCard label="Toplam soruşturma" value={fmtNum(t.totalCases)} icon={<FolderOpen size={18} />}
          hint={<>{t.activeCases} aktif · {t.archivedCases} arşiv{t.demoCases > 0 && <> · {t.demoCases} örnek</>}</>} />
        <StatCard label="Analiz edilen dosya" value={fmtNum(t.analyzedFiles)} icon={<HardDrive size={18} />} accent="blue"
          hint={<>{fmtBytes(t.bytesAnalyzed)} tarandı{t.pendingAnalyses > 0 && <> · {t.pendingAnalyses} kuyrukta</>}</>} />
        <StatCard label="Doğrulanan delil" value={<>{fmtNum(t.verifiedEvidence)}<span className="text-lg text-slate-500">/{t.evidenceCount}</span></>}
          icon={<ShieldCheck size={18} />} hint={t.tamperedEvidence > 0 ? <span className="text-alert-400">{t.tamperedEvidence} delilde bütünlük sorunu</span> : undefined} />
        <StatCard label="Tespit edilen anormallik" value={fmtNum(t.anomalies)} icon={<AlertOctagon size={18} />} accent="red"
          hint={`${fmtNum(t.logEntries)} log kaydı · ${t.logFiles} dosya`} />
      </div>

      <div className="grid grid-cols-1 gap-6 xl:grid-cols-3">
        <Card className="xl:col-span-2" title="Olay istatistikleri"
          actions={<div className="flex gap-3"><LegendItem color="var(--series-1)" label="Tüm olaylar" /><LegendItem color="var(--status-critical)" label="İşaretli" /></div>}>
          {data.eventsByDay.length === 0 ? <EmptyState title="Henüz log yüklenmedi" /> : (
            <div className="h-64">
              <ResponsiveContainer>
                <AreaChart data={data.eventsByDay} margin={{ top: 8, right: 8, left: -16, bottom: 0 }}>
                  <defs>
                    <linearGradient id="gAll" x1="0" y1="0" x2="0" y2="1">
                      <stop offset="0%" stopColor="var(--series-1)" stopOpacity={0.35} />
                      <stop offset="100%" stopColor="var(--series-1)" stopOpacity={0} />
                    </linearGradient>
                    <linearGradient id="gFlag" x1="0" y1="0" x2="0" y2="1">
                      <stop offset="0%" stopColor="var(--status-critical)" stopOpacity={0.35} />
                      <stop offset="100%" stopColor="var(--status-critical)" stopOpacity={0} />
                    </linearGradient>
                  </defs>
                  <CartesianGrid {...gridProps} />
                  <XAxis dataKey="day" {...axisProps} tickFormatter={(d: string) => d.slice(5)} />
                  <YAxis {...axisProps} allowDecimals={false} />
                  <Tooltip cursor={{ stroke: 'var(--chart-axis)', strokeDasharray: '3 3' }} content={({ active, payload, label }) => (
                    <ChartTooltip active={active} title={label} rows={[
                      { label: 'Tüm olaylar', value: payload?.[0]?.payload.count, color: 'var(--series-1)' },
                      { label: 'İşaretli', value: payload?.[0]?.payload.flagged, color: 'var(--status-critical)' },
                    ]} />
                  )} />
                  <Area type="monotone" dataKey="count" stroke="var(--series-1)" strokeWidth={2} fill="url(#gAll)" activeDot={{ r: 4 }} isAnimationActive={animate} animationDuration={900} />
                  <Area type="monotone" dataKey="flagged" stroke="var(--status-critical)" strokeWidth={2} fill="url(#gFlag)" activeDot={{ r: 4 }} isAnimationActive={animate} animationDuration={1100} />
                </AreaChart>
              </ResponsiveContainer>
            </div>
          )}
        </Card>

        <Card title="Anormallik türleri">
          {data.anomaliesByType.length === 0 ? <EmptyState title="Anormallik yok" /> : (
            <div style={{ height: Math.max(180, data.anomaliesByType.length * 28) }}>
              <ResponsiveContainer>
                <BarChart data={data.anomaliesByType} layout="vertical" margin={{ top: 0, right: 28, left: 0, bottom: 0 }} barCategoryGap={4}>
                  <XAxis type="number" hide />
                  <YAxis type="category" dataKey="key" width={128} {...axisProps} axisLine={false} tickFormatter={(k: string) => flagLabel[k] ?? k} />
                  <Tooltip cursor={{ fill: 'rgba(45,212,191,.06)' }} content={({ active, payload }) => {
                    const p = payload?.[0]?.payload;
                    return <ChartTooltip active={active} title={p && (flagLabel[p.key] ?? p.key)} rows={p ? [{ label: 'Adet', value: p.count, color: SEVERITY_COLOR[flagSeverity(p.key)] }] : []} />;
                  }} />
                  <Bar dataKey="count" radius={[0, 4, 4, 0]} label={{ position: 'right', fill: '#94a3b8', fontSize: 11 }} isAnimationActive={animate} animationDuration={900}>
                    {data.anomaliesByType.map((a) => <Cell key={a.key} fill={SEVERITY_COLOR[flagSeverity(a.key)]} />)}
                  </Bar>
                </BarChart>
              </ResponsiveContainer>
            </div>
          )}
        </Card>
      </div>

      <div className="grid grid-cols-1 gap-6 xl:grid-cols-5">
        <Card className="xl:col-span-3" title="Son soruşturmalar" bodyClass="p-0"
          actions={<Link to="/cases" className="text-xs text-teal-400 hover:text-teal-300">Tümünü gör →</Link>}>
          {data.recentCases.length === 0 ? <EmptyState title="Henüz vaka yok" /> : (
            <div className="overflow-x-auto">
              <table className="w-full text-sm">
                <thead className="table-head"><tr><th>Vaka</th><th>Durum</th><th>Öncelik</th><th className="text-right">Delil</th><th className="text-right">Anormallik</th><th>Güncelleme</th></tr></thead>
                <tbody>
                  {data.recentCases.map((c) => (
                    <tr key={c.id} className="table-row">
                      <td className="max-w-[320px]">
                        <Link to={`/cases/${c.id}`} className="block hover:text-teal-300">
                          <div className="font-mono text-xs text-teal-400">{c.caseNumber}</div>
                          <div className="truncate text-slate-200">{c.title}</div>
                        </Link>
                        {c.isDemo && <div className="mt-1"><DemoBadge /></div>}
                      </td>
                      <td><Badge tone={c.status === 'Closed' ? 'slate' : c.status === 'InProgress' ? 'blue' : 'teal'}>{statusLabel[c.status]}</Badge></td>
                      <td className="text-slate-300">{priorityLabel[c.priority]}</td>
                      <td className="text-right tabular-nums">{c.evidenceCount}</td>
                      <td className="text-right tabular-nums">{c.anomalyCount > 0 ? <span className="text-alert-400">{c.anomalyCount}</span> : 0}</td>
                      <td className="whitespace-nowrap text-xs text-slate-500">{fmtRelative(c.updatedAt)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </Card>

        <div className="space-y-6 xl:col-span-2">
          <Card title="Delil kategorileri">
            {data.evidenceByCategory.length === 0 ? <EmptyState title="Delil yok" /> : (
              <div className="space-y-2.5">
                {data.evidenceByCategory.map((c, i) => {
                  const max = Math.max(...data.evidenceByCategory.map((x) => x.count));
                  return (
                    <div key={c.key} className="group">
                      <div className="mb-1 flex justify-between text-xs"><span className="text-slate-300">{c.key}</span><span className="tabular-nums text-slate-400">{c.count}</span></div>
                      <div className="h-2 overflow-hidden rounded-full bg-ink-700">
                        <div className="h-full rounded-full transition-all duration-700 group-hover:brightness-125" style={{ width: `${(c.count / max) * 100}%`, background: SERIES[i % SERIES.length] }} />
                      </div>
                    </div>
                  );
                })}
              </div>
            )}
          </Card>
          <Card title="Aktivite" bodyClass="p-0">
            <Terminal lines={terminalLines} height="h-56" />
          </Card>
        </div>
      </div>

    </div>
  );
}
