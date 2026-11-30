import { Link } from 'react-router-dom';
import { Award, CheckCircle2, Clock, Swords, Target } from 'lucide-react';
import { api } from '../lib/api';
import { useAsync } from '../lib/hooks';
import { Badge, Card, cx, ErrorBox, Loading, PageHeader, ProgressBar } from '../components/ui';

const diffTone = { Kolay: 'teal', Orta: 'amber', Zor: 'red' } as const;

export default function ChallengesPage() {
  const { data, error, loading } = useAsync(() => api.challenges(), []);
  if (loading && !data) return <Loading />;
  if (error && !data) return <ErrorBox error={error} />;
  if (!data) return null;
  const pct = data.maxScore ? (data.totalScore / data.maxScore) * 100 : 0;

  return (
    <div className="space-y-6">
      <PageHeader icon={<Swords size={20} />} title="Forensic Challenge Mode"
 />

      <div className="panel relative overflow-hidden p-6">
        <div className="pointer-events-none absolute -right-10 -top-10 h-48 w-48 rounded-full bg-teal-500/10 blur-3xl" />
        <div className="relative flex flex-wrap items-center gap-8">
          <div className="grid h-20 w-20 place-items-center rounded-2xl border border-teal-500/40 bg-teal-500/10 text-teal-300"><Award size={36} /></div>
          <div className="flex-1">
            <div className="label">Rütbe</div>
            <div className="text-2xl font-semibold text-white">{data.rank}</div>
            <div className="mt-3 max-w-md"><ProgressBar value={pct} /></div>
            <div className="mt-1.5 text-sm text-slate-400"><span className="font-mono text-teal-300">{data.totalScore}</span> / {data.maxScore} puan</div>
          </div>
          <div className="max-w-sm text-xs leading-relaxed text-slate-500">
            Puanlama: her yanlış deneme görevin puanını %20 düşürür (en az %40), ipucu kullanmak %30 düşürür. İlerleme veritabanında saklanır.
            Tüm senaryo verileri <span className="text-violet-300">kurgusaldır</span>.
          </div>
        </div>
      </div>

      <div className="grid grid-cols-1 gap-5 md:grid-cols-2">
        {data.challenges.map((c) => (
          <Link key={c.id} to={`/challenges/${c.id}`} className="panel panel-hover group flex flex-col p-5">
            <div className="flex items-start justify-between gap-3">
              <div>
                <div className="font-mono text-[11px] tracking-[0.2em] text-teal-400">{c.codename}</div>
                <h3 className="mt-1 text-lg font-semibold text-white group-hover:text-teal-200">{c.title}</h3>
              </div>
              {c.status === 'Completed' ? <Badge tone="teal"><CheckCircle2 size={11} /> Tamamlandı</Badge>
                : c.status === 'InProgress' ? <Badge tone="blue">Devam ediyor</Badge> : <Badge>Başlanmadı</Badge>}
            </div>
            <p className="mt-2 flex-1 text-sm text-slate-400">{c.summary}</p>
            <div className="mt-4 flex flex-wrap items-center gap-2 text-xs">
              <Badge tone={diffTone[c.difficulty as keyof typeof diffTone] ?? 'slate'}>{c.difficulty}</Badge>
              <Badge>{c.category}</Badge>
              <span className="inline-flex items-center gap-1 text-slate-500"><Clock size={12} /> ~{c.estimatedMinutes} dk</span>
              <span className="inline-flex items-center gap-1 text-slate-500"><Target size={12} /> {c.solvedTasks}/{c.taskCount} görev</span>
              <span className={cx('ml-auto font-mono', c.earned > 0 ? 'text-teal-300' : 'text-slate-500')}>{c.earned}/{c.totalPoints} p</span>
            </div>
            <div className="mt-3"><ProgressBar value={(c.solvedTasks / c.taskCount) * 100} /></div>
          </Link>
        ))}
      </div>
      <Card title="Nasıl oynanır?">
        <ol className="list-decimal space-y-1.5 pl-5 text-sm text-slate-400">
          <li>Bir senaryo seçin ve brifingi okuyun.</li>
          <li>"Dosyaları vakaya yükle" ile senaryo dosyaları gerçek analiz hattından geçirilerek yeni bir vakaya eklenir.</li>
          <li>Evidence Analyzer, Binary Inspector, Log Investigation ve Timeline modüllerini kullanarak delilleri inceleyin.</li>
          <li>Cevaplarınızı senaryo sayfasına girin; doğru cevaplar puan kazandırır.</li>
        </ol>
      </Card>
    </div>
  );
}
