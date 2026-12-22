import { useQuery } from '@tanstack/react-query';
import { useEffect, useRef } from 'react';
import { Link, NavLink, Outlet, useLocation, useMatches } from 'react-router';
import { authConfigQuery } from '../api/queries';
import { useAuth } from '../auth/AuthContext';
import { pl } from '../i18n/pl';
import { privacyPl } from '../i18n/privacy';
import { AnnouncerProvider } from './Announcer';
import { Button } from './Button';
import { Notice } from './Notice';
import { ThemeToggle } from './ThemeToggle';
import styles from './Layout.module.css';

const NAV = [
  { to: '/', label: pl.nav.today, end: true },
  { to: '/historia', label: pl.nav.history, end: false },
  { to: '/alerty', label: pl.nav.alerts, end: false },
  { to: '/raporty', label: pl.nav.reports, end: false },
  { to: '/ustawienia', label: pl.nav.settings, end: false },
];

interface RouteHandle {
  title?: string;
}

export function Layout() {
  const { status, signOut } = useAuth();
  const { pathname } = useLocation();
  const { data: config } = useQuery(authConfigQuery());
  const matches = useMatches();
  const mainRef = useRef<HTMLElement>(null);
  const first = useRef(true);
  const title = [...matches].reverse().find((m) => (m.handle as RouteHandle | undefined)?.title)?.handle as
    RouteHandle | undefined;

  // Route change: update the document title and move focus to <main> so keyboard/screen-reader users start at the content.
  useEffect(() => {
    document.title = title?.title ? `${title.title} · ${pl.appName}` : pl.appName;
    if (first.current) {
      first.current = false;
      return;
    }
    mainRef.current?.focus();
  }, [pathname, title?.title]);

  return (
    <AnnouncerProvider>
      <div className={styles.page}>
        <a href="#main" className={styles.skip}>
          {pl.a11y.skipToContent}
        </a>
        <header className={styles.header}>
          <div className={styles.bar}>
            <span className={styles.brand}>
              <svg width="28" height="28" viewBox="0 0 32 32" aria-hidden="true" focusable="false">
                <path
                  d="M16 4 6 8.5v7c0 5.6 4.1 9.3 10 11 5.9-1.7 10-5.4 10-11v-7z"
                  fill="none"
                  stroke="currentColor"
                  strokeWidth="2.2"
                  strokeLinejoin="round"
                />
                <path
                  d="M10.5 16h3.5l1.8-3.5 2.400 7 1.8-3.5h3"
                  fill="none"
                  stroke="currentColor"
                  strokeWidth="1.8"
                  strokeLinecap="round"
                  strokeLinejoin="round"
                />
              </svg>
              {pl.appName}
            </span>
            <div className={styles.tools}>
              <ThemeToggle />
              {status === 'authenticated' ? (
                <Button variant="secondary" onClick={() => void signOut()}>
                  {pl.auth.logout}
                </Button>
              ) : null}
            </div>
          </div>
          {status === 'authenticated' ? (
            <nav aria-label={pl.a11y.mainNav} className={styles.nav}>
              <ul>
                {NAV.map((item) => (
                  <li key={item.to}>
                    <NavLink to={item.to} end={item.end} className={styles.link}>
                      {item.label}
                    </NavLink>
                  </li>
                ))}
              </ul>
            </nav>
          ) : null}
        </header>
        <main id="main" ref={mainRef} tabIndex={-1} className={styles.main}>
          {config?.demoNotice ? <Notice tone="info">{pl.demoNotice}</Notice> : null}
          <Outlet />
        </main>
        <footer className={styles.footer} aria-label={pl.a11y.footer}>
          <p className={styles.disclaimer}>
            {pl.disclaimer} <Link to="/polityka-prywatnosci">{privacyPl.link}</Link>
          </p>
        </footer>
      </div>
    </AnnouncerProvider>
  );
}
