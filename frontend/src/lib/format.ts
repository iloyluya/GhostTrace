import type { AnalysisStatus, CasePriority, CaseStatus, IntegrityStatus, Severity } from './types';

/** Tüm zamanlar UTC gösterilir (backend UTC'ye normalize eder). */
export function fmtDate(iso: string | null | undefined, withSeconds = true): string {
  if (!iso) return '—';
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return '—';
  const s = d.toISOString().replace('T', ' ');
  return withSeconds ? s.slice(0, 19) : s.slice(0, 16);
}

export function fmtTime(iso: string): string {
  return new Date(iso).toISOString().slice(11, 19);
}

export function fmtRelative(iso: string): string {
  const diff = (Date.now() - new Date(iso).getTime()) / 1000;
  if (diff < 60) return `${Math.max(0, Math.floor(diff))} sn önce`;
  if (diff < 3600) return `${Math.floor(diff / 60)} dk önce`;
  if (diff < 86400) return `${Math.floor(diff / 3600)} sa önce`;
  return `${Math.floor(diff / 86400)} gün önce`;
}

export function fmtBytes(b: number | null | undefined): string {
  if (b == null) return '—';
  if (b < 1024) return `${b} B`;
  if (b < 1024 * 1024) return `${(b / 1024).toFixed(1)} KB`;
  if (b < 1024 ** 3) return `${(b / 1024 / 1024).toFixed(2)} MB`;
  return `${(b / 1024 ** 3).toFixed(2)} GB`;
}

export const fmtNum = (n: number) => n.toLocaleString('tr-TR');

export function hexOffset(n: number, width = 8): string {
  return n.toString(16).toUpperCase().padStart(width, '0');
}

export const statusLabel: Record<CaseStatus, string> = {
  Open: 'Açık',
  InProgress: 'İnceleniyor',
  Closed: 'Kapandı',
  Archived: 'Arşiv',
};

export const priorityLabel: Record<CasePriority, string> = {
  Low: 'Düşük',
  Medium: 'Orta',
  High: 'Yüksek',
  Critical: 'Kritik',
};

export const severityLabel: Record<Severity, string> = {
  Info: 'Bilgi',
  Low: 'Düşük',
  Medium: 'Orta',
  High: 'Yüksek',
  Critical: 'Kritik',
};

export const analysisLabel: Record<AnalysisStatus, string> = {
  Pending: 'Kuyrukta',
  Analyzing: 'Analiz ediliyor',
  Completed: 'Tamamlandı',
  Failed: 'Hata',
  Cancelled: 'İptal',
};

export const integrityLabel: Record<IntegrityStatus, string> = {
  Unverified: 'Doğrulanmadı',
  Verified: 'Doğrulandı',
  Tampered: 'Değiştirilmiş',
  Missing: 'Kayıp',
};

export const flagLabel: Record<string, string> = {
  FAILED_LOGIN: 'Başarısız giriş',
  BRUTE_FORCE: 'Brute-force',
  OFF_HOURS: 'Olağan dışı saat',
  REPEATED: 'Tekrar eden',
  COMPROMISE_SUSPECTED: 'Ele geçirme şüphesi',
  PRIVILEGE_USE: 'Yetki kullanımı',
  ACCOUNT_CREATED: 'Hesap oluşturma',
  LOG_CLEARED: 'Log temizleme',
  SERVICE_INSTALLED: 'Servis kurulumu',
  WEB_ATTACK: 'Web saldırısı',
  SCANNER: 'Tarayıcı',
  EXT_MISMATCH: 'Uzantı uyuşmazlığı',
  TAMPERED: 'Değiştirilmiş delil',
  EXECUTABLE: 'Çalıştırılabilir',
};

export const eventTypeLabel: Record<string, string> = {
  AUTH_SUCCESS: 'Başarılı giriş',
  AUTH_FAILURE: 'Başarısız giriş',
  SESSION_OPEN: 'Oturum açıldı',
  SESSION_CLOSE: 'Oturum kapandı',
  PRIVILEGE_USE: 'Yetki kullanımı',
  ACCOUNT_CREATED: 'Hesap oluşturuldu',
  ACCOUNT_CHANGE: 'Hesap değişikliği',
  LOG_CLEARED: 'Log temizlendi',
  OBJECT_ACCESS: 'Nesne erişimi',
  PROCESS_CREATED: 'Süreç oluşturuldu',
  SERVICE_INSTALLED: 'Servis kuruldu',
  HTTP_REQUEST: 'HTTP isteği',
  HTTP_ERROR: 'HTTP hatası',
  SYSTEM: 'Sistem',
};

export const severityRank: Record<string, number> = { Info: 0, Low: 1, Medium: 2, High: 3, Critical: 4 };

export function flagSeverity(flag: string): Severity {
  switch (flag) {
    case 'LOG_CLEARED':
    case 'COMPROMISE_SUSPECTED':
    case 'TAMPERED':
      return 'Critical';
    case 'BRUTE_FORCE':
    case 'WEB_ATTACK':
    case 'ACCOUNT_CREATED':
    case 'SERVICE_INSTALLED':
    case 'EXT_MISMATCH':
      return 'High';
    case 'FAILED_LOGIN':
    case 'OFF_HOURS':
    case 'SCANNER':
    case 'REPEATED':
      return 'Medium';
    case 'PRIVILEGE_USE':
      return 'Low';
    default:
      return 'Info';
  }
}

/** Sabit sıralı kategorik palet (referans paletin karanlık mod adımları). */
export const SERIES = ['var(--series-1)', 'var(--series-2)', 'var(--series-3)', 'var(--series-4)', 'var(--series-5)', 'var(--series-6)', 'var(--series-7)', 'var(--series-8)'];

export const SEVERITY_COLOR: Record<Severity, string> = {
  Critical: 'var(--status-critical)',
  High: 'var(--status-serious)',
  Medium: 'var(--status-warning)',
  Low: 'var(--status-good)',
  Info: '#64748b',
};
