import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { beforeEach, describe, expect, it } from 'vitest';
import type { AlertView } from '../../api/queries';
import { pl } from '../../i18n/pl';
import * as fx from '../../test/fixtures';
import { renderApp, signedIn } from '../../test/render';
import { server } from '../../test/server';

const t = pl.alerts;
const CRITICAL = t.types['criticalReading'] ?? '';
let store: AlertView[];
let statusQueries: (string | null)[];

beforeEach(() => {
  signedIn();
  store = [fx.alert()];
  statusQueries = [];
  server.use(
    http.get('/api/alerts', ({ request }) => {
      const status = new URL(request.url).searchParams.get('status');
      statusQueries.push(status);
      return HttpResponse.json(store.filter((a) => status === null || a.status === status));
    }),
    http.get('/api/analysis/detector-comparison', () =>
      HttpResponse.json({ from: fx.today(), to: fx.today(), detectors: [], totals: [], days: [] }),
    ),
  );
});

describe('Alerts list', () => {
  it('shows severity as text with the detector, explanation and an accessible acknowledge button', async () => {
    renderApp('/alerty');
    const card = await screen.findByRole('article', { name: CRITICAL });
    expect(within(card).getByText(t.severity.critical)).toBeVisible();
    expect(within(card).getByText(fx.alert().explanation)).toBeVisible();
    expect(within(card).getByText('critical-threshold')).toBeVisible();
    expect(within(card).getByRole('button', { name: t.acknowledgeFor(CRITICAL) })).toBeVisible();
  });

  it('shows a friendly empty state', async () => {
    store = [];
    renderApp('/alerty');
    expect(await screen.findByText(t.emptyOpen)).toBeVisible();
    expect(screen.getByText(t.emptyOpenHint)).toBeVisible();
  });

  it('filters by status through the API', async () => {
    store = [
      fx.alert({ id: 'a1' }),
      fx.alert({ id: 'a2', status: 'acknowledged', acknowledgedAtUtc: new Date().toISOString() }),
    ];
    const user = userEvent.setup();
    renderApp('/alerty');
    await screen.findAllByRole('article');
    expect(screen.getAllByRole('article')).toHaveLength(1);

    await user.click(screen.getByRole('radio', { name: t.filters.all }));
    expect(await screen.findAllByRole('article')).toHaveLength(2);
    expect(statusQueries).toContain('open');
    expect(statusQueries.at(-1)).toBeNull();
  });
});

describe('Alerts: acknowledge flow', () => {
  it('posts the acknowledge, announces success and the alert leaves the open list', async () => {
    let acked: string | undefined;
    server.use(
      http.post('/api/alerts/:id/acknowledge', ({ params }) => {
        acked = String(params['id']);
        store = store.map((a) => ({ ...a, status: 'acknowledged' as const }));
        return HttpResponse.json(store[0]);
      }),
    );
    const user = userEvent.setup();
    renderApp('/alerty');
    await user.click(await screen.findByRole('button', { name: t.acknowledgeFor(CRITICAL) }));

    expect(await screen.findByText(t.acknowledged)).toBeVisible();
    expect(acked).toBe('a1');
    expect(await screen.findByText(t.emptyOpen)).toBeVisible();
    expect(screen.queryByRole('article')).not.toBeInTheDocument();
  });

  it('maps a not-found problem to Polish text and keeps the alert', async () => {
    server.use(
      http.post('/api/alerts/:id/acknowledge', () =>
        HttpResponse.json(fx.problem(404, 'alerts.not_found'), {
          status: 404,
          headers: { 'content-type': 'application/problem+json' },
        }),
      ),
    );
    const user = userEvent.setup();
    renderApp('/alerty');
    await user.click(await screen.findByRole('button', { name: t.acknowledgeFor(CRITICAL) }));

    expect(
      await screen.findByText(`${t.acknowledgeFailed} ${pl.errors.byCode['alerts.not_found']}`),
    ).toBeVisible();
    expect(screen.getByRole('article', { name: CRITICAL })).toBeVisible();
  });
});
