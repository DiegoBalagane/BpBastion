import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { api } from '../api/client';
import { pl } from '../i18n/pl';
import * as fx from '../test/fixtures';
import { renderApp, signedIn, signedOut } from '../test/render';
import { server } from '../test/server';
import { safeReturnPath } from './returnPath';
import { getAccessToken } from './tokenStore';

const t = pl.auth;
const token = (value = 'tok') =>
  HttpResponse.json({ accessToken: value, expiresAt: new Date(Date.now() + 600_000).toISOString() });
const problemJson = { headers: { 'content-type': 'application/problem+json' } };

describe('Auth guard', () => {
  it('redirects an anonymous visitor to the login page', async () => {
    signedOut();
    const { router } = renderApp('/historia');
    expect(await screen.findByRole('heading', { level: 1, name: t.loginTitle })).toBeVisible();
    expect(router.state.location.pathname).toBe('/logowanie');
    expect(screen.queryByRole('navigation', { name: pl.a11y.mainNav })).not.toBeInTheDocument();
  });

  it('restores the session silently from the refresh cookie and shows the app', async () => {
    signedIn();
    server.use(http.get('/api/days/:date', () => HttpResponse.json(fx.emptyDay())));
    renderApp('/');
    expect(await screen.findByRole('heading', { level: 1, name: pl.pages.today.title })).toBeVisible();
    expect(screen.getByRole('navigation', { name: pl.a11y.mainNav })).toBeVisible();
    expect(getAccessToken()).toBe('test-token');
  });

  it('sends a signed-in user away from the login page', async () => {
    signedIn();
    server.use(http.get('/api/days/:date', () => HttpResponse.json(fx.emptyDay())));
    const { router } = renderApp('/logowanie');
    await waitFor(() => expect(router.state.location.pathname).toBe('/'));
  });

  it('keeps the access token out of web storage and the DOM', async () => {
    signedIn();
    server.use(http.get('/api/days/:date', () => HttpResponse.json(fx.emptyDay())));
    renderApp('/');
    await screen.findByRole('heading', { level: 1, name: pl.pages.today.title });
    expect(JSON.stringify({ ...window.localStorage })).not.toContain('test-token');
    expect(JSON.stringify({ ...window.sessionStorage })).not.toContain('test-token');
    expect(document.body.innerHTML).not.toContain('test-token');
  });
});

describe('Login form', () => {
  it('requires e-mail and password before calling the API', async () => {
    signedOut();
    let calls = 0;
    server.use(http.post('/api/auth/login', () => (calls++, token())));
    const user = userEvent.setup();
    renderApp('/logowanie');
    await user.click(await screen.findByRole('button', { name: t.submitLogin }));
    expect(await screen.findAllByText(t.required)).toHaveLength(2);
    expect(calls).toBe(0);
  });

  it('shows the uniform Polish message for invalid credentials, never the server text', async () => {
    signedOut();
    server.use(
      http.post('/api/auth/login', () =>
        HttpResponse.json(
          { ...fx.problem(401, 'auth.invalid_credentials'), detail: 'User anna@x.test not found' },
          {
            status: 401,
            ...problemJson,
          },
        ),
      ),
    );
    const user = userEvent.setup();
    renderApp('/logowanie');
    await user.type(await screen.findByLabelText(t.email), 'anna@example.test');
    await user.type(screen.getByLabelText(t.password), 'wrong-password-123');
    await user.click(screen.getByRole('button', { name: t.submitLogin }));

    expect(await screen.findByText(pl.errors.byCode['auth.invalid_credentials'] ?? '')).toBeVisible();
    expect(screen.queryByText(/not found/)).not.toBeInTheDocument();
  });

  it('logs in and lands on the page the user originally wanted', async () => {
    signedOut();
    server.use(
      http.post('/api/auth/login', () => token('fresh')),
      http.get('/api/settings', () => HttpResponse.json(fx.settings())),
      http.get('/api/history', () => HttpResponse.json(fx.history())),
      http.get('/api/stats/summary', () => HttpResponse.json(fx.summary())),
      http.get('/api/stats/variability', () => HttpResponse.json(fx.variability())),
      http.get('/api/alerts', () => HttpResponse.json([])),
    );
    const user = userEvent.setup();
    const { router } = renderApp('/historia');
    await user.type(await screen.findByLabelText(t.email), 'anna@example.test');
    await user.type(screen.getByLabelText(t.password), 'a-long-valid-password');
    await user.click(screen.getByRole('button', { name: t.submitLogin }));

    await waitFor(() => expect(router.state.location.pathname).toBe('/historia'));
    expect(getAccessToken()).toBe('fresh');
  });
});

describe('Register form', () => {
  it('requires a display name as well', async () => {
    signedOut();
    const user = userEvent.setup();
    renderApp('/rejestracja');
    await user.click(await screen.findByRole('button', { name: t.submitRegister }));
    expect(await screen.findAllByText(t.required)).toHaveLength(3);
  });
});

describe('Token refresh handling', () => {
  it('on a 401 refreshes once and replays the request, including its body', async () => {
    signedIn();
    let refreshes = 0;
    const seen: { auth: string | null; body: unknown }[] = [];
    server.use(
      http.post('/api/auth/refresh', () => (refreshes++, token(refreshes === 1 ? 'old' : 'rotated'))),
      http.post('/api/readings', async ({ request }) => {
        const auth = request.headers.get('authorization');
        seen.push({ auth, body: await request.json() });
        return auth === 'Bearer rotated'
          ? HttpResponse.json({ readingId: 'r' }, { status: 201 })
          : new HttpResponse(null, { status: 401 });
      }),
    );
    // Prime the session (token "old"), then write.
    renderApp('/');
    await waitFor(() => expect(getAccessToken()).toBe('old'));

    const body = {
      systolic: 120,
      diastolic: 80,
      pulse: null,
      note: null,
      date: fx.today(),
      slot: 'morning' as const,
    };
    const res = await api.POST('/api/readings', { body });

    expect(res.response.status).toBe(201);
    expect(refreshes).toBe(2);
    expect(seen).toEqual([
      { auth: 'Bearer old', body },
      { auth: 'Bearer rotated', body },
    ]);
  });

  it('does not loop: a second 401 after the refresh is returned to the caller', async () => {
    signedIn();
    let posts = 0;
    server.use(
      http.get('/api/days/:date', () => HttpResponse.json(fx.emptyDay())),
      http.post('/api/readings', () => (posts++, new HttpResponse(null, { status: 401 }))),
    );
    renderApp('/');
    await waitFor(() => expect(getAccessToken()).toBe('test-token'));
    const res = await api.POST('/api/readings', {
      body: { systolic: 120, diastolic: 80, pulse: null, note: null, date: fx.today(), slot: 'morning' },
    });
    expect(res.response.status).toBe(401);
    expect(posts).toBe(2);
  });

  it('ends the session when the refresh itself is rejected', async () => {
    signedIn();
    server.use(http.get('/api/days/:date', () => HttpResponse.json(fx.emptyDay())));
    const { router } = renderApp('/');
    await screen.findByRole('heading', { level: 1, name: pl.pages.today.title });

    server.use(
      http.get('/api/alerts', () => new HttpResponse(null, { status: 401 })),
      http.post('/api/auth/refresh', () => new HttpResponse(null, { status: 401 })),
    );
    await api.GET('/api/alerts', { params: { query: {} } });

    await waitFor(() => expect(router.state.location.pathname).toBe('/logowanie'));
    expect(getAccessToken()).toBeNull();
  });

  it('does not try to refresh when the failing call is an auth call', async () => {
    signedOut();
    let refreshes = 0;
    server.use(
      http.post('/api/auth/refresh', () => (refreshes++, new HttpResponse(null, { status: 401 }))),
      http.post('/api/auth/login', () => new HttpResponse(null, { status: 401 })),
    );
    renderApp('/logowanie');
    await waitFor(() => expect(refreshes).toBe(1)); // the silent restore on load
    await api.POST('/api/auth/login', { body: { email: 'a@b.cc', password: 'x' } });
    expect(refreshes).toBe(1);
  });
});

describe('safeReturnPath', () => {
  it.each([
    ['/historia', '/historia'],
    ['//evil.example', '/'],
    ['https://evil.example', '/'],
    ['historia', '/'],
    [undefined, '/'],
    [42, '/'],
  ])('%s -> %s', (input, expected) => {
    expect(safeReturnPath(input)).toBe(expected);
  });
});
