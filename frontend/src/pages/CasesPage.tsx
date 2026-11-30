import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { Archive, ArchiveRestore, FolderKanban, Pencil, Plus, Search, Trash2 } from 'lucide-react';
import { api } from '../lib/api';
import { useAsync, useDebounced } from '../lib/hooks';
import { useRealtime } from '../lib/realtime';
import { fmtDate, priorityLabel, statusLabel } from '../lib/format';
import type { CaseSummary } from '../lib/types';
import { Badge, Card, ConfirmDialog, DemoBadge, EmptyState, ErrorBox, Loading, PageHeader, Tabs, useToast } from '../components/ui';
import { CaseFormModal } from '../components/CaseForm';

type Filter = 'active' | 'Open' | 'InProgress' | 'Closed' | 'Archived' | 'all';

export default function CasesPage() {
  const toast = useToast();
  const { revision } = useRealtime();
  const [filter, setFilter] = useState<Filter>('active');
  const [search, setSearch] = useState('');
  const q = useDebounced(search);
  const [editing, setEditing] = useState<CaseSummary | null>(null);
  const [formOpen, setFormOpen] = useState(false);
  const [deleting, setDeleting] = useState<CaseSummary | null>(null);

  const { data, error, loading, reload } = useAsync(() => api.cases({
    status: filter === 'active' || filter === 'all' ? undefined : filter,
    includeArchived: filter === 'all',
    search: q,
  }), [filter, q]);

  useEffect(() => { if (revision > 0) reload(); }, [revision, reload]);

  const act = async (fn: () => Promise<unknown>, msg: string) => {
    try { await fn(); toast(msg, 'success'); reload(); } catch (e) { toast((e as Error).message, 'error'); }
  };

  return (
    <div className="space-y-6">
      <PageHeader icon={<FolderKanban size={20} />} title="Case Management"
        actions={<button className="btn-primary" onClick={() => { setEditing(null); setFormOpen(true); }}><Plus size={16} /> Yeni vaka</button>} />

      <div className="flex flex-wrap items-center justify-between gap-3">
        <Tabs value={filter} onChange={setFilter} items={[
          { id: 'active', label: 'Aktif' }, { id: 'Open', label: 'Açık' }, { id: 'InProgress', label: 'İnceleniyor' },
          { id: 'Closed', label: 'Kapandı' }, { id: 'Archived', label: 'Arşiv' }, { id: 'all', label: 'Tümü' },
        ]} />
        <div className="relative w-full sm:w-80">
          <Search size={15} className="absolute left-3 top-1/2 -translate-y-1/2 text-slate-500" />
          <input className="input pl-9" placeholder="Vaka no, başlık, soruşturmacı, etiket…" value={search} onChange={(e) => setSearch(e.target.value)} />
        </div>
      </div>

      <ErrorBox error={error} />
      {loading && !data ? <Loading /> : (
        <Card bodyClass="p-0">
          {!data || data.length === 0 ? (
            <EmptyState icon={<FolderKanban size={32} />} title="Vaka bulunamadı">Yeni bir soruşturma dosyası oluşturun veya filtreyi değiştirin.</EmptyState>
          ) : (
            <div className="overflow-x-auto">
              <table className="w-full text-sm">
                <thead className="table-head">
                  <tr><th>Vaka</th><th>Durum</th><th>Öncelik</th><th>Soruşturmacı</th><th className="text-right">Delil</th><th className="text-right">Log</th><th className="text-right">Not</th><th className="text-right">Anormallik</th><th>Oluşturulma</th><th className="text-right">İşlemler</th></tr>
                </thead>
                <tbody>
                  {data.map((c) => (
                    <tr key={c.id} className="table-row">
                      <td className="min-w-[260px] max-w-[380px]">
                        <Link to={`/cases/${c.id}`} className="group block">
                          <div className="font-mono text-xs text-teal-400">{c.caseNumber}</div>
                          <div className="truncate font-medium text-slate-100 group-hover:text-teal-300">{c.title}</div>
                        </Link>
                        <div className="mt-1 flex flex-wrap gap-1">
                          {c.isDemo && <DemoBadge />}
                          {c.tags.filter((t) => !t.startsWith('challenge:') && t !== 'örnek-veri').slice(0, 3).map((t) => <Badge key={t}>{t}</Badge>)}
                        </div>
                      </td>
                      <td><Badge tone={c.status === 'Archived' ? 'slate' : c.status === 'Closed' ? 'slate' : c.status === 'InProgress' ? 'blue' : 'teal'}>{statusLabel[c.status]}</Badge></td>
                      <td><Badge tone={c.priority === 'Critical' ? 'red' : c.priority === 'High' ? 'orange' : 'slate'}>{priorityLabel[c.priority]}</Badge></td>
                      <td className="text-slate-300">{c.investigator || '—'}</td>
                      <td className="text-right tabular-nums">{c.evidenceCount}</td>
                      <td className="text-right tabular-nums">{c.logFileCount}</td>
                      <td className="text-right tabular-nums">{c.noteCount}</td>
                      <td className="text-right tabular-nums">{c.anomalyCount > 0 ? <span className="font-medium text-alert-400">{c.anomalyCount}</span> : 0}</td>
                      <td className="whitespace-nowrap font-mono text-xs text-slate-500">{fmtDate(c.createdAt, false)}</td>
                      <td>
                        <div className="flex justify-end gap-1">
                          {c.status !== 'Archived' && (
                            <button className="rounded-md p-1.5 text-slate-400 hover:bg-ink-700 hover:text-teal-300" title="Düzenle" onClick={() => { setEditing(c); setFormOpen(true); }}><Pencil size={15} /></button>
                          )}
                          {c.status === 'Archived'
                            ? <button className="rounded-md p-1.5 text-slate-400 hover:bg-ink-700 hover:text-teal-300" title="Arşivden çıkar" onClick={() => act(() => api.restoreCase(c.id), 'Vaka geri yüklendi')}><ArchiveRestore size={15} /></button>
                            : <button className="rounded-md p-1.5 text-slate-400 hover:bg-ink-700 hover:text-amber-300" title="Arşivle" onClick={() => act(() => api.archiveCase(c.id), 'Vaka arşivlendi')}><Archive size={15} /></button>}
                          <button className="rounded-md p-1.5 text-slate-400 hover:bg-ink-700 hover:text-alert-400" title="Sil" onClick={() => setDeleting(c)}><Trash2 size={15} /></button>
                        </div>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </Card>
      )}

      <CaseFormModal open={formOpen} onClose={() => setFormOpen(false)} existing={editing} onSaved={() => reload()} />
      <ConfirmDialog open={!!deleting} onClose={() => setDeleting(null)} danger confirmLabel="Kalıcı olarak sil" title="Vakayı sil"
        message={<>
          <p><span className="font-mono text-teal-400">{deleting?.caseNumber}</span> vakası ve bağlı <b>{deleting?.evidenceCount} delil</b>, log kayıtları, notlar ve raporlar kalıcı olarak silinecek.</p>
          <p className="mt-2 text-slate-500">Çalışma klasöründeki fiziksel dosyalar da silinir. Bu işlem geri alınamaz; saklamak için arşivlemeyi tercih edin.</p>
        </>}
        onConfirm={() => act(() => api.deleteCase(deleting!.id), 'Vaka silindi')} />
    </div>
  );
}
