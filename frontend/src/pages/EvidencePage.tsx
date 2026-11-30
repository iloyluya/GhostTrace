import { useCallback, useEffect, useRef, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import {
  AlertTriangle, Binary, Download, FileSearch, RefreshCw, ShieldCheck, Trash2, UploadCloud, X,
} from 'lucide-react';
import { api } from '../lib/api';
import { useAsync, useSelectedCase } from '../lib/hooks';
import { useRealtime } from '../lib/realtime';
import { analysisLabel, fmtBytes, fmtDate } from '../lib/format';
import type { Evidence, EvidenceDetail } from '../lib/types';
import {
  Badge, Card, ConfirmDialog, cx, EmptyState, ErrorBox, Hash, IntegrityBadge, KeyValue, Loading, Modal, PageHeader, ProgressBar, Spinner, useToast,
} from '../components/ui';
import { CasePicker } from '../components/CasePicker';
import { JobProgressPanel } from '../components/JobProgress';

interface UploadItem { key: string; file: File; progress: number; state: 'queued' | 'uploading' | 'done' | 'error' | 'cancelled'; error?: string; ctrl: AbortController }

const MAX_CONCURRENT_UPLOADS = 3;
const MAX_BYTES = 50 * 1024 * 1024;

export default function EvidencePage() {
  const toast = useToast();
  const { caseId, setCaseId, cases, selected } = useSelectedCase();
  const { progress, revision } = useRealtime();
  const [params, setParams] = useSearchParams();
  const detailId = Number(params.get('evidence')) || null;
  const { data, error, loading, reload } = useAsync(() => (caseId ? api.evidence(caseId) : Promise.resolve([])), [caseId]);
  const [uploads, setUploads] = useState<UploadItem[]>([]);
  const [dragOver, setDragOver] = useState(false);
  const [jobId, setJobId] = useState<string | null>(null);
  const inputRef = useRef<HTMLInputElement>(null);

  useEffect(() => { if (revision > 0) reload(); }, [revision, reload]);

  // ---------------------------------------------------------------- Yükleme kuyruğu (istemci tarafı eşzamanlılık sınırı)
  // Kuyruk bir ref'te tutulur; state yalnızca görüntüleme içindir (updater içinde yan etki yok).
  const queueRef = useRef<UploadItem[]>([]);
  const update = useCallback((fn: (l: UploadItem[]) => UploadItem[]) => {
    queueRef.current = fn(queueRef.current);
    setUploads(queueRef.current);
  }, []);
  const patch = useCallback((key: string, p: Partial<UploadItem>) =>
    update((l) => l.map((x) => (x.key === key ? { ...x, ...p } : x))), [update]);

  const pump = useCallback(() => {
    const list = queueRef.current;
    const active = list.filter((u) => u.state === 'uploading').length;
    const toStart = list.filter((u) => u.state === 'queued').slice(0, Math.max(0, MAX_CONCURRENT_UPLOADS - active));
    for (const u of toStart) {
      patch(u.key, { state: 'uploading' });
      api.uploadEvidence(caseId!, u.file, (p) => patch(u.key, { progress: p }), u.ctrl.signal)
        .then((ev) => {
          patch(u.key, { state: 'done', progress: 100 });
          if (ev.extensionMismatch) toast(`${ev.originalFileName}: uzantı/imza uyuşmazlığı → ${ev.detectedType}`, 'error');
          reload();
        })
        .catch((e: Error) => patch(u.key, { state: u.ctrl.signal.aborted ? 'cancelled' : 'error', error: e.message }))
        .finally(() => pump());
    }
  }, [caseId, reload, toast, patch]);

  const addFiles = (files: FileList | File[]) => {
    if (!caseId) return toast('Önce bir vaka seçin', 'error');
    if (selected?.status === 'Archived') return toast('Arşivlenmiş vakaya delil eklenemez', 'error');
    const items: UploadItem[] = [];
    for (const f of Array.from(files)) {
      if (f.size > MAX_BYTES) { toast(`${f.name}: 50 MB sınırını aşıyor`, 'error'); continue; }
      if (f.size === 0) { toast(`${f.name}: boş dosya`, 'error'); continue; }
      items.push({ key: `${f.name}-${f.size}-${Math.random()}`, file: f, progress: 0, state: 'queued', ctrl: new AbortController() });
    }
    update((l) => [...items, ...l].slice(0, 50));
    pump();
  };

  const openDetail = (id: number | null) => setParams((p) => {
    const n = new URLSearchParams(p);
    if (id) n.set('evidence', String(id)); else n.delete('evidence');
    return n;
  });

  return (
    <div className="space-y-6">
      <PageHeader icon={<FileSearch size={20} />} title="Digital Evidence Analyzer"
        actions={<CasePicker cases={cases} value={caseId} onChange={setCaseId} />} />

      <div
        onDragOver={(e) => { e.preventDefault(); setDragOver(true); }}
        onDragLeave={() => setDragOver(false)}
        onDrop={(e) => { e.preventDefault(); setDragOver(false); addFiles(e.dataTransfer.files); }}
        onClick={() => inputRef.current?.click()}
        className={cx('panel relative flex cursor-pointer flex-col items-center justify-center gap-2 overflow-hidden border-dashed px-6 py-10 text-center transition',
          dragOver ? 'border-teal-400 bg-teal-500/10' : 'hover:border-teal-500/50')}
      >
        {dragOver && <div className="pointer-events-none absolute inset-x-0 h-24 animate-scan bg-gradient-to-b from-transparent via-teal-400/10 to-transparent" />}
        <UploadCloud size={34} className="text-teal-400" />
        <div className="text-sm font-medium text-slate-200">Delil dosyalarını sürükleyip bırakın veya tıklayın</div>
        <div className="max-w-xl text-xs text-slate-500">
          Dosyalar stream olarak izole çalışma klasörüne yazılır, yazılırken hash'lenir ve salt-okunur <span className="font-mono">GUID.bin</span> olarak saklanır.
          İçerik asla çalıştırılmaz. En fazla 50 MB · aynı anda {MAX_CONCURRENT_UPLOADS} yükleme.
        </div>
        <input ref={inputRef} type="file" multiple hidden onChange={(e) => { if (e.target.files) addFiles(e.target.files); e.target.value = ''; }} />
      </div>

      {uploads.length > 0 && (
        <Card title="Yükleme kuyruğu" actions={<button className="text-xs text-slate-400 hover:text-white" onClick={() => update((l) => l.filter((u) => u.state === 'uploading' || u.state === 'queued'))}>Bitenleri temizle</button>}>
          <ul className="space-y-3">
            {uploads.map((u) => (
              <li key={u.key} className="grid grid-cols-[1fr,auto] items-center gap-x-4 gap-y-1.5">
                <div className="flex min-w-0 items-center gap-2 text-sm">
                  <span className="truncate text-slate-200">{u.file.name}</span>
                  <span className="shrink-0 text-xs text-slate-500">{fmtBytes(u.file.size)}</span>
                </div>
                <div className="flex items-center gap-2 text-xs">
                  {u.state === 'uploading' && <><span className="tabular-nums text-slate-400">%{u.progress.toFixed(0)}</span>
                    <button title="İptal" className="text-slate-500 hover:text-alert-400" onClick={(e) => { e.stopPropagation(); u.ctrl.abort(); }}><X size={14} /></button></>}
                  {u.state === 'queued' && <span className="text-slate-500">kuyrukta</span>}
                  {u.state === 'done' && <span className="text-teal-400">yüklendi → analiz</span>}
                  {u.state === 'cancelled' && <span className="text-slate-500">iptal edildi</span>}
                  {u.state === 'error' && <span className="text-alert-400" title={u.error}>{u.error}</span>}
                </div>
                <div className="col-span-2"><ProgressBar value={u.progress} tone={u.state === 'error' ? 'red' : 'teal'} /></div>
              </li>
            ))}
          </ul>
        </Card>
      )}

      <Card title={`Deliller${selected ? ` · ${selected.caseNumber}` : ''}`} bodyClass="p-0" actions={
        data && data.length > 0 && (
          <button className="btn-ghost" onClick={async () => {
            try { const j = await api.verifyAll(caseId!); setJobId(j.id); } catch (e) { toast((e as Error).message, 'error'); }
          }}><ShieldCheck size={15} /> Tümünü paralel doğrula</button>
        )}>
        {jobId && <div className="border-b border-ink-700 p-4"><JobProgressPanel key={jobId} jobId={jobId} onDone={reload} /></div>}
        <ErrorBox error={error} />
        {loading && !data ? <Loading /> : !data || data.length === 0 ? (
          <EmptyState icon={<FileSearch size={30} />} title="Bu vakada delil yok">Yukarıdaki alana dosya bırakarak analize başlayın.</EmptyState>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full text-sm">
              <thead className="table-head">
                <tr><th>Dosya</th><th>Gerçek tür (imza)</th><th className="text-right">Boyut</th><th>SHA-256</th><th className="text-right">Entropi</th><th>Analiz</th><th>Bütünlük</th><th>Edinim</th></tr>
              </thead>
              <tbody>
                {data.map((e) => <EvidenceRow key={e.id} e={e} live={progress[e.id]?.percent} stage={progress[e.id]?.stage} onOpen={() => openDetail(e.id)} />)}
              </tbody>
            </table>
          </div>
        )}
      </Card>

      {detailId && <EvidenceDetailModal id={detailId} onClose={() => openDetail(null)} onChanged={reload} />}
    </div>
  );
}

function EvidenceRow({ e, live, stage, onOpen }: { e: Evidence; live?: number; stage?: string; onOpen: () => void }) {
  return (
    <tr className="table-row cursor-pointer" onClick={onOpen}>
      <td className="max-w-[260px]">
        <div className="truncate font-medium text-slate-100">{e.originalFileName}</div>
        <div className="mt-1 flex flex-wrap gap-1">
          {e.extensionMismatch && <Badge tone="red"><AlertTriangle size={11} /> .{e.claimedExtension || '∅'} ≠ imza</Badge>}
          {e.potentiallyDangerous && <Badge tone="orange">çalıştırılabilir</Badge>}
        </div>
      </td>
      <td className="text-slate-300">{e.detectedType ?? '—'}<div className="font-mono text-[11px] text-slate-600">{e.magicBytesHex?.slice(0, 16)}</div></td>
      <td className="whitespace-nowrap text-right tabular-nums text-slate-400">{fmtBytes(e.sizeBytes)}</td>
      <td onClick={(ev) => ev.stopPropagation()}><Hash value={e.acquisitionSha256} /></td>
      <td className="text-right tabular-nums">
        {e.entropy == null ? '—' : <span className={e.entropy > 7.5 ? 'text-amber-300' : 'text-slate-300'}>{e.entropy.toFixed(2)}</span>}
      </td>
      <td className="min-w-[130px]">
        {live != null && e.status !== 'Completed' ? (
          <div className="space-y-1"><div className="text-xs text-teal-300">{stage} · %{live.toFixed(0)}</div><ProgressBar value={live} /></div>
        ) : (
          <span className={cx('inline-flex items-center gap-1.5 text-xs',
            e.status === 'Completed' ? 'text-slate-300' : e.status === 'Failed' ? 'text-alert-400' : 'text-amber-300')}>
            {(e.status === 'Pending' || e.status === 'Analyzing') && <Spinner size={12} />}
            {analysisLabel[e.status]}{e.analysisDurationMs != null && e.status === 'Completed' && <span className="text-slate-600">· {e.analysisDurationMs.toFixed(0)} ms</span>}
          </span>
        )}
      </td>
      <td><IntegrityBadge status={e.integrity} /></td>
      <td className="whitespace-nowrap font-mono text-xs text-slate-500">{fmtDate(e.acquiredAt)}</td>
    </tr>
  );
}

function EvidenceDetailModal({ id, onClose, onChanged }: { id: number; onClose: () => void; onChanged: () => void }) {
  const toast = useToast();
  const { revision } = useRealtime();
  const { data, error, loading, reload } = useAsync(() => api.evidenceDetail(id), [id]);
  const [busy, setBusy] = useState<string | null>(null);
  const [confirmDelete, setConfirmDelete] = useState(false);

  useEffect(() => { if (revision > 0) reload(); }, [revision, reload]);

  const action = async (name: string, fn: () => Promise<unknown>, msg?: (r: any) => string) => {
    setBusy(name);
    try { const r = await fn(); if (msg) toast(msg(r), 'success'); reload(); onChanged(); } catch (e) { toast((e as Error).message, 'error'); } finally { setBusy(null); }
  };

  return (
    <Modal open onClose={onClose} wide title={data ? `Delil #${data.evidence.id} · ${data.evidence.originalFileName}` : 'Delil'}
      footer={data && (
        <>
          <button className="btn-danger mr-auto" onClick={() => setConfirmDelete(true)}><Trash2 size={15} /> Sil</button>
          <a className="btn-ghost" href={api.evidenceDownloadUrl(id)}><Download size={15} /> Ham kopya</a>
          <button className="btn-ghost" disabled={!!busy} onClick={() => action('re', () => api.reanalyze(id), () => 'Yeniden analiz kuyruğa alındı')}>
            {busy === 're' ? <Spinner size={14} /> : <RefreshCw size={15} />} Yeniden analiz</button>
          <Link className="btn-ghost" to={`/inspector?case=${data.evidence.caseId}&evidence=${id}`}><Binary size={15} /> Hex</Link>
          <button className="btn-primary" disabled={!!busy} onClick={() => action('verify', () => api.verify(id), (r) => r.match ? `Bütünlük doğrulandı (${r.durationMs.toFixed(0)} ms)` : 'HASH UYUŞMAZLIĞI!')}>
            {busy === 'verify' ? <Spinner size={14} /> : <ShieldCheck size={15} />} Bütünlüğü doğrula</button>
        </>
      )}>
      <ErrorBox error={error} />
      {loading && !data ? <Loading /> : data && <DetailBody d={data} />}
      <ConfirmDialog open={confirmDelete} onClose={() => setConfirmDelete(false)} danger title="Delili sil" confirmLabel="Sil"
        message="Delil kaydı ve izole klasördeki fiziksel dosya silinecek."
        onConfirm={async () => { await api.deleteEvidence(id); toast('Delil silindi', 'success'); onChanged(); onClose(); }} />
    </Modal>
  );
}

function DetailBody({ d }: { d: EvidenceDetail }) {
  const e = d.evidence;
  const s = d.structure;
  return (
    <div className="space-y-5">
      {e.extensionMismatch && (
        <div className="flex gap-2 rounded-lg border border-alert-500/40 bg-alert-500/10 p-3 text-sm text-alert-400">
          <AlertTriangle size={16} className="mt-0.5 shrink-0" /> {d.signatureExplanation}
        </div>
      )}
      {e.potentiallyDangerous && (
        <div className="rounded-lg border border-orange-500/40 bg-orange-500/10 p-3 text-sm text-orange-300">
          Potansiyel çalıştırılabilir içerik. Dosya izole klasörde salt-okunur <span className="font-mono">.bin</span> olarak saklanıyor; sunucu içeriği asla çalıştırmaz.
        </div>
      )}
      <div className="grid gap-5 md:grid-cols-2">
        <div>
          <div className="label mb-2">Hash değerleri</div>
          <KeyValue items={[
            ['SHA-256 (edinim)', <Hash value={e.acquisitionSha256} short={0} className="break-all text-left" />],
            ['SHA-256 (son)', <Hash value={e.verificationSha256} short={0} className={cx('break-all text-left', e.verificationSha256 && e.verificationSha256 !== e.acquisitionSha256 && '!text-alert-400')} />],
            ['MD5', <Hash value={e.acquisitionMd5} short={0} />],
            ['Bütünlük', <IntegrityBadge status={e.integrity} />],
          ]} />
        </div>
        <div>
          <div className="label mb-2">Dosya özellikleri</div>
          <KeyValue items={[
            ['Boyut', `${fmtBytes(e.sizeBytes)} (${e.sizeBytes.toLocaleString('tr-TR')} B)`],
            ['Beyan edilen uzantı', e.claimedExtension ? `.${e.claimedExtension}` : '—'],
            ['Gerçek tür', <>{e.detectedType} <span className="text-slate-500">({e.detectedMime})</span></>],
            ['Magic bytes', <span className="font-mono text-xs">{e.magicBytesHex?.match(/.{2}/g)?.join(' ')}</span>],
            ['Entropi', e.entropy != null ? `${e.entropy.toFixed(4)} bit/byte` : '—'],
            ['Yazdırılabilir string', e.printableStringCount ?? '—'],
          ]} />
        </div>
      </div>
      <div>
        <div className="label mb-2">Zaman damgaları (UTC)</div>
        <div className="grid gap-2 font-mono text-xs sm:grid-cols-2">
          {[
            ['Edinim (sunucu)', e.acquiredAt], ['Son değişiklik (kaynak sistem)', e.clientLastModified],
            ['Gömülü zaman damgası', e.embeddedTimestamp], ['Analiz', e.analyzedAt],
            ['FS oluşturma (çalışma kopyası)', e.fsCreatedUtc], ['Son doğrulama', e.lastVerifiedAt],
          ].map(([k, v]) => (
            <div key={k as string} className="flex justify-between gap-2 rounded border border-ink-700 bg-ink-900/60 px-2.5 py-1.5">
              <span className="font-sans text-slate-500">{k}</span><span className="text-slate-200">{fmtDate(v as string | null)}</span>
            </div>
          ))}
        </div>
        {e.embeddedTimestampSource && <div className="mt-1.5 text-xs text-slate-500">Gömülü kaynak: {e.embeddedTimestampSource}</div>}
      </div>
      {s && (
        <div>
          <div className="label mb-2">Yapı analizi · {s.format}{s.refinedType && ` → ${s.refinedType}`}</div>
          {s.fields.length > 0 && (
            <div className="grid gap-1.5 sm:grid-cols-2">
              {s.fields.map((f) => <div key={f.name} className="flex justify-between gap-2 rounded border border-ink-700 px-2.5 py-1.5 text-xs"><span className="text-slate-500">{f.name}</span><span className="font-mono text-slate-200">{f.value}</span></div>)}
            </div>
          )}
          {s.sections.length > 0 && (
            <table className="mt-3 w-full font-mono text-xs">
              <thead className="text-slate-500"><tr><th className="text-left">Bölüm</th><th className="text-right">VA</th><th className="text-right">VSize</th><th className="text-right">Raw off.</th><th className="text-right">Raw size</th></tr></thead>
              <tbody>{s.sections.map((x) => <tr key={x.name + x.virtualAddress}><td className="text-teal-300">{x.name}</td><td className="text-right">0x{x.virtualAddress.toString(16)}</td><td className="text-right">0x{x.virtualSize.toString(16)}</td><td className="text-right">0x{x.rawOffset.toString(16)}</td><td className="text-right">0x{x.rawSize.toString(16)}</td></tr>)}</tbody>
            </table>
          )}
          {s.archiveEntries.length > 0 && (
            <div className="mt-3 overflow-hidden rounded-lg border border-ink-700">
              <div className="border-b border-ink-700 bg-ink-900 px-3 py-1.5 text-xs text-slate-400">Arşiv içeriği (çıkarılmadan listelendi)</div>
              <table className="w-full text-xs">
                <tbody>{s.archiveEntries.map((a) => (
                  <tr key={a.name} className="border-t border-ink-800"><td className="px-3 py-1.5 font-mono text-slate-200">{a.name}</td><td className="px-3 text-right text-slate-400">{fmtBytes(a.size)}</td><td className="px-3 text-right font-mono text-slate-500">{fmtDate(a.lastWriteUtc)}</td></tr>
                ))}</tbody>
              </table>
            </div>
          )}
          {s.warnings.map((w) => <div key={w} className="mt-2 flex items-center gap-2 text-xs text-amber-300"><AlertTriangle size={13} /> {w}</div>)}
        </div>
      )}
      <div>
        <div className="label mb-2">Bütünlük kontrol geçmişi ({d.integrityChecks.length})</div>
        <div className="max-h-44 overflow-y-auto rounded-lg border border-ink-700">
          <table className="w-full text-xs">
            <tbody>
              {d.integrityChecks.map((c) => (
                <tr key={c.id} className="border-t border-ink-800 first:border-0">
                  <td className="px-3 py-1.5 font-mono text-slate-400">{fmtDate(c.checkedAt)}</td>
                  <td className="px-3 text-slate-500">{c.trigger}</td>
                  <td className="px-3 font-mono text-slate-300">{c.actualSha256?.slice(0, 24) ?? '—'}…</td>
                  <td className="px-3 text-right text-slate-500">{c.durationMs.toFixed(1)} ms</td>
                  <td className="px-3 text-right">{c.match ? <span className="text-teal-400">EŞLEŞTİ</span> : <span className="text-alert-400">UYUŞMAZ</span>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>
      {e.analysisError && <ErrorBox error={new Error(e.analysisError)} />}
    </div>
  );
}
