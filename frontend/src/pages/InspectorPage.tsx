import { useEffect, useMemo, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { Bar, BarChart, CartesianGrid, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts';
import { AlertTriangle, Binary, ChevronLeft, ChevronRight, ChevronsLeft, ChevronsRight, CornerDownRight, Search } from 'lucide-react';
import { api } from '../lib/api';
import { useAsync, useSelectedCase } from '../lib/hooks';
import { fmtBytes, hexOffset } from '../lib/format';
import type { EvidenceDetail, ExtractedString, HexPage, SearchHit } from '../lib/types';
import { Badge, Card, cx, EmptyState, ErrorBox, Hash, IntegrityBadge, Loading, PageHeader, Spinner, Tabs } from '../components/ui';
import { CasePicker } from '../components/CasePicker';
import { axisProps, ChartTooltip, gridProps } from '../components/charts';

type Tab = 'hex' | 'strings' | 'search' | 'histogram';

export default function InspectorPage() {
  const { caseId, setCaseId, cases } = useSelectedCase();
  const [params, setParams] = useSearchParams();
  const evidenceList = useAsync(() => (caseId ? api.evidence(caseId) : Promise.resolve([])), [caseId]);
  const evidenceId = Number(params.get('evidence')) || evidenceList.data?.[0]?.id || null;
  const detail = useAsync(() => (evidenceId ? api.evidenceDetail(evidenceId) : Promise.resolve(null)), [evidenceId]);
  const [tab, setTab] = useState<Tab>('hex');
  const [offset, setOffset] = useState(0);

  useEffect(() => setOffset(0), [evidenceId]);

  const selectEvidence = (id: number) => setParams((p) => { const n = new URLSearchParams(p); n.set('evidence', String(id)); return n; });
  const jumpTo = (o: number) => { setOffset(o); setTab('hex'); };

  return (
    <div className="space-y-6">
      <PageHeader icon={<Binary size={20} />} title="Binary File Inspector"
        actions={<CasePicker cases={cases} value={caseId} onChange={setCaseId} />} />

      {evidenceList.data && evidenceList.data.length === 0 ? (
        <Card><EmptyState icon={<Binary size={30} />} title="Bu vakada incelenecek delil yok">Önce Evidence Analyzer ekranından dosya yükleyin.</EmptyState></Card>
      ) : (
        <div className="grid grid-cols-1 gap-6 xl:grid-cols-[300px,1fr]">
          <Card title="Deliller" bodyClass="p-2">
            {evidenceList.loading && !evidenceList.data ? <Loading /> : (
              <ul className="max-h-[70vh] space-y-1 overflow-y-auto">
                {evidenceList.data?.map((e) => (
                  <li key={e.id}>
                    <button onClick={() => selectEvidence(e.id)} className={cx('w-full rounded-lg px-3 py-2 text-left transition',
                      e.id === evidenceId ? 'bg-teal-500/10 ring-1 ring-teal-500/40' : 'hover:bg-ink-800')}>
                      <div className="truncate text-sm text-slate-100">{e.originalFileName}</div>
                      <div className="mt-0.5 flex items-center gap-2 text-[11px] text-slate-500">
                        <span className="truncate">{e.detectedType}</span>·<span>{fmtBytes(e.sizeBytes)}</span>
                        {e.extensionMismatch && <AlertTriangle size={11} className="shrink-0 text-alert-400" />}
                      </div>
                    </button>
                  </li>
                ))}
              </ul>
            )}
          </Card>

          <div className="min-w-0 space-y-6">
            {detail.loading && !detail.data ? <Loading /> : detail.data && (
              <>
                <HeaderPanel d={detail.data} />
                <Card bodyClass="p-0" title={
                  <Tabs value={tab} onChange={setTab} items={[
                    { id: 'hex', label: 'Hex görünüm' }, { id: 'strings', label: 'Strings' },
                    { id: 'search', label: 'Desen arama' }, { id: 'histogram', label: 'Byte dağılımı' },
                  ]} />
                }>
                  {tab === 'hex' && <HexView id={detail.data.evidence.id} size={detail.data.evidence.sizeBytes} offset={offset} setOffset={setOffset} magicLen={(detail.data.evidence.magicBytesHex?.length ?? 0) / 2} recognized={detail.data.evidence.signatureRecognized} />}
                  {tab === 'strings' && <StringsView id={detail.data.evidence.id} onJump={jumpTo} />}
                  {tab === 'search' && <SearchView id={detail.data.evidence.id} onJump={jumpTo} />}
                  {tab === 'histogram' && <HistogramView id={detail.data.evidence.id} />}
                </Card>
              </>
            )}
            <ErrorBox error={detail.error} />
          </div>
        </div>
      )}
    </div>
  );
}

function HeaderPanel({ d }: { d: EvidenceDetail }) {
  const e = d.evidence;
  const magic = e.magicBytesHex?.match(/.{2}/g) ?? [];
  return (
    <div className="panel p-4">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div className="min-w-0">
          <div className="flex flex-wrap items-center gap-2">
            <h2 className="truncate text-base font-semibold text-white">{e.originalFileName}</h2>
            <IntegrityBadge status={e.integrity} />
            {e.potentiallyDangerous && <Badge tone="orange">çalıştırılabilir — yalnızca okunur</Badge>}
          </div>
          <div className="mt-1 text-xs text-slate-500">{fmtBytes(e.sizeBytes)} · SHA-256 <Hash value={e.acquisitionSha256} short={24} /></div>
        </div>
        <div className="text-right">
          <div className="label">Gerçek format</div>
          <div className="text-sm font-medium text-teal-300">{e.detectedType}</div>
        </div>
      </div>
      <div className="mt-4 flex flex-wrap items-center gap-1 font-mono text-sm">
        <span className="mr-2 text-xs text-slate-500">Magic bytes:</span>
        {magic.slice(0, 16).map((b, i) => (
          <span key={i} className={cx('rounded px-1.5 py-0.5', i < 8 ? 'bg-teal-500/15 text-teal-300' : 'bg-ink-800 text-slate-400')}>{b}</span>
        ))}
      </div>
      <div className={cx('mt-3 flex items-start gap-2 rounded-lg border px-3 py-2 text-sm',
        !e.signatureRecognized ? 'border-amber-500/40 bg-amber-500/10 text-amber-300'
          : e.extensionMismatch ? 'border-alert-500/40 bg-alert-500/10 text-alert-400'
            : 'border-teal-500/30 bg-teal-500/5 text-teal-200')}>
        {(!e.signatureRecognized || e.extensionMismatch) && <AlertTriangle size={15} className="mt-0.5 shrink-0" />}
        <span>{d.signatureExplanation}</span>
      </div>
    </div>
  );
}

const PAGE_SIZES = [256, 512, 1024, 2048];

function HexView({ id, size, offset, setOffset, magicLen, recognized }: {
  id: number; size: number; offset: number; setOffset: (n: number) => void; magicLen: number; recognized: boolean;
}) {
  const [pageSize, setPageSize] = useState(512);
  const [page, setPage] = useState<HexPage | null>(null);
  const [error, setError] = useState<Error | null>(null);
  const [loading, setLoading] = useState(false);
  const [hover, setHover] = useState<number | null>(null);
  const [goto, setGoto] = useState('');

  useEffect(() => {
    let cancelled = false;
    setLoading(true);
    api.hex(id, offset, pageSize)
      .then((p) => { if (!cancelled) { setPage(p); setError(null); } })
      .catch((e) => { if (!cancelled) setError(e); })
      .finally(() => { if (!cancelled) setLoading(false); });
    return () => { cancelled = true; };
  }, [id, offset, pageSize]);

  const lastPage = Math.max(0, Math.floor((size - 1) / pageSize) * pageSize);
  const doGoto = () => {
    const raw = goto.trim().toLowerCase();
    const n = raw.startsWith('0x') ? parseInt(raw.slice(2), 16) : /^[0-9a-f]+$/.test(raw) && /[a-f]/.test(raw) ? parseInt(raw, 16) : parseInt(raw, 10);
    if (Number.isFinite(n) && n >= 0 && n < size) setOffset(Math.floor(n / 16) * 16);
    else setError(new Error(`Geçersiz offset: ${goto} (0 – ${size - 1})`));
  };

  const hoverByte = useMemo(() => {
    if (hover == null || !page) return null;
    const row = page.rows.find((r) => hover >= r.offset && hover < r.offset + r.hex.length);
    if (!row) return null;
    const hx = row.hex[hover - row.offset];
    const v = parseInt(hx, 16);
    return { offset: hover, hex: hx, dec: v, bin: v.toString(2).padStart(8, '0'), char: v >= 32 && v < 127 ? String.fromCharCode(v) : '·' };
  }, [hover, page]);

  return (
    <div>
      <div className="flex flex-wrap items-center gap-2 border-b border-ink-700 px-4 py-3">
        <div className="flex items-center gap-1">
          <button className="btn-ghost px-2 py-1.5" disabled={offset === 0} onClick={() => setOffset(0)} title="Başa"><ChevronsLeft size={15} /></button>
          <button className="btn-ghost px-2 py-1.5" disabled={offset === 0} onClick={() => setOffset(Math.max(0, offset - pageSize))} title="Önceki"><ChevronLeft size={15} /></button>
          <button className="btn-ghost px-2 py-1.5" disabled={offset + pageSize >= size} onClick={() => setOffset(offset + pageSize)} title="Sonraki"><ChevronRight size={15} /></button>
          <button className="btn-ghost px-2 py-1.5" disabled={offset >= lastPage} onClick={() => setOffset(lastPage)} title="Sona"><ChevronsRight size={15} /></button>
        </div>
        <select className="input w-auto py-1.5" value={pageSize} onChange={(e) => { setPageSize(Number(e.target.value)); }}>
          {PAGE_SIZES.map((s) => <option key={s} value={s}>{s} byte/sayfa</option>)}
        </select>
        <div className="flex items-center gap-1">
          <input className="input w-36 py-1.5 font-mono" placeholder="0x1F0 / 496" value={goto} onChange={(e) => setGoto(e.target.value)} onKeyDown={(e) => e.key === 'Enter' && doGoto()} />
          <button className="btn-ghost px-2.5 py-1.5" onClick={doGoto}><CornerDownRight size={14} /> Git</button>
        </div>
        <div className="ml-auto font-mono text-xs text-slate-500">
          0x{hexOffset(offset)} – 0x{hexOffset(Math.min(size, offset + pageSize) - 1)} / 0x{hexOffset(size)} {loading && <Spinner size={12} className="ml-1 inline" />}
        </div>
      </div>

      {!recognized && (
        <div className="mx-4 mt-3 rounded-lg border border-amber-500/30 bg-amber-500/5 px-3 py-2 text-xs text-amber-300">
          Desteklenmeyen / tanınmayan format: yapı ayrıştırılamadı. Ham byte'lar yine de incelenebilir.
        </div>
      )}
      {error && <div className="p-4"><ErrorBox error={error} /></div>}

      {page && (
        <div className="overflow-x-auto p-4">
          <table className="font-mono text-[12.5px] leading-6" onMouseLeave={() => setHover(null)}>
            <thead>
              <tr className="text-slate-600">
                <th className="pr-4 text-left font-normal">Offset</th>
                {Array.from({ length: 16 }, (_, i) => <th key={i} className={cx('w-[1.9rem] text-center font-normal', i === 8 && 'pl-2')}>{i.toString(16).toUpperCase().padStart(2, '0')}</th>)}
                <th className="pl-5 text-left font-normal">ASCII</th>
              </tr>
            </thead>
            <tbody>
              {page.rows.map((r) => (
                <tr key={r.offset} className="hover:bg-ink-800/50">
                  <td className="pr-4 text-sky-400/70">{hexOffset(r.offset)}</td>
                  {Array.from({ length: 16 }, (_, i) => {
                    const abs = r.offset + i;
                    const b = r.hex[i];
                    const isMagic = abs < Math.min(magicLen, 8);
                    return (
                      <td key={i} onMouseEnter={() => b && setHover(abs)}
                        className={cx('cursor-default text-center', i === 8 && 'pl-2',
                          !b ? '' : hover === abs ? 'rounded bg-teal-400 text-ink-950' : isMagic ? 'text-teal-300' : b === '00' ? 'text-slate-600' : 'text-slate-300')}>
                        {b ?? ''}
                      </td>
                    );
                  })}
                  <td className="whitespace-pre pl-5 text-slate-400">
                    {r.ascii.split('').map((ch, i) => (
                      <span key={i} onMouseEnter={() => setHover(r.offset + i)}
                        className={cx(hover === r.offset + i ? 'rounded bg-teal-400 text-ink-950' : ch === '.' ? 'text-slate-600' : '')}>{ch}</span>
                    ))}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      <div className="flex h-9 items-center gap-6 border-t border-ink-700 px-4 font-mono text-xs text-slate-400">
        {hoverByte ? (
          <>
            <span>offset <span className="text-teal-300">0x{hexOffset(hoverByte.offset)}</span> ({hoverByte.offset})</span>
            <span>hex <span className="text-slate-100">{hoverByte.hex}</span></span>
            <span>dec <span className="text-slate-100">{hoverByte.dec}</span></span>
            <span>bin <span className="text-slate-100">{hoverByte.bin}</span></span>
            <span>char <span className="text-slate-100">{hoverByte.char}</span></span>
          </>
        ) : <span className="text-slate-600">Bir byte'ın üzerine gelerek ayrıntıları görün · teal: dosya imzası (magic bytes)</span>}
      </div>
    </div>
  );
}

function StringsView({ id, onJump }: { id: number; onJump: (o: number) => void }) {
  const [minLen, setMinLen] = useState(4);
  const [filter, setFilter] = useState('');
  const { data, error, loading } = useAsync(() => api.strings(id, minLen, 1000), [id, minLen]);
  const shown = (data ?? []).filter((s: ExtractedString) => !filter || s.value.toLowerCase().includes(filter.toLowerCase()));
  return (
    <div>
      <div className="flex flex-wrap items-center gap-2 border-b border-ink-700 px-4 py-3">
        <label className="text-xs text-slate-400">En az uzunluk</label>
        <select className="input w-auto py-1.5" value={minLen} onChange={(e) => setMinLen(Number(e.target.value))}>{[3, 4, 6, 8, 12].map((n) => <option key={n}>{n}</option>)}</select>
        <input className="input w-60 py-1.5" placeholder="Filtrele (ör. http, passwd)" value={filter} onChange={(e) => setFilter(e.target.value)} />
        <span className="ml-auto text-xs text-slate-500">{shown.length} string</span>
      </div>
      <ErrorBox error={error} />
      {loading && !data ? <Loading /> : (
        <div className="max-h-[60vh] overflow-y-auto">
          <table className="w-full font-mono text-xs">
            <tbody>
              {shown.map((s) => (
                <tr key={s.offset} className="table-row cursor-pointer" onClick={() => onJump(Math.floor(s.offset / 16) * 16)}>
                  <td className="w-28 text-sky-400/70">0x{hexOffset(s.offset)}</td>
                  <td className="break-all text-slate-200">{s.value}</td>
                </tr>
              ))}
            </tbody>
          </table>
          {shown.length === 0 && <EmptyState title="String bulunamadı" />}
        </div>
      )}
    </div>
  );
}

function SearchView({ id, onJump }: { id: number; onJump: (o: number) => void }) {
  const [q, setQ] = useState('');
  const [mode, setMode] = useState<'ascii' | 'hex'>('ascii');
  const [hits, setHits] = useState<SearchHit[] | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<Error | null>(null);

  const run = async () => {
    if (!q.trim()) return;
    setBusy(true); setError(null);
    try { setHits(await api.search(id, q, mode)); } catch (e) { setError(e as Error); setHits(null); } finally { setBusy(false); }
  };

  return (
    <div>
      <div className="flex flex-wrap items-center gap-2 border-b border-ink-700 px-4 py-3">
        <Tabs value={mode} onChange={setMode} items={[{ id: 'ascii', label: 'ASCII / UTF-8' }, { id: 'hex', label: 'Hex byte' }]} />
        <input className="input w-72 py-1.5 font-mono" placeholder={mode === 'hex' ? '4D 5A 90 00' : 'password'} value={q}
          onChange={(e) => setQ(e.target.value)} onKeyDown={(e) => e.key === 'Enter' && run()} />
        <button className="btn-primary py-1.5" onClick={run} disabled={busy}>{busy ? <Spinner size={14} /> : <Search size={14} />} Ara</button>
        <span className="text-xs text-slate-500">Stream üzerinde, tampon sınırlarında örtüşmeli arama</span>
      </div>
      <div className="p-4">
        <ErrorBox error={error} />
        {hits && (hits.length === 0 ? <EmptyState title="Eşleşme yok" /> : (
          <table className="w-full font-mono text-xs">
            <thead className="table-head"><tr><th>Offset</th><th>Bağlam</th></tr></thead>
            <tbody>
              {hits.map((h) => (
                <tr key={h.offset} className="table-row cursor-pointer" onClick={() => onJump(Math.floor(h.offset / 16) * 16)}>
                  <td className="text-teal-300">0x{hexOffset(h.offset)} <span className="text-slate-600">({h.offset})</span></td>
                  <td className="whitespace-pre text-slate-300">{h.context}</td>
                </tr>
              ))}
            </tbody>
          </table>
        ))}
      </div>
    </div>
  );
}

function HistogramView({ id }: { id: number }) {
  const { data, error, loading } = useAsync(() => api.histogram(id), [id]);
  const bins = useMemo(() => (data?.histogram ?? []).map((count, b) => ({ b, count })), [data]);
  if (loading && !data) return <Loading label="Dosya stream olarak taranıyor…" />;
  if (error) return <div className="p-4"><ErrorBox error={error} /></div>;
  if (!data) return null;
  return (
    <div className="p-4">
      <div className="mb-3 flex flex-wrap items-baseline gap-6">
        <div><div className="label">Shannon entropisi</div><div className="text-2xl font-semibold tabular-nums text-white">{data.entropy.toFixed(4)} <span className="text-sm text-slate-500">/ 8 bit</span></div></div>
        <div className="text-xs text-slate-500">
          {data.entropy > 7.5 ? 'Çok yüksek: sıkıştırılmış veya şifrelenmiş veri olabilir.' : data.entropy > 6 ? 'Yüksek: ikili/karışık içerik.' : data.entropy > 3.5 ? 'Orta: metin veya yapılandırılmış veri.' : 'Düşük: tekrarlı/seyrek veri.'}
        </div>
      </div>
      <div className="h-64">
        <ResponsiveContainer>
          <BarChart data={bins} margin={{ top: 4, right: 4, left: -10, bottom: 0 }} barCategoryGap={0}>
            <CartesianGrid {...gridProps} />
            <XAxis dataKey="b" {...axisProps} ticks={[0, 32, 64, 96, 128, 160, 192, 224, 255]} tickFormatter={(v: number) => `0x${v.toString(16).toUpperCase().padStart(2, '0')}`} />
            <YAxis {...axisProps} allowDecimals={false} />
            <Tooltip cursor={{ fill: 'rgba(45,212,191,.08)' }} content={({ active, payload }) => {
              const p = payload?.[0]?.payload;
              return <ChartTooltip active={active} title={p && `Byte 0x${p.b.toString(16).toUpperCase().padStart(2, '0')} ${p.b >= 32 && p.b < 127 ? `('${String.fromCharCode(p.b)}')` : ''}`}
                rows={p ? [{ label: 'Adet', value: p.count.toLocaleString('tr-TR'), color: 'var(--series-1)' }, { label: 'Oran', value: `%${((p.count / data.length) * 100).toFixed(2)}` }] : []} />;
            }} />
            <Bar dataKey="count" fill="var(--series-1)" isAnimationActive animationDuration={700} />
          </BarChart>
        </ResponsiveContainer>
      </div>
    </div>
  );
}
