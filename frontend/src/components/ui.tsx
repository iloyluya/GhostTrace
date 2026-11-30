import { createContext, useCallback, useContext, useEffect, useState, type ReactNode } from 'react';
import { AlertTriangle, CheckCircle2, Info, Loader2, ShieldAlert, X, XCircle } from 'lucide-react';
import type { IntegrityStatus, Severity } from '../lib/types';
import { integrityLabel, severityLabel } from '../lib/format';

export function cx(...c: (string | false | null | undefined)[]) {
  return c.filter(Boolean).join(' ');
}

// ------------------------------------------------------------ Kart & başlık
export function Card({ title, subtitle, actions, children, className, bodyClass }: {
  title?: ReactNode; subtitle?: ReactNode; actions?: ReactNode; children: ReactNode; className?: string; bodyClass?: string;
}) {
  return (
    <section className={cx('panel animate-fade-in', className)}>
      {(title || actions) && (
        <header className="flex flex-wrap items-center justify-between gap-3 border-b border-ink-700/70 px-4 py-3">
          <div className="min-w-0">
            {title && <h2 className="truncate text-sm font-semibold text-slate-100">{title}</h2>}
            {subtitle && <p className="mt-0.5 text-xs text-slate-500">{subtitle}</p>}
          </div>
          {actions && <div className="flex flex-wrap items-center gap-2">{actions}</div>}
        </header>
      )}
      <div className={cx('p-4', bodyClass)}>{children}</div>
    </section>
  );
}

export function PageHeader({ icon, title, subtitle, actions }: { icon?: ReactNode; title: string; subtitle?: ReactNode; actions?: ReactNode }) {
  return (
    <div className="mb-6 flex flex-wrap items-end justify-between gap-4">
      <div className="flex items-center gap-3">
        {icon && <div className="grid h-10 w-10 place-items-center rounded-lg border border-teal-500/30 bg-teal-500/10 text-teal-300">{icon}</div>}
        <div>
          <h1 className="text-xl font-semibold tracking-tight text-white">{title}</h1>
          {subtitle && <p className="mt-0.5 text-sm text-slate-400">{subtitle}</p>}
        </div>
      </div>
      {actions && <div className="flex flex-wrap items-center gap-2">{actions}</div>}
    </div>
  );
}

export function StatCard({ label, value, hint, icon, accent = 'teal' }: {
  label: string; value: ReactNode; hint?: ReactNode; icon: ReactNode; accent?: 'teal' | 'red' | 'amber' | 'blue';
}) {
  const accents = {
    teal: 'text-teal-300 bg-teal-500/10 border-teal-500/30',
    red: 'text-alert-400 bg-alert-500/10 border-alert-500/30',
    amber: 'text-amber-300 bg-amber-500/10 border-amber-500/30',
    blue: 'text-sky-300 bg-sky-500/10 border-sky-500/30',
  };
  return (
    <div className="panel panel-hover relative overflow-hidden p-4 animate-fade-in">
      <div className="flex items-start justify-between">
        <div>
          <div className="label">{label}</div>
          <div className="mt-2 text-3xl font-semibold tabular-nums tracking-tight text-white">{value}</div>
          {hint && <div className="mt-1 text-xs text-slate-500">{hint}</div>}
        </div>
        <div className={cx('grid h-9 w-9 place-items-center rounded-lg border', accents[accent])}>{icon}</div>
      </div>
    </div>
  );
}

// ------------------------------------------------------------ Rozetler
export function Badge({ children, tone = 'slate', className, title }: {
  children: ReactNode; tone?: 'slate' | 'teal' | 'red' | 'amber' | 'orange' | 'blue' | 'violet'; className?: string; title?: string;
}) {
  const tones = {
    slate: 'border-slate-600/50 bg-slate-500/10 text-slate-300',
    teal: 'border-teal-500/40 bg-teal-500/10 text-teal-300',
    red: 'border-alert-500/40 bg-alert-500/10 text-alert-400',
    amber: 'border-amber-500/40 bg-amber-500/10 text-amber-300',
    orange: 'border-orange-500/40 bg-orange-500/10 text-orange-300',
    blue: 'border-sky-500/40 bg-sky-500/10 text-sky-300',
    violet: 'border-violet-500/40 bg-violet-500/10 text-violet-300',
  };
  return (
    <span title={title} className={cx('inline-flex items-center gap-1 whitespace-nowrap rounded-md border px-1.5 py-0.5 text-[11px] font-medium', tones[tone], className)}>
      {children}
    </span>
  );
}

const sevTone: Record<Severity, 'red' | 'orange' | 'amber' | 'teal' | 'slate'> = {
  Critical: 'red', High: 'orange', Medium: 'amber', Low: 'teal', Info: 'slate',
};

/** Önem derecesi her zaman metin etiketiyle gösterilir (yalnızca renge güvenilmez). */
export function SeverityBadge({ severity }: { severity: Severity }) {
  return <Badge tone={sevTone[severity]}>{severity === 'Critical' && <ShieldAlert size={11} />}{severityLabel[severity]}</Badge>;
}

export function IntegrityBadge({ status }: { status: IntegrityStatus }) {
  const map = {
    Verified: { tone: 'teal' as const, icon: <CheckCircle2 size={11} /> },
    Tampered: { tone: 'red' as const, icon: <XCircle size={11} /> },
    Missing: { tone: 'red' as const, icon: <XCircle size={11} /> },
    Unverified: { tone: 'slate' as const, icon: <Info size={11} /> },
  };
  return <Badge tone={map[status].tone}>{map[status].icon}{integrityLabel[status]}</Badge>;
}

export function DemoBadge() {
  return <Badge tone="violet" title="Kurgusal eğitim verisi">ÖRNEK VERİ</Badge>;
}

// ------------------------------------------------------------ Yardımcı durumlar
export function Spinner({ size = 16, className }: { size?: number; className?: string }) {
  return <Loader2 size={size} className={cx('animate-spin text-teal-400', className)} />;
}

export function Loading({ label = 'Yükleniyor…' }: { label?: string }) {
  return (
    <div className="flex items-center justify-center gap-2 py-12 text-sm text-slate-400">
      <Spinner /> {label}
    </div>
  );
}

export function EmptyState({ icon, title, children }: { icon?: ReactNode; title: string; children?: ReactNode }) {
  return (
    <div className="flex flex-col items-center justify-center gap-2 px-6 py-12 text-center">
      {icon && <div className="mb-1 text-slate-600">{icon}</div>}
      <div className="text-sm font-medium text-slate-300">{title}</div>
      {children && <div className="max-w-md text-sm text-slate-500">{children}</div>}
    </div>
  );
}

export function ErrorBox({ error }: { error: Error | null }) {
  if (!error) return null;
  return (
    <div className="flex items-start gap-2 rounded-lg border border-alert-500/40 bg-alert-500/10 px-3 py-2.5 text-sm text-alert-400">
      <AlertTriangle size={16} className="mt-0.5 shrink-0" />
      <div>{error.message}</div>
    </div>
  );
}

export function ProgressBar({ value, tone = 'teal' }: { value: number; tone?: 'teal' | 'red' }) {
  return (
    <div className="h-1.5 w-full overflow-hidden rounded-full bg-ink-700">
      <div
        className={cx('h-full rounded-full transition-[width] duration-300', tone === 'teal' ? 'bg-teal-400' : 'bg-alert-500')}
        style={{ width: `${Math.max(0, Math.min(100, value))}%` }}
      />
    </div>
  );
}

export function Hash({ value, short = 16, className }: { value: string | null | undefined; short?: number; className?: string }) {
  const toast = useToast();
  if (!value) return <span className="text-slate-600">—</span>;
  return (
    <button
      type="button"
      title={`${value}\n(kopyalamak için tıklayın)`}
      onClick={() => { navigator.clipboard?.writeText(value).then(() => toast('Hash panoya kopyalandı', 'success')).catch(() => {}); }}
      className={cx('font-mono text-xs text-slate-300 transition hover:text-teal-300', className)}
    >
      {short > 0 && value.length > short ? `${value.slice(0, short)}…` : value}
    </button>
  );
}

// ------------------------------------------------------------ Modal
export function Modal({ open, onClose, title, children, footer, wide }: {
  open: boolean; onClose: () => void; title: string; children: ReactNode; footer?: ReactNode; wide?: boolean;
}) {
  useEffect(() => {
    if (!open) return;
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && onClose();
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [open, onClose]);
  if (!open) return null;
  return (
    <div className="fixed inset-0 z-50 grid place-items-center bg-ink-950/80 p-4 backdrop-blur-sm animate-fade-in" onMouseDown={onClose}>
      <div className={cx('panel w-full shadow-2xl', wide ? 'max-w-3xl' : 'max-w-lg')} onMouseDown={(e) => e.stopPropagation()} role="dialog" aria-modal="true">
        <header className="flex items-center justify-between border-b border-ink-700 px-5 py-3.5">
          <h3 className="text-sm font-semibold text-white">{title}</h3>
          <button className="rounded p-1 text-slate-500 hover:text-white" onClick={onClose} aria-label="Kapat"><X size={16} /></button>
        </header>
        <div className="max-h-[70vh] overflow-y-auto p-5">{children}</div>
        {footer && <footer className="flex justify-end gap-2 border-t border-ink-700 px-5 py-3">{footer}</footer>}
      </div>
    </div>
  );
}

export function ConfirmDialog({ open, title, message, confirmLabel = 'Onayla', danger, onConfirm, onClose }: {
  open: boolean; title: string; message: ReactNode; confirmLabel?: string; danger?: boolean; onConfirm: () => void | Promise<void>; onClose: () => void;
}) {
  const [busy, setBusy] = useState(false);
  return (
    <Modal open={open} onClose={onClose} title={title} footer={
      <>
        <button className="btn-ghost" onClick={onClose} disabled={busy}>Vazgeç</button>
        <button className={danger ? 'btn-danger' : 'btn-primary'} disabled={busy} onClick={async () => {
          setBusy(true);
          try { await onConfirm(); onClose(); } finally { setBusy(false); }
        }}>
          {busy && <Spinner size={14} />} {confirmLabel}
        </button>
      </>
    }>
      <div className="text-sm text-slate-300">{message}</div>
    </Modal>
  );
}

// ------------------------------------------------------------ Bildirimler
type ToastKind = 'success' | 'error' | 'info';
interface ToastItem { id: number; message: string; kind: ToastKind }
const ToastCtx = createContext<(m: string, k?: ToastKind) => void>(() => {});

export function ToastProvider({ children }: { children: ReactNode }) {
  const [items, setItems] = useState<ToastItem[]>([]);
  const push = useCallback((message: string, kind: ToastKind = 'info') => {
    const id = Date.now() + Math.random();
    setItems((p) => [...p, { id, message, kind }]);
    window.setTimeout(() => setItems((p) => p.filter((t) => t.id !== id)), 4500);
  }, []);
  return (
    <ToastCtx.Provider value={push}>
      {children}
      <div className="pointer-events-none fixed bottom-4 right-4 z-[60] flex w-80 flex-col gap-2">
        {items.map((t) => (
          <div key={t.id} className={cx('pointer-events-auto flex items-start gap-2 rounded-lg border px-3 py-2.5 text-sm shadow-xl backdrop-blur animate-fade-in',
            t.kind === 'success' && 'border-teal-500/40 bg-ink-800/95 text-teal-200',
            t.kind === 'error' && 'border-alert-500/40 bg-ink-800/95 text-alert-400',
            t.kind === 'info' && 'border-ink-600 bg-ink-800/95 text-slate-200')}>
            {t.kind === 'success' ? <CheckCircle2 size={16} className="mt-0.5 shrink-0" /> : t.kind === 'error' ? <XCircle size={16} className="mt-0.5 shrink-0" /> : <Info size={16} className="mt-0.5 shrink-0" />}
            <span>{t.message}</span>
          </div>
        ))}
      </div>
    </ToastCtx.Provider>
  );
}

export const useToast = () => useContext(ToastCtx);

// ------------------------------------------------------------ Sekmeler
export function Tabs<T extends string>({ value, onChange, items }: { value: T; onChange: (v: T) => void; items: { id: T; label: ReactNode }[] }) {
  return (
    <div className="flex gap-1 rounded-lg border border-ink-700 bg-ink-900/70 p-1" role="tablist">
      {items.map((i) => (
        <button key={i.id} role="tab" aria-selected={value === i.id} onClick={() => onChange(i.id)}
          className={cx('rounded-md px-3 py-1.5 text-xs font-medium transition',
            value === i.id ? 'bg-teal-500/15 text-teal-300' : 'text-slate-400 hover:text-slate-200')}>
          {i.label}
        </button>
      ))}
    </div>
  );
}

export function KeyValue({ items }: { items: [string, ReactNode][] }) {
  return (
    <dl className="grid grid-cols-[auto,1fr] gap-x-4 gap-y-2 text-sm">
      {items.map(([k, v]) => (
        <div key={k} className="contents">
          <dt className="text-slate-500">{k}</dt>
          <dd className="min-w-0 break-words text-slate-200">{v}</dd>
        </div>
      ))}
    </dl>
  );
}
