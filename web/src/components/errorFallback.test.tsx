import { render, screen } from '@testing-library/react';
import { createMemoryRouter, RouterProvider, type RouteObject } from 'react-router';
import { describe, expect, it, vi } from 'vitest';
import { pl } from '../i18n/pl';
import { routes } from '../routes';
import { RouteError } from './RouteError';
import { ErrorBoundary } from './ErrorBoundary';
import { QueryClientProvider } from '@tanstack/react-query';
import { AuthProvider } from '../auth/AuthContext';
import { newQueryClient, signedIn } from '../test/render';

function Boom(): never {
  throw new TypeError('secret detail that must not be shown');
}

describe('error fallbacks keep the disclaimer', () => {
  it('RouteError (a page throws while rendering)', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => undefined);
    signedIn();
    const router = createMemoryRouter([{ path: '/', element: <Boom />, errorElement: <RouteError /> }], {
      initialEntries: ['/'],
    });
    render(<RouterProvider router={router} />);
    expect(await screen.findByText(pl.errors.network)).toBeVisible(); // TypeError -> network text, never the raw message
    expect(screen.queryByText(/secret detail/)).not.toBeInTheDocument();
    expect(screen.getByText(pl.disclaimer)).toBeVisible();
  });

  it('a failing page inside the real route table', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => undefined);
    signedIn();
    const router = createMemoryRouter(
      [
        {
          ...(routes[0] as RouteObject),
          index: false,
          children: [{ path: '*', element: <Boom /> }],
        },
      ],
      { initialEntries: ['/x'] },
    );
    render(
      <QueryClientProvider client={newQueryClient()}>
        <AuthProvider>
          <RouterProvider router={router} />
        </AuthProvider>
      </QueryClientProvider>,
    );
    expect(await screen.findByText(pl.errors.reload)).toBeVisible();
    expect(screen.getByText(pl.disclaimer)).toBeVisible();
  });

  it('ErrorBoundary outside the router', () => {
    vi.spyOn(console, 'error').mockImplementation(() => undefined);
    render(
      <ErrorBoundary>
        <Boom />
      </ErrorBoundary>,
    );
    expect(screen.getByText(pl.disclaimer)).toBeVisible();
  });
});
