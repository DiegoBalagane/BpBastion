import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { beforeEach, describe, expect, it } from 'vitest';
import { pl } from '../../i18n/pl';
import { addDays } from '../../lib/dates';
import * as fx from '../../test/fixtures';
import { renderApp, signedIn } from '../../test/render';
import { server } from '../../test/server';

const t = pl.history;
let requested: { from: string | null; to: string | null }[] = [];

function api(
  over: {
    summary?: ReturnType<typeof fx.summary>;
    variability?: ReturnType<typeof fx.variability>;
    empty?: boolean;
  } = {},
) {
  signedIn();
  requested = [];
  server.use(
    http.get('/api/history', ({ request }) => {
      const q = new URL(request.url).searchParams;
      requested.push({ from: q.get('from'), to: q.get('to') });
      return HttpResponse.json(over.empty ? { ...fx.history(), sessions: [], days: [] } : fx.history());
    }),
    http.get('/api/stats/summary', () => HttpResponse.json(over.summary ?? fx.summary())),
    http.get('/api/stats/variability', () => HttpResponse.json(over.variability ?? fx.variability())),
    http.get('/api/alerts', () => HttpResponse.json([fx.alert({ windowTo: fx.today() })])),
  );
}

beforeEach(() => api());

describe('History: range selector', () => {
  it('defaults to 30 days and requests exactly that window', async () => {
    renderApp('/historia');
    expect(await screen.findByRole('radio', { name: t.days30 })).toBeChecked();
    await waitFor(() => expect(requested.at(-1)).toEqual({ from: addDays(fx.today(), -29), to: fx.today() }));
  });

  it('switches to 7 days: the radio, the URL and the request all change', async () => {
    const user = userEvent.setup();
    const { router } = renderApp('/historia');
    await user.click(await screen.findByRole('radio', { name: t.days7 }));

    expect(await screen.findByRole('radio', { name: t.days7 })).toBeChecked();
    expect(router.state.location.search).toContain('zakres=7');
    await waitFor(() => expect(requested.at(-1)).toEqual({ from: addDays(fx.today(), -6), to: fx.today() }));
  });

  it('rejects an inverted custom range without calling the API', async () => {
    const user = userEvent.setup();
    renderApp('/historia');
    await user.click(await screen.findByRole('radio', { name: t.custom }));
    const calls = requested.length;

    const from = await screen.findByLabelText(t.from);
    const to = screen.getByLabelText(t.to);
    await user.clear(from);
    await user.type(from, fx.today());
    await user.clear(to);
    await user.type(to, addDays(fx.today(), -5));
    await user.click(screen.getByRole('button', { name: t.apply }));

    expect(await screen.findByText(t.invalidRange)).toBeVisible();
    expect(requested).toHaveLength(calls);
  });

  it('restores the range from the URL (deep link)', async () => {
    renderApp('/historia?zakres=90');
    expect(await screen.findByRole('radio', { name: t.days90 })).toBeChecked();
    await waitFor(() => expect(requested.at(-1)?.from).toBe(addDays(fx.today(), -89)));
  });
});

describe('History: table alternative to the chart', () => {
  it('shows the same sessions as a real table with headers', async () => {
    const user = userEvent.setup();
    renderApp('/historia');
    await user.click(await screen.findByRole('radio', { name: t.viewTable }));

    const table = await screen.findByRole('table', { name: t.tableCaption });
    for (const h of [t.colDate, t.colMorning, t.colEvening, t.colRolling, t.colAlerts]) {
      expect(within(table).getByRole('columnheader', { name: h })).toBeVisible();
    }
    // 3 days of data -> 3 body rows; morning 128/79 and evening 142/91 appear as text.
    expect(within(table).getAllByRole('row')).toHaveLength(4);
    expect(within(table).getAllByText('128/79')).toHaveLength(3);
    expect(within(table).getAllByText('142/91')).toHaveLength(3);
    expect(within(table).getByText(t.alertCount(1))).toBeVisible();
  });

  it('describes the chart in text and keeps the table one click away', async () => {
    renderApp('/historia');
    expect(await screen.findByRole('radio', { name: t.viewChart })).toBeChecked();
    expect(await screen.findByText(/Wykres: 6 pomiarów/)).toBeVisible();
    expect(screen.getByRole('radio', { name: t.viewTable })).toBeVisible();
  });
});

describe('History: statistics', () => {
  it('flags a preliminary home average (BR-6) with text, not only styling', async () => {
    api({ summary: fx.summary({ last7Days: fx.home({ isPreliminary: true, includedReadingCount: 8 }) }) });
    renderApp('/historia');
    const card = await screen.findByRole('region', { name: t.stats.last7 });
    expect(within(card).getByText(t.stats.preliminary)).toBeVisible();
    expect(within(card).getByText(t.stats.preliminaryHelp)).toBeVisible();
  });

  it('shows no preliminary badge for a complete window', async () => {
    renderApp('/historia');
    const card = await screen.findByRole('region', { name: t.stats.last7 });
    expect(within(card).queryByText(t.stats.preliminary)).not.toBeInTheDocument();
    expect(within(card).getByText('131,4/82,1')).toBeVisible();
  });

  it('says "za mało danych" instead of variability numbers when the BR-8 gate is not met', async () => {
    api({
      variability: fx.variability({
        status: 'insufficientData',
        daysWithData: 4,
        systolic: null,
        diastolic: null,
      }),
    });
    renderApp('/historia');
    expect(await screen.findByText(t.stats.variabilityNeed(4, 7))).toBeVisible();
    expect(screen.queryByRole('columnheader', { name: 'SD' })).not.toBeInTheDocument();
  });

  it('shows SD, CV and ARV when there is enough data', async () => {
    renderApp('/historia');
    expect(await screen.findByRole('columnheader', { name: 'SD' })).toBeVisible();
    expect(screen.getByRole('columnheader', { name: 'ARV' })).toBeVisible();
  });

  it('shows a friendly empty state for a range with no readings', async () => {
    api({ empty: true });
    renderApp('/historia');
    expect(await screen.findByText(t.empty)).toBeVisible();
    expect(screen.getByText(t.emptyHint)).toBeVisible();
  });

  it('shows a mapped error and a retry button when history fails', async () => {
    api();
    server.use(
      http.get('/api/history', () =>
        HttpResponse.json(fx.problem(503), {
          status: 503,
          headers: { 'content-type': 'application/problem+json' },
        }),
      ),
    );
    renderApp('/historia');
    expect(await screen.findByText(new RegExp(pl.errors.byStatus[503] ?? ''))).toBeVisible();
    expect(screen.getByRole('button', { name: pl.errors.retry })).toBeVisible();
  });
});
