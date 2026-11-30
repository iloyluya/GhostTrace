import { useState, type ReactNode } from 'react';
import { NavLink, useLocation } from 'react-router-dom';
import {
  Activity, Binary, Clock3, FileSearch, FileText, FolderKanban, Gauge, Menu, ScrollText, Swords, X,
} from 'lucide-react';
import { useRealtime } from '../lib/realtime';
import { cx } from './ui';

const NAV = [
  { to: '/', label: 'Investigation Dashboard', short: 'Kontrol Paneli', icon: Gauge },
  { to: '/cases', label: 'Case Management', short: 'Vakalar', icon: FolderKanban },
  { to: '/evidence', label: 'Evidence Analyzer', short: 'Delil Analizi', icon: FileSearch },
  { to: '/inspector', label: 'Binary Inspector', short: 'Hex İnceleme', icon: Binary },
  { to: '/logs', label: 'Log Investigation', short: 'Log Analizi', icon: ScrollText },
  { to: '/timeline', label: 'Timeline', short: 'Zaman Çizelgesi', icon: Clock3 },
  { to: '/challenges', label: 'Forensic Challenge', short: 'Görevler', icon: Swords },
  { to: '/reports', label: 'Report Generator', short: 'Raporlar', icon: FileText },
  { to: '/system', label: 'Operation Logs', short: 'İşlem Günlüğü', icon: Activity },
];

export function Logo() {
  return (
    <div className="flex items-center gap-2.5">
      <svg viewBox="0 0 32 32" className="h-8 w-8" aria-hidden>
        <rect width="32" height="32" rx="8" fill="#0f182b" stroke="#2dd4bf" strokeOpacity=".35" />
        <path d="M9 23V13a7 7 0 0 1 14 0v10l-2.3-1.6L18.4 23 16 21.4 13.6 23l-2.3-1.6z" fill="#2dd4bf" />
        <circle cx="13.5" cy="13.5" r="1.6" fill="#0b1222" />
        <circle cx="18.5" cy="13.5" r="1.6" fill="#0b1222" />
      </svg>
      <div className="leading-tight">
        <div className="text-[15px] font-bold tracking-[0.12em] text-white">GHOSTTRACE</div>
        <div className="text-[10px] uppercase tracking-[0.2em] text-teal-400/80">Forensics Suite</div>
      </div>
    </div>
  );
}

function ConnectionDot() {
  const { state } = useRealtime();
  const map = {
    connected: ['bg-teal-400', 'Canlı bağlantı'],
    connecting: ['bg-amber-400', 'Bağlanıyor'],
    reconnecting: ['bg-amber-400', 'Yeniden bağlanıyor'],
    disconnected: ['bg-alert-500', 'Bağlantı yok'],
  } as const;
  const [color, label] = map[state];
  return (
    <div className="flex items-center gap-2 rounded-full border border-ink-600 bg-ink-900/80 px-3 py-1 text-xs text-slate-300" title="SignalR gerçek zamanlı kanal">
      <span className="relative flex h-2 w-2">
        {state === 'connected' && <span className="absolute inline-flex h-full w-full animate-ping rounded-full bg-teal-400 opacity-60" />}
        <span className={cx('relative inline-flex h-2 w-2 rounded-full', color)} />
      </span>
      {label}
    </div>
  );
}

function RunningJobs() {
  const { jobs, progress } = useRealtime();
  const running = Object.values(jobs).filter((j) => j.state === 'Running').length + Object.keys(progress).length;
  if (running === 0) return null;
  return (
    <div className="hidden items-center gap-2 rounded-full border border-teal-500/30 bg-teal-500/10 px-3 py-1 text-xs text-teal-300 sm:flex">
      <span className="h-1.5 w-1.5 animate-pulse rounded-full bg-teal-400" /> {running} aktif iş
    </div>
  );
}

export function Layout({ children }: { children: ReactNode }) {
  const [open, setOpen] = useState(false);
  const location = useLocation();
  const current = NAV.find((n) => (n.to === '/' ? location.pathname === '/' : location.pathname.startsWith(n.to)));

  const nav = (
    <nav className="flex flex-col gap-0.5">
      {NAV.map(({ to, label, short, icon: Icon }) => (
        <NavLink
          key={to}
          to={to}
          end={to === '/'}
          onClick={() => setOpen(false)}
          className={({ isActive }) => cx(
            'group relative flex items-center gap-3 rounded-lg px-3 py-2.5 text-sm transition',
            isActive ? 'bg-teal-500/10 text-teal-300' : 'text-slate-400 hover:bg-ink-800 hover:text-slate-100',
          )}
        >
          {({ isActive }) => (
            <>
              {isActive && <span className="absolute left-0 top-2 h-[calc(100%-16px)] w-0.5 rounded-full bg-teal-400" />}
              <Icon size={17} className="shrink-0" />
              <div className="min-w-0">
                <div className="truncate font-medium">{short}</div>
                <div className="truncate text-[10px] uppercase tracking-wider text-slate-600 group-hover:text-slate-500">{label}</div>
              </div>
            </>
          )}
        </NavLink>
      ))}
    </nav>
  );

  return (
    <div className="flex min-h-full">
      {/* Masaüstü kenar çubuğu */}
      <aside className="sticky top-0 hidden h-screen w-64 shrink-0 flex-col border-r border-ink-700/70 bg-ink-900/80 px-3 py-5 backdrop-blur lg:flex">
        <div className="px-2"><Logo /></div>
        <div className="mt-8 flex-1 overflow-y-auto">{nav}</div>
      </aside>

      {/* Mobil menü */}
      {open && (
        <div className="fixed inset-0 z-40 bg-ink-950/80 backdrop-blur-sm lg:hidden" onClick={() => setOpen(false)}>
          <aside className="h-full w-72 border-r border-ink-700 bg-ink-900 px-3 py-5" onClick={(e) => e.stopPropagation()}>
            <div className="flex items-center justify-between px-2">
              <Logo />
              <button onClick={() => setOpen(false)} className="text-slate-400" aria-label="Menüyü kapat"><X size={18} /></button>
            </div>
            <div className="mt-8">{nav}</div>
          </aside>
        </div>
      )}

      <div className="flex min-w-0 flex-1 flex-col">
        <header className="sticky top-0 z-30 flex h-14 items-center justify-between gap-3 border-b border-ink-700/70 bg-ink-950/80 px-4 backdrop-blur lg:px-8">
          <div className="flex min-w-0 items-center gap-3">
            <button className="text-slate-400 lg:hidden" onClick={() => setOpen(true)} aria-label="Menüyü aç"><Menu size={20} /></button>
            <div className="truncate font-mono text-xs text-slate-500">
              <span className="text-teal-500">ghosttrace</span>@lab:~/{current?.to === '/' ? 'dashboard' : current?.to.slice(1) ?? ''}
              <span className="ml-0.5 inline-block h-3 w-1.5 translate-y-0.5 animate-pulse bg-teal-400/70" />
            </div>
          </div>
          <div className="flex items-center gap-2">
            <RunningJobs />
            <ConnectionDot />
          </div>
        </header>
        <main className="mx-auto w-full max-w-[1500px] flex-1 px-4 py-6 lg:px-8">{children}</main>
      </div>
    </div>
  );
}
