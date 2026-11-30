import type {
  CaseDetail, CaseSummary, CaseNote, ChallengeDetail, ChallengeOverview, Dashboard, Evidence, EvidenceDetail,
  ExtractedString, Finding, HexPage, Job, LogEntry, LogFile, LogStats, Paged, RelatedEvent, Report, SearchHit,
  SubmitResult, TimelineResult, VerifyResult, Activity,
} from './types';

/** Backend'in ProblemDetails yanıtından üretilen hata. */
export class ApiError extends Error {
  constructor(public status: number, public title: string, message: string) {
    super(message);
  }
}

async function parseError(res: Response): Promise<ApiError> {
  try {
    const body = await res.json();
    return new ApiError(res.status, body.title ?? 'Hata', body.detail ?? res.statusText);
  } catch {
    return new ApiError(res.status, 'Hata', res.statusText || 'Sunucuya ulaşılamadı');
  }
}

async function request<T>(method: string, url: string, body?: unknown, signal?: AbortSignal): Promise<T> {
  let res: Response;
  try {
    res = await fetch(url, {
      method,
      signal,
      headers: body !== undefined ? { 'Content-Type': 'application/json' } : undefined,
      body: body !== undefined ? JSON.stringify(body) : undefined,
    });
  } catch (e) {
    if ((e as Error).name === 'AbortError') throw e;
    throw new ApiError(0, 'Bağlantı hatası', 'Backend API çalışmıyor olabilir (http://localhost:5080).');
  }
  if (!res.ok) throw await parseError(res);
  if (res.status === 204 || res.status === 202) return undefined as T;
  return (await res.json()) as T;
}

const get = <T,>(url: string, signal?: AbortSignal) => request<T>('GET', url, undefined, signal);
const post = <T,>(url: string, body?: unknown) => request<T>('POST', url, body ?? {});
const put = <T,>(url: string, body: unknown) => request<T>('PUT', url, body);
const del = (url: string) => request<void>('DELETE', url);

function qs(params: Record<string, unknown>): string {
  const p = new URLSearchParams();
  for (const [k, v] of Object.entries(params)) {
    if (v === undefined || v === null || v === '' || v === false) continue;
    p.set(k, String(v));
  }
  const s = p.toString();
  return s ? `?${s}` : '';
}

/**
 * XHR ile dosya yükleme — fetch() yükleme ilerlemesi raporlamadığı için.
 * Dosya multipart/form-data olarak gönderilir; backend gövdeyi stream olarak okur.
 */
export function uploadFile<T>(url: string, file: File, onProgress?: (pct: number) => void, signal?: AbortSignal): Promise<T> {
  return new Promise((resolve, reject) => {
    const xhr = new XMLHttpRequest();
    xhr.open('POST', url);
    xhr.upload.onprogress = (e) => {
      if (e.lengthComputable && onProgress) onProgress((e.loaded / e.total) * 100);
    };
    xhr.onload = () => {
      let body: any = null;
      try { body = JSON.parse(xhr.responseText); } catch { /* boş yanıt */ }
      if (xhr.status >= 200 && xhr.status < 300) resolve(body as T);
      else reject(new ApiError(xhr.status, body?.title ?? 'Yükleme hatası', body?.detail ?? `HTTP ${xhr.status}`));
    };
    xhr.onerror = () => reject(new ApiError(0, 'Bağlantı hatası', 'Yükleme sırasında bağlantı koptu.'));
    xhr.onabort = () => reject(new ApiError(0, 'İptal edildi', 'Yükleme iptal edildi.'));
    signal?.addEventListener('abort', () => xhr.abort());
    const form = new FormData();
    form.append('file', file, file.name);
    xhr.send(form);
  });
}

export interface CaseInput {
  title: string;
  description: string;
  status?: string;
  priority?: string;
  investigator: string;
  tags?: string[];
}

export interface LogFilter {
  from?: string;
  to?: string;
  eventType?: string;
  ip?: string;
  user?: string;
  flag?: string;
  severity?: string;
  search?: string;
  flaggedOnly?: boolean;
  logFileId?: number;
  page?: number;
  pageSize?: number;
}

export interface TimelineFilter {
  from?: string;
  to?: string;
  sources?: string;
  minSeverity?: string;
  search?: string;
  ip?: string;
  user?: string;
  scope?: 'significant' | 'all';
  limit?: number;
}

export const api = {
  dashboard: (signal?: AbortSignal) => get<Dashboard>('/api/dashboard', signal),

  // Vakalar
  cases: (p: { status?: string; search?: string; includeArchived?: boolean } = {}) => get<CaseSummary[]>(`/api/cases${qs(p)}`),
  case: (id: number) => get<CaseDetail>(`/api/cases/${id}`),
  createCase: (c: CaseInput) => post<CaseSummary>('/api/cases', c),
  updateCase: (id: number, c: CaseInput) => put<CaseSummary>(`/api/cases/${id}`, c),
  archiveCase: (id: number) => post<CaseSummary>(`/api/cases/${id}/archive`),
  restoreCase: (id: number) => post<CaseSummary>(`/api/cases/${id}/restore`),
  deleteCase: (id: number) => del(`/api/cases/${id}`),
  addNote: (id: number, author: string, content: string) => post<CaseNote>(`/api/cases/${id}/notes`, { author, content }),
  deleteNote: (id: number, noteId: number) => del(`/api/cases/${id}/notes/${noteId}`),
  findings: (id: number) => get<Finding[]>(`/api/cases/${id}/findings`),

  // Deliller
  evidence: (caseId?: number) => get<Evidence[]>(`/api/evidence${qs({ caseId })}`),
  evidenceDetail: (id: number) => get<EvidenceDetail>(`/api/evidence/${id}`),
  uploadEvidence: (caseId: number, file: File, onProgress?: (p: number) => void, signal?: AbortSignal) =>
    uploadFile<Evidence>(`/api/cases/${caseId}/evidence${qs({ lastModified: file.lastModified })}`, file, onProgress, signal),
  verify: (id: number) => post<VerifyResult>(`/api/evidence/${id}/verify`),
  reanalyze: (id: number) => post<Evidence>(`/api/evidence/${id}/reanalyze`),
  verifyAll: (caseId: number) => post<Job>(`/api/cases/${caseId}/evidence/verify-all`),
  deleteEvidence: (id: number) => del(`/api/evidence/${id}`),
  hex: (id: number, offset: number, length: number) => get<HexPage>(`/api/evidence/${id}/hex${qs({ offset, length })}`),
  strings: (id: number, minLength = 4, max = 500) => get<ExtractedString[]>(`/api/evidence/${id}/strings${qs({ minLength, max })}`),
  search: (id: number, q: string, mode: 'ascii' | 'hex') => get<SearchHit[]>(`/api/evidence/${id}/search${qs({ q, mode })}`),
  histogram: (id: number) => get<{ entropy: number; length: number; histogram: number[] }>(`/api/evidence/${id}/histogram`),
  evidenceDownloadUrl: (id: number) => `/api/evidence/${id}/download`,

  // Loglar
  logFiles: (caseId: number) => get<LogFile[]>(`/api/cases/${caseId}/logs`),
  uploadLog: (caseId: number, file: File, format: string, year: number | undefined, onProgress?: (p: number) => void) =>
    uploadFile<LogFile>(`/api/cases/${caseId}/logs${qs({ format, year })}`, file, onProgress),
  logEntries: (caseId: number, f: LogFilter, signal?: AbortSignal) => get<Paged<LogEntry>>(`/api/cases/${caseId}/logs/entries${qs({ ...f })}`, signal),
  logStats: (caseId: number, logFileId?: number) => get<LogStats>(`/api/cases/${caseId}/logs/stats${qs({ logFileId })}`),
  deleteLogFile: (id: number) => del(`/api/logs/${id}`),
  logMeta: () => get<{ formats: string[]; eventTypes: string[]; flags: string[] }>('/api/logs/meta'),

  // Zaman çizelgesi
  timeline: (caseId: number, f: TimelineFilter, signal?: AbortSignal) => get<TimelineResult>(`/api/cases/${caseId}/timeline${qs({ ...f })}`, signal),
  related: (caseId: number, eventId: string, windowMinutes: number) =>
    get<RelatedEvent[]>(`/api/cases/${caseId}/timeline/related${qs({ eventId, windowMinutes })}`),

  // Raporlar
  reports: (caseId?: number) => get<Report[]>(`/api/reports${qs({ caseId })}`),
  generateReport: (caseId: number, opts: Record<string, unknown>) => post<Report>(`/api/cases/${caseId}/reports`, opts),
  deleteReport: (id: number) => del(`/api/reports/${id}`),
  reportUrl: (id: number, inline = false) => `/api/reports/${id}/download${inline ? '?inline=true' : ''}`,

  // Challenge
  challenges: () => get<ChallengeOverview>('/api/challenges'),
  challenge: (id: string) => get<ChallengeDetail>(`/api/challenges/${id}`),
  answer: (id: string, taskId: string, answer: string) => post<SubmitResult>(`/api/challenges/${id}/tasks/${taskId}/answer`, { answer }),
  hint: (id: string, taskId: string) => post<{ hint: string }>(`/api/challenges/${id}/tasks/${taskId}/hint`),
  loadChallenge: (id: string) => post<CaseSummary>(`/api/challenges/${id}/load`),
  resetChallenge: (id: string) => post<void>(`/api/challenges/${id}/reset`),
  challengeFileUrl: (id: string, name: string) => `/api/challenges/${id}/files/${encodeURIComponent(name)}`,

  // Sistem
  activity: (p: { take?: number; category?: string; level?: string; caseId?: number } = {}) => get<Activity[]>(`/api/activity${qs(p)}`),
  jobs: () => get<Job[]>('/api/jobs'),
  cancelJob: (id: string) => del(`/api/jobs/${id}`),
  systemInfo: () => get<any>('/api/system/info'),
};
