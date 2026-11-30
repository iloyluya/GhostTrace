import { useEffect, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import {
  Archive, ArchiveRestore, ArrowLeft, Binary, Clock3, FileSearch, FileText, Pencil, ScrollText, ShieldCheck, StickyNote, Trash2,
} from 'lucide-react';
import { api } from '../lib/api';
import { useAsync } from '../lib/hooks';
import { useRealtime } from '../lib/realtime';
import { fmtBytes, fmtDate, fmtRelative, priorityLabel, statusLabel } from '../lib/format';
import {
  Badge, Card, ConfirmDialog, DemoBadge, EmptyState, ErrorBox, Hash, IntegrityBadge, KeyValue, Loading, SeverityBadge, Spinner, useToast,
} from '../components/ui';
import { CaseFormModal } from '../components/CaseForm';
import { JobProgressPanel } from '../components/JobProgress';

export default function CaseDetailPage() {
  const id = Number(useParams().id);
  const nav = useNavigate();
  const toast = useToast();
  const { revision } = useRealtime();
  const { data, error, loading, reload } = useAsync(() => api.case(id), [id]);
  const findings = useAsync(() => api.findings(id), [id]);
  const [editOpen, setEditOpen] = useState(false);
  const [confirmDelete, setConfirmDelete] = useState(false);
  const [note, setNote] = useState('');
  const [author, setAuthor] = useState(() => { try { return localStorage.getItem('ghosttrace.author') ?? ''; } catch { return ''; } });
  const [busy, setBusy] = useState(false);
  const [jobId, setJobId] = useState<string | null>(null);

  useEffect(() => { if (revision > 0) { reload(); findings.reload(); } }, [revision]); // eslint-disable-line react-hooks/exhaustive-deps

  if (loading && !data) return <Loading />;
  if (error && !data) return <ErrorBox error={error} />;
  if (!data) return null;
  const c = data.case;
  const archived = c.status === 'Archived';
  const q = `?case=${c.id}`;

  const run = async (fn: () => Promise<unknown>, msg: string) => {
    try { await fn(); toast(msg, 'success'); reload(); } catch (e) { toast((e as Error).message, 'error'); }
  };

  const addNote = async () => {
    if (!note.trim()) return;
    setBusy(true);
    try {
      try { localStorage.setItem('ghosttrace.author', author); } catch { /* yoksay */ }
      await api.addNote(c.id, author || 'Analist', note);
      setNote('');
      reload();
    } catch (e) { toast((e as Error).message, 'error'); } finally { setBusy(false); }
  };

  return (
    <div className="space-y-6">
      <Link to="/cases" className="inline-flex items-center gap-1.5 text-xs text-slate-400 hover:text-teal-300"><ArrowLeft size={14} /> Vakalar</Link>

      <div className="panel relative overflow-hidden p-5">
        <div className="pointer-events-none absolute inset-0 bg-gradient-to-r from-teal-500/[0.06] to-transparent" />
        <div className="relative flex flex-wrap items-start justify-between gap-4">
          <div className="min-w-0">
            <div className="flex flex-wrap items-center gap-2">
              <span className="font-mono text-sm text-teal-400">{c.caseNumber}</span>
              <Badge tone={archived ? 'slate' : c.status === 'InProgress' ? 'blue' : 'teal'}>{statusLabel[c.status]}</Badge>
              <Badge tone={c.priority === 'Critical' ? 'red' : c.priority === 'High' ? 'orange' : 'slate'}>Öncelik: {priorityLabel[c.priority]}</Badge>
              {c.isDemo && <DemoBadge />}
            </div>
            <h1 className="mt-2 text-2xl font-semibold tracking-tight text-white">{c.title}</h1>
            <p className="mt-2 max-w-3xl whitespace-pre-line text-sm text-slate-400">{c.description || 'Açıklama yok.'}</p>
          </div>
          <div className="flex flex-wrap gap-2">
            {!archived && <button className="btn-ghost" onClick={() => setEditOpen(true)}><Pencil size={15} /> Düzenle</button>}
            {archived
              ? <button className="btn-ghost" onClick={() => run(() => api.restoreCase(c.id), 'Vaka geri yüklendi')}><ArchiveRestore size={15} /> Geri yükle</button>
              : <button className="btn-ghost" onClick={() => run(() => api.archiveCase(c.id), 'Vaka arşivlendi')}><Archive size={15} /> Arşivle</button>}
            <button className="btn-danger" onClick={() => setConfirmDelete(true)}><Trash2 size={15} /> Sil</button>
          </div>
        </div>
        <div className="relative mt-5 grid grid-cols-2 gap-3 sm:grid-cols-4 lg:grid-cols-6">
          {[
            ['Soruşturmacı', c.investigator || '—'],
            ['Oluşturulma', fmtDate(c.createdAt, false)],
            ['Son güncelleme', fmtRelative(c.updatedAt)],
            ['Delil', c.evidenceCount],
            ['Log dosyası', c.logFileCount],
            ['Anormallik', c.anomalyCount],
          ].map(([k, v]) => (
            <div key={k as string} className="rounded-lg border border-ink-700 bg-ink-900/60 px-3 py-2">
              <div className="label">{k}</div>
              <div className="mt-1 truncate text-sm font-medium text-slate-100">{v}</div>
            </div>
          ))}
        </div>
        <div className="relative mt-4 flex flex-wrap gap-2">
          <Link className="btn-ghost" to={`/evidence${q}`}><FileSearch size={15} /> Delil analizi</Link>
          <Link className="btn-ghost" to={`/inspector${q}`}><Binary size={15} /> Hex inceleme</Link>
          <Link className="btn-ghost" to={`/logs${q}`}><ScrollText size={15} /> Loglar</Link>
          <Link className="btn-ghost" to={`/timeline${q}`}><Clock3 size={15} /> Zaman çizelgesi</Link>
          <Link className="btn-ghost" to={`/reports${q}`}><FileText size={15} /> PDF rapor</Link>
        </div>
      </div>

      <div className="grid grid-cols-1 gap-6 xl:grid-cols-3">
        <div className="space-y-6 xl:col-span-2">
          <Card title="Otomatik bulgular">
            {findings.loading && !findings.data ? <Loading /> : !findings.data?.length ? (
              <EmptyState title="Bulgu yok">Delil veya log yükleyince analiz sonuçları burada görünür.</EmptyState>
            ) : (
              <ul className="space-y-2">
                {findings.data.map((f, i) => (
                  <li key={i} className="flex gap-3 rounded-lg border border-ink-700 bg-ink-900/50 p-3 transition hover:border-ink-500">
                    <div className="pt-0.5"><SeverityBadge severity={f.severity} /></div>
                    <div className="min-w-0">
                      <div className="flex flex-wrap items-baseline gap-x-2">
                        <span className="font-medium text-slate-100">{f.title}</span>
                        <span className="text-xs text-slate-500">{f.category}</span>
                      </div>
                      <p className="mt-0.5 break-words text-sm text-slate-400">{f.detail}</p>
                    </div>
                  </li>
                ))}
              </ul>
            )}
          </Card>

          <Card title={`Deliller (${data.evidence.length})`} bodyClass="p-0" actions={
            <>
              {data.evidence.length > 0 && (
                <button className="btn-ghost" onClick={async () => {
                  try { const j = await api.verifyAll(c.id); setJobId(j.id); } catch (e) { toast((e as Error).message, 'error'); }
                }}><ShieldCheck size={15} /> Tümünü doğrula (paralel)</button>
              )}
              <Link className="btn-primary" to={`/evidence${q}`}>Delil yükle</Link>
            </>
          }>
            {jobId && <div className="border-b border-ink-700 p-4"><JobProgressPanel jobId={jobId} onDone={() => reload()} /></div>}
            {data.evidence.length === 0 ? <EmptyState title="Delil yok" /> : (
              <div className="overflow-x-auto">
                <table className="w-full text-sm">
                  <thead className="table-head"><tr><th>Dosya</th><th>Gerçek tür</th><th className="text-right">Boyut</th><th>SHA-256</th><th>Bütünlük</th></tr></thead>
                  <tbody>
                    {data.evidence.map((e) => (
                      <tr key={e.id} className="table-row">
                        <td><Link className="hover:text-teal-300" to={`/inspector${q}&evidence=${e.id}`}>{e.originalFileName}</Link>
                          {e.extensionMismatch && <Badge tone="red" className="ml-2">uzantı uyuşmazlığı</Badge>}</td>
                        <td className="text-slate-300">{e.detectedType}</td>
                        <td className="text-right tabular-nums text-slate-400">{fmtBytes(e.sizeBytes)}</td>
                        <td><Hash value={e.acquisitionSha256} /></td>
                        <td><IntegrityBadge status={e.integrity} /></td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </Card>

          <Card title={`Log dosyaları (${data.logFiles.length})`} bodyClass="p-0">
            {data.logFiles.length === 0 ? <EmptyState title="Log yüklenmedi" /> : (
              <table className="w-full text-sm">
                <thead className="table-head"><tr><th>Dosya</th><th>Format</th><th className="text-right">Satır</th><th className="text-right">İşaretli</th><th>Yükleme</th></tr></thead>
                <tbody>
                  {data.logFiles.map((f) => (
                    <tr key={f.id} className="table-row">
                      <td><Link to={`/logs${q}`} className="hover:text-teal-300">{f.fileName}</Link></td>
                      <td className="text-slate-400">{f.format}</td>
                      <td className="text-right tabular-nums">{f.parsedLines}/{f.totalLines}</td>
                      <td className="text-right tabular-nums text-alert-400">{f.flaggedCount}</td>
                      <td className="font-mono text-xs text-slate-500">{fmtDate(f.importedAt, false)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
          </Card>
        </div>

        <div className="space-y-6">
          <Card title="Soruşturma notları" subtitle={`${data.notes.length} not`}>
            {!archived && (
              <div className="mb-4 space-y-2">
                <input className="input" placeholder="Yazar" value={author} onChange={(e) => setAuthor(e.target.value)} />
                <textarea className="input min-h-[90px]" placeholder="Gözlem, hipotez veya yapılacak iş…" value={note} onChange={(e) => setNote(e.target.value)}
                  onKeyDown={(e) => { if (e.key === 'Enter' && (e.ctrlKey || e.metaKey)) addNote(); }} />
                <button className="btn-primary w-full" onClick={addNote} disabled={busy || !note.trim()}>{busy ? <Spinner size={14} /> : <StickyNote size={15} />} Not ekle</button>
              </div>
            )}
            {data.notes.length === 0 ? <EmptyState title="Henüz not yok" /> : (
              <ul className="space-y-3">
                {data.notes.map((n) => (
                  <li key={n.id} className="group rounded-lg border border-ink-700 bg-ink-900/50 p-3">
                    <div className="flex items-center justify-between text-xs">
                      <span className="font-medium text-teal-300">{n.author}</span>
                      <span className="flex items-center gap-2 text-slate-500">{fmtDate(n.createdAt, false)}
                        {!archived && <button className="opacity-0 transition group-hover:opacity-100 hover:text-alert-400" title="Notu sil"
                          onClick={() => run(() => api.deleteNote(c.id, n.id), 'Not silindi')}><Trash2 size={13} /></button>}
                      </span>
                    </div>
                    <p className="mt-1.5 whitespace-pre-line text-sm text-slate-300">{n.content}</p>
                  </li>
                ))}
              </ul>
            )}
          </Card>

          <Card title="Raporlar">
            {data.reports.length === 0 ? <EmptyState title="Rapor yok"><Link to={`/reports${q}`} className="text-teal-400">PDF rapor oluştur →</Link></EmptyState> : (
              <ul className="space-y-2 text-sm">
                {data.reports.map((r) => (
                  <li key={r.id} className="flex items-center justify-between gap-2 rounded-lg border border-ink-700 px-3 py-2">
                    <a className="truncate hover:text-teal-300" href={api.reportUrl(r.id, true)} target="_blank" rel="noreferrer">{r.fileName}</a>
                    <span className="shrink-0 text-xs text-slate-500">{r.pageCount} s.</span>
                  </li>
                ))}
              </ul>
            )}
          </Card>

          <Card title="Etiketler & meta">
            <KeyValue items={[
              ['Etiketler', c.tags.length ? <div className="flex flex-wrap gap-1">{c.tags.map((t) => <Badge key={t}>{t}</Badge>)}</div> : '—'],
              ['Arşiv tarihi', fmtDate(c.archivedAt)],
              ['Kimlik', <span className="font-mono">#{c.id}</span>],
            ]} />
          </Card>
        </div>
      </div>

      <CaseFormModal open={editOpen} onClose={() => setEditOpen(false)} existing={c} onSaved={() => reload()} />
      <ConfirmDialog open={confirmDelete} onClose={() => setConfirmDelete(false)} danger title="Vakayı kalıcı olarak sil" confirmLabel="Sil"
        message={`${c.caseNumber} ve tüm deliller, loglar, raporlar silinecek. Bu işlem geri alınamaz.`}
        onConfirm={async () => { await api.deleteCase(c.id); toast('Vaka silindi', 'success'); nav('/cases'); }} />
    </div>
  );
}
