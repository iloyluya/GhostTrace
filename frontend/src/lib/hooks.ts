import { useCallback, useEffect, useRef, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { api } from './api';
import type { CaseSummary } from './types';

/** Asenkron veri yükleme; bileşen kaldırılınca veya bağımlılık değişince istek iptal edilir. */
export function useAsync<T>(fn: (signal: AbortSignal) => Promise<T>, deps: unknown[]) {
  const [data, setData] = useState<T | null>(null);
  const [error, setError] = useState<Error | null>(null);
  const [loading, setLoading] = useState(true);
  const [tick, setTick] = useState(0);
  const fnRef = useRef(fn);
  fnRef.current = fn;

  useEffect(() => {
    const ctrl = new AbortController();
    setLoading(true);
    fnRef.current(ctrl.signal)
      .then((d) => { if (!ctrl.signal.aborted) { setData(d); setError(null); } })
      .catch((e: Error) => { if (!ctrl.signal.aborted && e.name !== 'AbortError') setError(e); })
      .finally(() => { if (!ctrl.signal.aborted) setLoading(false); });
    return () => ctrl.abort();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [...deps, tick]);

  const reload = useCallback(() => setTick((t) => t + 1), []);
  return { data, error, loading, reload, setData };
}

const LAST_CASE_KEY = 'ghosttrace.lastCase';

/**
 * Seçili vaka URL'de (?case=ID) tutulur; böylece sayfalar arası geçişte ve yenilemede korunur.
 * URL'de yoksa son seçilen vaka kullanılır.
 */
export function useSelectedCase() {
  const [params, setParams] = useSearchParams();
  const [cases, setCases] = useState<CaseSummary[]>([]);
  const fromUrl = Number(params.get('case')) || null;

  useEffect(() => {
    api.cases({ includeArchived: true }).then(setCases).catch(() => setCases([]));
  }, []);

  let caseId = fromUrl;
  if (!caseId) {
    try {
      const stored = Number(localStorage.getItem(LAST_CASE_KEY));
      if (stored && cases.some((c) => c.id === stored)) caseId = stored;
    } catch { /* depolama kullanılamıyor */ }
    if (!caseId && cases.length > 0) caseId = cases[0].id;
  }

  const setCaseId = useCallback((id: number) => {
    try { localStorage.setItem(LAST_CASE_KEY, String(id)); } catch { /* yoksay */ }
    setParams((p) => {
      const next = new URLSearchParams(p);
      next.set('case', String(id));
      next.delete('evidence');
      return next;
    });
  }, [setParams]);

  useEffect(() => {
    if (caseId) try { localStorage.setItem(LAST_CASE_KEY, String(caseId)); } catch { /* yoksay */ }
  }, [caseId]);

  return { caseId, setCaseId, cases, selected: cases.find((c) => c.id === caseId) ?? null };
}

export function useDebounced<T>(value: T, ms = 350): T {
  const [v, setV] = useState(value);
  useEffect(() => {
    const t = window.setTimeout(() => setV(value), ms);
    return () => window.clearTimeout(t);
  }, [value, ms]);
  return v;
}
