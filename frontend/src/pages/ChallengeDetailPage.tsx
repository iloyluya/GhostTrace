import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { ArrowLeft, CheckCircle2, Download, FolderInput, Lightbulb, RotateCcw, Send, XCircle } from 'lucide-react';
import { api } from '../lib/api';
import { useAsync } from '../lib/hooks';
import { fmtBytes } from '../lib/format';
import type { ChallengeTask } from '../lib/types';
import { Badge, Card, ConfirmDialog, cx, ErrorBox, Loading, ProgressBar, Spinner, useToast } from '../components/ui';

export default function ChallengeDetailPage() {
  const id = useParams().id!;
  const nav = useNavigate();
  const toast = useToast();
  const { data, error, loading, reload } = useAsync(() => api.challenge(id), [id]);
  const [loadingCase, setLoadingCase] = useState(false);
  const [confirmReset, setConfirmReset] = useState(false);

  if (loading && !data) return <Loading />;
  if (error && !data) return <ErrorBox error={error} />;
  if (!data) return null;
  const s = data.summary;

  const loadCase = async () => {
    setLoadingCase(true);
    try {
      const c = await api.loadChallenge(id);
      toast(`Senaryo dosyaları ${c.caseNumber} vakasına yüklendi; analiz arka planda sürüyor`, 'success');
      nav(`/cases/${c.id}`);
    } catch (e) { toast((e as Error).message, 'error'); } finally { setLoadingCase(false); }
  };

  return (
    <div className="space-y-6">
      <Link to="/challenges" className="inline-flex items-center gap-1.5 text-xs text-slate-400 hover:text-teal-300"><ArrowLeft size={14} /> Senaryolar</Link>

      <div className="panel relative overflow-hidden p-6">
        <div className="pointer-events-none absolute inset-0 bg-[repeating-linear-gradient(0deg,transparent,transparent_3px,rgba(45,212,191,.025)_3px,rgba(45,212,191,.025)_4px)]" />
        <div className="relative">
          <div className="flex flex-wrap items-center gap-2">
            <span className="font-mono text-xs tracking-[0.25em] text-teal-400">{s.codename}</span>
            <Badge tone="violet">KURGUSAL SENARYO</Badge>
            <Badge>{s.difficulty}</Badge><Badge>{s.category}</Badge>
          </div>
          <h1 className="mt-2 text-2xl font-semibold text-white">{s.title}</h1>
          <p className="mt-3 max-w-3xl text-sm leading-relaxed text-slate-300">{data.briefing}</p>
          <div className="mt-5 flex flex-wrap items-center gap-3">
            {s.linkedCaseId
              ? <Link className="btn-primary" to={`/cases/${s.linkedCaseId}`}><FolderInput size={15} /> Bağlı vakayı aç</Link>
              : <button className="btn-primary" onClick={loadCase} disabled={loadingCase}>{loadingCase ? <Spinner size={14} /> : <FolderInput size={15} />} Dosyaları vakaya yükle</button>}
            <button className="btn-ghost" onClick={() => setConfirmReset(true)}><RotateCcw size={15} /> İlerlemeyi sıfırla</button>
            <div className="ml-auto min-w-[200px]">
              <div className="mb-1 flex justify-between text-xs text-slate-400"><span>{s.solvedTasks}/{s.taskCount} görev</span><span className="font-mono text-teal-300">{s.earned}/{s.totalPoints} p</span></div>
              <ProgressBar value={(s.earned / s.totalPoints) * 100} />
            </div>
          </div>
        </div>
      </div>

      <div className="grid grid-cols-1 gap-6 xl:grid-cols-[1fr,380px]">
        <div className="space-y-4">
          {data.tasks.map((t, i) => <TaskCard key={t.id} index={i + 1} challengeId={id} task={t} onChange={reload} />)}
        </div>
        <div className="space-y-6">
          <Card title="Hedefler">
            <ul className="space-y-2 text-sm text-slate-300">{data.objectives.map((o) => <li key={o} className="flex gap-2"><span className="text-teal-400">▸</span>{o}</li>)}</ul>
            <div className="label mb-2 mt-4">Önerilen araçlar</div>
            <div className="flex flex-wrap gap-1.5">{data.recommendedTools.map((t) => <Badge key={t} tone="teal">{t}</Badge>)}</div>
          </Card>
          <Card title="Delil dosyaları" bodyClass="p-2">
            <ul className="space-y-1">
              {data.files.map((f) => (
                <li key={f.name} className="flex items-start gap-2 rounded-lg px-2.5 py-2 hover:bg-ink-800">
                  <div className="min-w-0 flex-1">
                    <div className="flex items-center gap-2"><span className="truncate font-mono text-sm text-slate-200">{f.name}</span><Badge tone={f.kind === 'log' ? 'blue' : 'slate'}>{f.kind === 'log' ? 'log' : 'delil'}</Badge></div>
                    <div className="text-xs text-slate-500">{f.description}</div>
                    <div className="font-mono text-[10px] text-slate-600">{fmtBytes(f.size)} · sha256 {f.sha256.slice(0, 16)}…</div>
                  </div>
                  <a className="mt-1 text-slate-500 hover:text-teal-300" href={api.challengeFileUrl(id, f.name)} title="İndir"><Download size={15} /></a>
                </li>
              ))}
            </ul>
          </Card>
        </div>
      </div>
      <ConfirmDialog open={confirmReset} onClose={() => setConfirmReset(false)} title="İlerlemeyi sıfırla" confirmLabel="Sıfırla" danger
        message="Bu senaryodaki tüm cevaplar, ipuçları ve puanlar silinecek." onConfirm={async () => { await api.resetChallenge(id); reload(); }} />
    </div>
  );
}

function TaskCard({ index, challengeId, task, onChange }: { index: number; challengeId: string; task: ChallengeTask; onChange: () => void }) {
  const toast = useToast();
  const [answer, setAnswer] = useState('');
  const [busy, setBusy] = useState(false);
  const [feedback, setFeedback] = useState<{ ok: boolean; msg: string } | null>(null);
  const [hint, setHint] = useState<string | null>(task.hint);

  const submit = async () => {
    if (!answer.trim()) return;
    setBusy(true);
    try {
      const r = await api.answer(challengeId, task.id, answer);
      setFeedback({ ok: r.correct, msg: r.message });
      if (r.correct) { toast(r.message, 'success'); onChange(); }
    } catch (e) { toast((e as Error).message, 'error'); } finally { setBusy(false); }
  };

  return (
    <div className={cx('panel p-5 transition', task.solved && 'border-teal-500/40')}>
      <div className="flex items-start gap-4">
        <div className={cx('grid h-8 w-8 shrink-0 place-items-center rounded-lg font-mono text-sm',
          task.solved ? 'bg-teal-500 text-ink-950' : 'border border-ink-600 text-slate-400')}>
          {task.solved ? <CheckCircle2 size={16} /> : index}
        </div>
        <div className="min-w-0 flex-1">
          <div className="flex flex-wrap items-start justify-between gap-2">
            <h3 className="font-medium text-slate-100">{task.question}</h3>
            <span className="shrink-0 font-mono text-xs text-slate-400">{task.solved ? <span className="text-teal-300">+{task.earned}</span> : task.points} p</span>
          </div>
          <div className="mt-1 text-xs text-slate-500">Biçim: {task.answerFormat}{task.wrongAttempts > 0 && ` · ${task.wrongAttempts} yanlış deneme`}</div>

          {task.solved ? (
            <div className="mt-3 rounded-lg border border-teal-500/30 bg-teal-500/5 p-3 text-sm">
              <div className="font-mono text-teal-300">✓ {task.solvedAnswer}</div>
              <div className="mt-1 text-slate-400">{task.explanation}</div>
            </div>
          ) : (
            <>
              <div className="mt-3 flex gap-2">
                <input className="input font-mono" value={answer} onChange={(e) => { setAnswer(e.target.value); setFeedback(null); }}
                  onKeyDown={(e) => e.key === 'Enter' && submit()} placeholder="Cevabınız…" maxLength={200} />
                <button className="btn-primary" onClick={submit} disabled={busy || !answer.trim()}>{busy ? <Spinner size={14} /> : <Send size={15} />} Gönder</button>
              </div>
              {feedback && !feedback.ok && <div className="mt-2 flex items-center gap-1.5 text-sm text-alert-400"><XCircle size={14} /> {feedback.msg}</div>}
              {hint ? (
                <div className="mt-3 flex gap-2 rounded-lg border border-amber-500/30 bg-amber-500/5 p-3 text-sm text-amber-200"><Lightbulb size={15} className="mt-0.5 shrink-0" />{hint}</div>
              ) : (
                <button className="mt-3 inline-flex items-center gap-1.5 text-xs text-slate-500 hover:text-amber-300" onClick={async () => {
                  try { const r = await api.hint(challengeId, task.id); setHint(r.hint); } catch (e) { toast((e as Error).message, 'error'); }
                }}><Lightbulb size={13} /> İpucu göster (−%30 puan)</button>
              )}
            </>
          )}
        </div>
      </div>
    </div>
  );
}
