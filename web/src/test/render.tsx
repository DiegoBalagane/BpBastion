import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { ApiError } from '../api/problem';
import { AuthProvider } from '../auth/AuthContext';
import { routes } from '../routes';
import { server } from './server';
import * as fx from './fixtures';

export function newQueryClient() {
  return new QueryClient({
    defaultOptions: {
      queries: { retry: (n, e) => !(e instanceof ApiError && e.status < 500) && n < 0, staleTime: 0 },
    },
  });
}

/** Handlers for a signed-in session (silent refresh succeeds). */
export function signedIn() {
  server.use(
    http.post('/api/auth/refresh', () =>
      HttpResponse.json({
        accessToken: 'test-token',
        expiresAt: new Date(Date.now() + 600_000).toISOString(),
      }),
    ),
    http.get('/api/settings', () => HttpResponse.json(fx.settings())),
    http.get('/api/me/mfa', () => HttpResponse.json(fx.mfaStatus())),
    http.get('/api/me/consent', () => HttpResponse.json(fx.consent())),
    http.get('/api/auth/config', () => HttpResponse.json({ registrationEnabled: true })),
  );
}

export function signedOut() {
  server.use(
    http.post('/api/auth/refresh', () => new HttpResponse(null, { status: 401 })),
    http.get('/api/auth/config', () => HttpResponse.json({ registrationEnabled: true })),
  );
}

/** Renders the real route table (layout, guards, lazy pages) at a URL. */
export function renderApp(path = '/') {
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  const queryClient = newQueryClient();
  const utils = render(
    <QueryClientProvider client={queryClient}>
      <AuthProvider>
        <RouterProvider router={router} />
      </AuthProvider>
    </QueryClientProvider>,
  );
  return { ...utils, router, queryClient };
}
