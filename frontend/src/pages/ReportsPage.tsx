import { useEffect, useState } from 'react';
import { Download, Eye, FileText, Trash2 } from 'lucide-react';
import { api } from '../lib/api';
import { useAsync, useSelectedCase } from '../lib/hooks';
import { useRealtime } from '../lib/realtime';
import { fmtBytes, fmtDate } from '../lib/format';
import { Card, ConfirmDialog, EmptyState, ErrorBox, Hash, Loading, PageHeader, Spinner, useToast } from '../components/ui';
import { CasePicker } from '../components/CasePicker';

const SECTIONS = [
  { key: 'includeIntegrity', label: 'Bütünlük kontrolleri (delil zinciri)' },
  { key: 'includeLogs', label: 'Log analizi ve saatlik dağılım grafiği' },
  { key: 'includeTimeline', label: 'Zaman çizelgesi (önemli olaylar)' },
  { key: 'includeNotes', label: 'Soruşturma notları' },
] as const;

export default function ReportsPage() {
  const toast = useToast();
  const { revision } = useRealtime();
  const { caseId, setCaseId, cases, selected } = useSelectedCase();
  const [opts, setOpts] = useState<Record<string, boolean>>({ includeIntegrity: true, includeLogs: true, includeTimeline: true, includeNotes: true });
  const [preparedBy, setPreparedBy] = useState('');
  const [busy, setBusy] = useState(false);
  const [preview, setPreview] = useState<number | null>(null);
  const [deleting, setDeleting] = useState<number | null>(null);
  const reports = useAsync(() => api.reports(), []);

  useEffect(() => { if (revision > 0) reports.reload(); }, [revision]); // eslint-disable-line react-hooks/exhaustive-deps

  const generate = async () => {
    if (!caseId) return;
    setBusy(true);
    try {
      const r = await api.generateReport(caseId, { ...opts, preparedBy: preparedBy || undefined });
      toast(`Rapor oluşturuldu: ${r.fileName} (${r.pageCount} sayfa)`, 'success');
      setPreview(r.id);
      reports.reload();
    } catch (e) { toast((e as Error).message, 'error'); } finally { setBusy(false); }
  };

  const caseName = (id: number) => cases.find((c) => c.id === id)?.caseNumber ?? `#${id}`;

  return (
    <div className="space-y-6">
      <PageHeader icon={<FileText size={20} />} title="Report Generator"
        actions={<CasePicker cases={cases} value={caseId} onChange={setCaseId} />} />

      <div className="grid grid-cols-1 gap-6 xl:grid-cols-[380px,1fr]">
        <div className="space-y-6">
          <Card title="Rapor içeriği" subtitle={selected ? `${selected.caseNumber} · ${selected.title}` : 'Vaka seçin'}>
            <div className="space-y-2.5">
              <label className="flex items-center gap-2.5 text-sm text-slate-400"><input type="checkbox" checked disabled className="accent-teal-500" /> Vaka özeti, bulgular, deliller ve hash değerleri (her zaman)</label>
              {SECTIONS.map((s) => (
                <label key={s.key} className="flex cursor-pointer items-center gap-2.5 text-sm text-slate-200">
                  <input type="checkbox" className="accent-teal-500" checked={opts[s.key]} onChange={(e) => setOpts((o) => ({ ...o, [s.key]: e.target.checked }))} />
                  {s.label}
                </label>
              ))}
            </div>
            <div className="mt-4">
              <label className="label mb-1.5 block">Hazırlayan</label>
              <input className="input" placeholder={selected?.investigator || 'Ad Soyad'} value={preparedBy} onChange={(e) => setPreparedBy(e.target.value)} />
            </div>
            <button className="btn-primary mt-5 w-full" disabled={!caseId || busy} onClick={generate}>{busy ? <Spinner size={14} /> : <FileText size={15} />} PDF oluştur</button>
          </Card>

          <Card title="Oluşturulan raporlar" bodyClass="p-2">
            <ErrorBox error={reports.error} />
            {reports.loading && !reports.data ? <Loading /> : !reports.data?.length ? <EmptyState title="Henüz rapor yok" /> : (
              <ul className="max-h-[50vh] space-y-1 overflow-y-auto">
                {reports.data.map((r) => (
                  <li key={r.id} className={`group rounded-lg px-3 py-2 transition ${preview === r.id ? 'bg-teal-500/10' : 'hover:bg-ink-800'}`}>
                    <div className="flex items-center gap-2">
                      <button className="min-w-0 flex-1 text-left" onClick={() => setPreview(r.id)}>
                        <div className="truncate text-sm text-slate-200">{r.fileName}</div>
                        <div className="text-xs text-slate-500">{caseName(r.caseId)} · {r.pageCount} sayfa · {fmtBytes(r.sizeBytes)} · {fmtDate(r.createdAt, false)}</div>
                      </button>
                      <button className="text-slate-500 hover:text-teal-300" title="Önizle" onClick={() => setPreview(r.id)}><Eye size={15} /></button>
                      <a className="text-slate-500 hover:text-teal-300" title="İndir" href={api.reportUrl(r.id)}><Download size={15} /></a>
                      <button className="text-slate-600 hover:text-alert-400" title="Sil" onClick={() => setDeleting(r.id)}><Trash2 size={14} /></button>
                    </div>
                    <div className="mt-0.5 text-[10px] text-slate-600">SHA-256 <Hash value={r.sha256} short={20} className="!text-[10px] !text-slate-500" /></div>
                  </li>
                ))}
              </ul>
            )}
          </Card>
        </div>

        <Card title="Önizleme" bodyClass="p-0">
          {preview ? (
            <iframe key={preview} title="PDF önizleme" src={api.reportUrl(preview, true)} className="h-[78vh] w-full rounded-b-xl bg-white" />
          ) : <EmptyState icon={<FileText size={30} />} title="Önizlenecek rapor seçin">Yeni bir rapor oluşturun veya listeden seçin.</EmptyState>}
        </Card>
      </div>

      <ConfirmDialog open={deleting !== null} onClose={() => setDeleting(null)} danger title="Raporu sil" confirmLabel="Sil" message="PDF dosyası çalışma klasöründen silinecek."
        onConfirm={async () => { await api.deleteReport(deleting!); if (preview === deleting) setPreview(null); reports.reload(); }} />
    </div>
  );
}
