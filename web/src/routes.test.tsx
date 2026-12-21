import { screen } from '@testing-library/react';
import { axe } from 'jest-axe';
import { describe, expect, it } from 'vitest';
import { pl } from './i18n/pl';
import { mockHealthyApi } from './test/handlers';
import { renderApp, signedIn, signedOut } from './test/render';

const APP_ROUTES: [path: string, h1: string][] = [
  ['/', pl.pages.today.title],
  ['/historia', pl.pages.history.title],
  ['/alerty', pl.pages.alerts.title],
  ['/raporty', pl.pages.reports.title],
  ['/ustawienia', pl.pages.settings.title],
];
const PUBLIC_ROUTES: [path: string, h1: string][] = [
  ['/logowanie', pl.auth.loginTitle],
  ['/rejestracja', pl.auth.registerTitle],
  ['/nie-ma-takiej-strony', pl.pages.notFoundTitle],
];

const disclaimer = () => screen.getByRole('contentinfo', { name: pl.a11y.footer });

describe('every route', () => {
  it.each(APP_ROUTES)('%s shows the medical disclaimer, a skip link and one h1', async (path, title) => {
    signedIn();
    mockHealthyApi();
    renderApp(path);
    expect(await screen.findByRole('heading', { level: 1, name: title })).toBeVisible();
    expect(disclaimer()).toHaveTextContent(pl.disclaimer);
    expect(screen.getByRole('link', { name: pl.a11y.skipToContent })).toHaveAttribute('href', '#main');
    expect(screen.getAllByRole('heading', { level: 1 })).toHaveLength(1);
    expect(screen.getByRole('main')).toBeInTheDocument();
  });

  it.each(PUBLIC_ROUTES)('%s (signed out) shows the medical disclaimer', async (path, title) => {
    signedOut();
    renderApp(path);
    expect(await screen.findByRole('heading', { level: 1, name: title })).toBeVisible();
    expect(disclaimer()).toHaveTextContent(pl.disclaimer);
  });

  it('marks the current page in the navigation and sets the document title', async () => {
    signedIn();
    mockHealthyApi();
    renderApp('/alerty');
    await screen.findByRole('heading', { level: 1, name: pl.pages.alerts.title });
    const nav = screen.getByRole('navigation', { name: pl.a11y.mainNav });
    expect(nav.querySelector('[aria-current="page"]')).toHaveTextContent(pl.nav.alerts);
    expect(document.title).toBe(`${pl.pages.alerts.title} · ${pl.appName}`);
  });
});

describe('accessibility (axe) on the main views', () => {
  it.each([...APP_ROUTES.map(([p]) => p), '/logowanie', '/rejestracja'])(
    '%s has no axe violations',
    async (path) => {
      if (path === '/logowanie' || path === '/rejestracja') signedOut();
      else {
        signedIn();
        mockHealthyApi();
      }
      const { container } = renderApp(path);
      // Wait for the data views to settle (lazy chunk + queries) before auditing.
      await screen.findByRole('heading', { level: 1 });
      await screen.findByRole('contentinfo');
      if (path === '/historia') await screen.findByText(/Wykres: 6 pomiarów/);
      if (path === '/alerty') await screen.findByRole('article');
      if (path === '/raporty') await screen.findByRole('article');
      if (path === '/ustawienia') await screen.findByRole('button', { name: pl.settings.save });
      if (path === '/') await screen.findAllByRole('article');
      expect(await axe(container)).toHaveNoViolations();
    },
  );
});
