import { lazy, Suspense, useEffect, useId, useRef, useState } from 'react';
import { Link, NavLink, Outlet, useLocation, useNavigate } from 'react-router-dom';
import { ErrorBoundary } from '../components/ErrorBoundary';
import { useAuthStore } from '../store/authStore';
import { NotificationBell } from '../components/NotificationBell';
import { PhoneNumberBanner } from '../components/PhoneNumberBanner';
import { LanguageSwitcher } from '../components/LanguageSwitcher';
import { useLanguage } from '../i18n/LanguageContext';
import type { TranslationKey } from '../i18n/translations';
import { useTicketCounts } from '../api/ticketQueries';
import { todayPeriod } from '../pages/tickets/ticketListAddress';
import { authApi } from '../api/auth';
import { usersApi } from '../api/users';
import clsx from 'clsx';

// The dialog brings the rich text editor with it: it is fetched when somebody asks for it.
const QuickTicketDialog = lazy(() => import('../pages/tickets/QuickTicketDialog').then((m) => ({ default: m.QuickTicketDialog })));

function useNavByRole(): Record<string, { to: string; label: string; ticketsDropdown?: boolean }[]> {
  const { t } = useLanguage();
  return {
    Admin: [
      { to: '/', label: t('nav_dashboard') },
      { to: '/tickets', label: t('nav_tickets'), ticketsDropdown: true },
      { to: '/tasks', label: t('nav_task') },
      { to: '/reports', label: t('nav_reports') },
      { to: '/ai-assistant', label: t('nav_aiAssistant') },
      { to: '/users', label: t('nav_users') },
      { to: '/settings', label: t('nav_settings') },
    ],
    Employee: [
      { to: '/', label: t('nav_dashboard') },
      { to: '/tickets', label: t('nav_tickets'), ticketsDropdown: true },
      { to: '/tasks', label: t('nav_task') },
      { to: '/reports', label: t('nav_reports') },
      { to: '/ai-assistant', label: t('nav_aiAssistant') },
      { to: '/emails', label: t('nav_emails') },
      { to: '/users', label: t('nav_clients') },
    ],
    Client: [
      { to: '/tickets', label: t('nav_myTickets'), ticketsDropdown: true },
      { to: '/tickets/new', label: t('nav_submitTicket') },
    ],
  };
}

const navLinkClass = ({ isActive }: { isActive: boolean }) =>
  clsx(
    'shrink-0 whitespace-nowrap border-b-2 px-4 py-2.5 text-sm font-semibold transition',
    isActive ? 'border-blue-400 bg-slate-200 text-[#1a2b4c]' : 'border-transparent text-slate-200 hover:bg-white/10 hover:text-white'
  );

/// Where a click on "Tickets" goes: for staff the tickets that are theirs and still open, for a client the whole list (it is all theirs).
export const MY_OPEN_TICKETS = '/tickets?status=Open,InProgress,Resolved&mine=1';

function TicketsNavItem({ to, label }: { to: string; label: string }) {
  const user = useAuthStore((s) => s.user);
  const { t } = useLanguage();
  const { data: counts, refetch } = useTicketCounts();
  // Looking at the menu asks again, so the numbers are right when they are read even if a change was made somewhere the page did not hear about.
  const load = () => void refetch();
  const [open, setOpen] = useState(false);
  const panelId = useId();

  // Escape closes the shortcuts from wherever the focus is, and so does moving the focus or clicking somewhere else.
  const rootRef = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (!open) return;
    const escape = (e: KeyboardEvent) => {
      if (e.key === 'Escape') setOpen(false);
    };
    const away = (e: Event) => {
      if (!rootRef.current?.contains(e.target as Node)) setOpen(false);
    };
    document.addEventListener('keydown', escape);
    document.addEventListener('focusin', away);
    document.addEventListener('mousedown', away);
    return () => {
      document.removeEventListener('keydown', escape);
      document.removeEventListener('focusin', away);
      document.removeEventListener('mousedown', away);
    };
  }, [open]);

  const rows: { label: string; value: number | undefined; status?: string; mine?: boolean; closed?: boolean }[] = [
    { label, value: counts?.total },
    ...(user?.role !== 'Client' ? [{ label: t('nav_myTicketsCount'), value: counts?.mine, status: 'Open,InProgress,Resolved', mine: true }] : []),
    { label: t('nav_opened'), value: counts?.opened, status: 'Open,InProgress,Resolved' },
    { label: t('nav_closed'), value: counts?.closed, status: 'Closed', closed: true },
    { label: t('nav_new'), value: counts?.new, status: 'New' },
  ];

  function hrefFor(r: (typeof rows)[number]) {
    const params = new URLSearchParams();
    if (r.status) params.set('status', r.status);
    if (r.mine) params.set('mine', '1');
    // The closed tickets open at what was closed today, as the group's tab does.
    if (r.closed) {
      const today = todayPeriod();
      params.set('from', today.from);
      params.set('to', today.to);
    }
    const qs = params.toString();
    return qs ? `/tickets?${qs}` : '/tickets';
  }

  // A disclosure: the label is an ordinary link to the list, and a separate button opens the shortcuts under it. The panel is
  // not in the tab order while it is closed (it is invisible, not just transparent), its items are real links, and Escape closes
  // it. The mouse opens it by hovering (CSS), as before; the state is for the keyboard and for screen readers.
  return (
    <div
      role="group"
      aria-label={label}
      ref={rootRef}
      className="group relative flex items-stretch"
    >
      <NavLink to={user?.role === 'Client' ? to : MY_OPEN_TICKETS} end className={(p) => clsx(navLinkClass(p), 'pr-1')} onMouseEnter={load}>
        {label}
      </NavLink>
      <button
        type="button"
        aria-label={`${label}: ${t('nav_ticketMenu')}`}
        aria-haspopup="true"
        aria-expanded={open}
        aria-controls={panelId}
        onClick={() => {
          load();
          setOpen((o) => !o);
        }}
        className="shrink-0 border-b-2 border-transparent px-2 text-[10px] text-slate-300 transition hover:bg-white/10 hover:text-white"
      >
        <span aria-hidden>▾</span>
      </button>
      <div
        id={panelId}
        className={clsx(
          'absolute left-0 top-full z-30 w-48 transition-all duration-200 ease-out',
          open
            ? 'visible translate-y-0 opacity-100'
            : 'invisible -translate-y-1 opacity-0 group-hover:visible group-hover:translate-y-0 group-hover:opacity-100'
        )}
      >
        <div className="mt-1 overflow-hidden rounded-md border border-slate-200 bg-white py-1 text-left shadow-lg">
          {rows.map((r) => (
            <Link
              key={r.label}
              to={hrefFor(r)}
              onClick={() => setOpen(false)}
              className="flex items-center justify-between px-4 py-2 text-sm font-normal text-slate-700 hover:bg-slate-50 focus-visible:bg-slate-50"
            >
              <span>{r.label}</span>
              <span className="font-semibold text-slate-600">{r.value ?? '—'}</span>
            </Link>
          ))}
        </div>
      </div>
    </div>
  );
}

export default function AppLayout() {
  const user = useAuthStore((s) => s.user);
  const signOut = useAuthStore((s) => s.signOut);
  const navigate = useNavigate();
  const location = useLocation();
  const { t, language } = useLanguage();
  const navByRole = useNavByRole();
  const [signingOut, setSigningOut] = useState(false);
  const [signOutFailed, setSignOutFailed] = useState(false);
  const [quickOpen, setQuickOpen] = useState(false);

  // E-mails are composed on the server, which does not know the language the browser shows: it is told, when the person signs in and
  // whenever they change it. A failure is not worth showing (the next load tells it again), so it is dropped.
  // Told once per person and language in this tab (remembered in sessionStorage), not on every page: a reload of the same page changes nothing.
  const userId = user?.id;
  useEffect(() => {
    if (!userId) return;
    const key = `tst-language-reported:${userId}`;
    try {
      if (sessionStorage.getItem(key) === language) return;
    } catch {
      /* storage unavailable: tell the server, it does nothing when the language is already so */
    }
    usersApi
      .setMyLanguage(language)
      .then(() => {
        try {
          sessionStorage.setItem(key, language);
        } catch {
          /* not remembered: the next load tells it again */
        }
      })
      .catch(() => undefined);
  }, [userId, language]);

  if (!user) return null;
  const nav = navByRole[user.role] ?? [];
  const inTicketsSection = location.pathname === '/tickets' || location.pathname.startsWith('/tickets/');

  return (
    <div className="min-h-screen bg-slate-200">
      <header className="border-b border-slate-300 bg-[#1a2b4c] print:hidden">
        <div className="mx-auto flex max-w-5xl items-center justify-between px-4 py-3">
          {/* The name is a way home for staff (the dashboard); for a client there is no dashboard, so it is only a name and does nothing. */}
          {user.role === 'Client' ? (
            <div className="text-lg font-bold text-white">{t('appName')}</div>
          ) : (
            <Link to="/" className="rounded text-lg font-bold text-white hover:underline focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-white">
              {t('appName')}
            </Link>
          )}
          <div className="flex items-center gap-4">
            <LanguageSwitcher dark />
            <div className="hidden text-right text-xs text-slate-300 sm:block">
              <div className="font-semibold text-white">
                {user.firstName} {user.lastName}
              </div>
              <div>{t(`role_${user.role}` as TranslationKey)}</div>
            </div>
            <NotificationBell />
            <Link
              to="/my-notifications"
              className="rounded-md border border-white/20 px-3 py-1.5 text-sm font-medium text-slate-200 hover:bg-white/10"
            >
              {t('nav_emailNotices')}
            </Link>
            <button
              disabled={signingOut}
              onClick={async () => {
                setSigningOut(true);
                setSignOutFailed(false);
                try {
                  // Wait for the server: until it confirms, the refresh cookie (14 days) is still a live session. Leaving the page
                  // as "signed out" while it is not would let the next person at a shared computer carry on as this one.
                  await authApi.logout();
                } catch {
                  setSignOutFailed(true);
                  setSigningOut(false);
                  return;
                }
                signOut();
                navigate('/login', { replace: true });
              }}
              className="rounded-md border border-white/20 px-3 py-1.5 text-sm font-medium text-slate-200 hover:bg-white/10 disabled:opacity-60"
            >
              {t('signOut')}
            </button>
          </div>
        </div>

        <div className="mx-auto flex max-w-5xl items-center gap-2 px-4">
          <nav aria-label={t('common_mainNav')} className="flex min-w-0 flex-1 gap-1 max-sm:overflow-x-auto">
            {nav.map((item) =>
              item.ticketsDropdown ? (
                <TicketsNavItem key={item.to} to={item.to} label={item.label} />
              ) : (
                <NavLink key={item.to} to={item.to} end={item.to === '/'} className={navLinkClass}>
                  {item.label}
                </NavLink>
              )
            )}
          </nav>
          {/* The only item at the right, outside the row that scrolls on a narrow screen, so that it is always there; staff only, on every page. */}
          {/* Not in the Tickets section (list, ticket, new-on-behalf): there the ticket is made from its own page. */}
          {user.role !== 'Client' && !inTicketsSection && (
            <button
              type="button"
              onClick={() => setQuickOpen(true)}
              aria-haspopup="dialog"
              className="ml-auto shrink-0 rounded-md bg-blue-600 px-3 py-1.5 text-sm font-semibold text-white hover:bg-blue-500"
            >
              <span aria-hidden>+ </span>
              {t('quick_button')}
            </button>
          )}
        </div>
      </header>

      {signOutFailed && (
        <div role="alert" className="bg-red-50 px-4 py-2 text-center text-sm text-red-800">
          {t('common_signOutFailed')}
        </div>
      )}

      {user.role === 'Client' && <PhoneNumberBanner />}

      {quickOpen && (
        <Suspense fallback={null}>
          <QuickTicketDialog onClose={() => setQuickOpen(false)} />
        </Suspense>
      )}

      <main className="mx-auto max-w-5xl px-4 py-6">
        {/* Only the page area waits for a screen's code; the header and navigation stay put. */}
        <ErrorBoundary inline resetKey={location.pathname}>
          <Suspense fallback={<div role="status" className="py-16 text-center text-sm text-slate-600">{t('common_loading')}</div>}>
            <Outlet />
          </Suspense>
        </ErrorBoundary>
      </main>
    </div>
  );
}
