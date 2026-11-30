import { createContext, useContext, useEffect, useRef, useState, type ReactNode } from 'react';
import * as signalR from '@microsoft/signalr';
import type { Activity, Job } from './types';

export interface AnalysisProgress { evidenceId: number; caseId: number; stage: string; percent: number }
export interface EvidenceUpdate { evidenceId: number; caseId: number; status: string; integrity: string }

type Listener<T> = (payload: T) => void;

interface RealtimeCtx {
  state: 'connecting' | 'connected' | 'reconnecting' | 'disconnected';
  activity: Activity[];
  jobs: Record<string, Job>;
  progress: Record<number, AnalysisProgress>;
  /** Her "statsChanged" / "evidenceUpdated" olayında artan sayaç — sayfalar veriyi yeniden çekmek için dinler. */
  revision: number;
  onEvidenceUpdated: (fn: Listener<EvidenceUpdate>) => () => void;
}

const Ctx = createContext<RealtimeCtx | null>(null);

/**
 * Tek bir SignalR bağlantısı uygulama genelinde paylaşılır. Otomatik yeniden bağlanma
 * etkindir; bağlantı durumu üst çubukta gösterilir.
 */
export function RealtimeProvider({ children }: { children: ReactNode }) {
  const [state, setState] = useState<RealtimeCtx['state']>('connecting');
  const [activity, setActivity] = useState<Activity[]>([]);
  const [jobs, setJobs] = useState<Record<string, Job>>({});
  const [progress, setProgress] = useState<Record<number, AnalysisProgress>>({});
  const [revision, setRevision] = useState(0);
  const evidenceListeners = useRef(new Set<Listener<EvidenceUpdate>>());
  const bump = useRef<number | null>(null);

  useEffect(() => {
    const conn = new signalR.HubConnectionBuilder()
      .withUrl('/hubs/forensics')
      .withAutomaticReconnect([0, 1000, 2000, 5000, 10000, 15000])
      .configureLogging(signalR.LogLevel.Warning)
      .build();

    // Kısa aralıkta gelen çok sayıda olayı tek bir yenilemeye indirger (debounce)
    const scheduleRevision = () => {
      if (bump.current !== null) return;
      bump.current = window.setTimeout(() => {
        bump.current = null;
        setRevision((r) => r + 1);
      }, 400);
    };

    conn.on('activity', (a: Activity) => setActivity((prev) => [a, ...prev].slice(0, 200)));
    conn.on('jobProgress', (j: Job) => setJobs((prev) => ({ ...prev, [j.id]: j })));
    conn.on('analysisProgress', (p: AnalysisProgress) =>
      setProgress((prev) => {
        const next = { ...prev, [p.evidenceId]: p };
        if (p.stage === 'done') delete next[p.evidenceId];
        return next;
      }));
    conn.on('evidenceUpdated', (u: EvidenceUpdate) => {
      evidenceListeners.current.forEach((fn) => fn(u));
      scheduleRevision();
    });
    conn.on('statsChanged', scheduleRevision);

    conn.onreconnecting(() => setState('reconnecting'));
    conn.onreconnected(() => setState('connected'));
    conn.onclose(() => setState('disconnected'));

    let stopped = false;
    const start = async () => {
      try {
        await conn.start();
        if (!stopped) setState('connected');
      } catch {
        if (stopped) return;
        setState('disconnected');
        window.setTimeout(start, 4000);
      }
    };
    // StrictMode geliştirmede efekti iki kez çalıştırır; başlatmayı bir tık ertelemek,
    // hemen iptal edilen ilk bağlantının müzakere ortasında kesilmesini önler.
    const startTimer = window.setTimeout(start, 0);

    return () => {
      stopped = true;
      window.clearTimeout(startTimer);
      conn.stop();
    };
  }, []);

  const value: RealtimeCtx = {
    state,
    activity,
    jobs,
    progress,
    revision,
    onEvidenceUpdated: (fn) => {
      evidenceListeners.current.add(fn);
      return () => evidenceListeners.current.delete(fn);
    },
  };
  return <Ctx.Provider value={value}>{children}</Ctx.Provider>;
}

export function useRealtime() {
  const c = useContext(Ctx);
  if (!c) throw new Error('RealtimeProvider eksik');
  return c;
}
