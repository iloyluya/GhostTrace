import { useEffect, useRef } from 'react';
import { Ban, CheckCircle2, XCircle } from 'lucide-react';
import { api } from '../lib/api';
import { useRealtime } from '../lib/realtime';
import { ProgressBar, Spinner, useToast } from './ui';

/** Arka plan işinin (ör. paralel toplu doğrulama) canlı ilerlemesi ve iptal düğmesi. */
export function JobProgressPanel({ jobId, onDone }: { jobId: string; onDone?: () => void }) {
  const { jobs } = useRealtime();
  const toast = useToast();
  const job = jobs[jobId];
  const notified = useRef(false);

  useEffect(() => {
    if (job && job.state !== 'Running' && !notified.current) {
      notified.current = true;
      onDone?.();
      toast(job.message ?? 'İş tamamlandı', job.state === 'Completed' ? 'success' : job.state === 'Cancelled' ? 'info' : 'error');
    }
  }, [job, onDone, toast]);

  if (!job) return <div className="flex items-center gap-2 text-sm text-slate-400"><Spinner /> İş başlatılıyor…</div>;
  const running = job.state === 'Running';

  return (
    <div className="space-y-2">
      <div className="flex items-center justify-between gap-3 text-sm">
        <div className="flex items-center gap-2">
          {running ? <Spinner /> : job.state === 'Completed' ? <CheckCircle2 size={16} className="text-teal-400" /> : <XCircle size={16} className="text-alert-400" />}
          <span className="text-slate-200">{job.description}</span>
          <span className="font-mono text-xs text-slate-500">{job.id}</span>
        </div>
        <div className="flex items-center gap-3">
          <span className="font-mono text-xs tabular-nums text-slate-400">{job.processed}/{job.total} · %{job.percent}</span>
          {running && (
            <button className="btn-danger px-2 py-1 text-xs" onClick={() => api.cancelJob(job.id).catch((e) => toast(e.message, 'error'))}>
              <Ban size={13} /> İptal (CancellationToken)
            </button>
          )}
        </div>
      </div>
      <ProgressBar value={job.percent} tone={job.state === 'Failed' ? 'red' : 'teal'} />
      {job.message && <div className="font-mono text-xs text-slate-500">{job.message}</div>}
    </div>
  );
}
