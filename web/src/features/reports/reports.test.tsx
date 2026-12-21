import { act, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { ReportView } from '../../api/queries';
import { pl } from '../../i18n/pl';
import { addDays } from '../../lib/dates';
import * as fx from '../../test/fixtures';
import { renderApp, signedIn } from '../../test/render';
import { server } from '../../test/server';

const t = pl.reports;
const problemJson = { headers: { 'content-type': 'application/problem+json' } };

beforeEach(() => signedIn());
afterEach(() => vi.useRealTimers());

describe('Reports: request form', () => {
  it('rejects an inverted range and does not call the API', async () => {
    let posts = 0;
    server.use(
      http.get('/api/reports', () => HttpResponse.json([])),
      http.post('/api/reports', () => {
        posts++;
        return HttpResponse.json({}, { status: 202 });
      }),
    );
    const user = userEvent.setup();
    renderApp('/raporty');
    const from = await screen.findByLabelText(t.form.from);
    await user.clear(from);
    await user.type(from, fx.today());
    const to = screen.getByLabelText(t.form.to);
    await user.clear(to);
    await user.type(to, addDays(fx.today(), -3));
    await user.click(screen.getByRole('button', { name: t.form.submit }));

    expect(await screen.findAllByText(t.form.errors.inverted)).not.toHaveLength(0);
    expect(posts).toBe(0);
  });

  it('rejects a range longer than 366 days', async () => {
    server.use(http.get('/api/reports', () => HttpResponse.json([])));
    const user = userEvent.setup();
    renderApp('/raporty');
    const from = await screen.findByLabelText(t.form.from);
    await user.clear(from);
    await user.type(from, addDays(fx.today(), -400));
    await user.click(screen.getByRole('button', { name: t.form.submit }));
    expect((await screen.findAllByText(t.form.errors.tooLong)).length).toBeGreaterThan(0);
  });

  it('re-sends the SAME report id when a failed request is retried (idempotency)', async () => {
    const ids: string[] = [];
    let attempt = 0;
    server.use(
      http.get('/api/reports', () => HttpResponse.json([])),
      http.post('/api/reports', async ({ request }) => {
        ids.push(((await request.json()) as { reportId: string }).reportId);
        return ++attempt === 1
          ? HttpResponse.json(fx.problem(503), { status: 503, ...problemJson })
          : HttpResponse.json({ id: ids[0] }, { status: 202 });
      }),
    );
    const user = userEvent.setup();
    renderApp('/raporty');
    await user.click(await screen.findByRole('button', { name: t.form.submit }));
    expect((await screen.findAllByText(new RegExp(t.requestFailed))).length).toBeGreaterThan(0);
    await user.click(screen.getByRole('button', { name: t.form.submit }));

    await waitFor(() => expect(ids).toHaveLength(2));
    expect(ids[1]).toBe(ids[0]);
  });
});

describe('Reports: polling', () => {
  /** Serves one status per list call, then repeats the last one; counts the calls. */
  function reportsSequence(statuses: ReportView['status'][]) {
    const state = { calls: 0 };
    server.use(
      http.get('/api/reports', () => {
        const status = statuses[Math.min(state.calls, statuses.length - 1)] ?? 'requested';
        state.calls++;
        return HttpResponse.json([
          fx.report({ status, completedAtUtc: status === 'completed' ? new Date().toISOString() : null }),
        ]);
      }),
    );
    return state;
  }

  const tick = (ms: number) => act(() => vi.advanceTimersByTimeAsync(ms));

  it('keeps polling while a report is active and stops on the terminal state', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    const state = reportsSequence(['collecting', 'rendering', 'completed']);
    renderApp('/raporty');

    expect(await screen.findByText(t.status.collecting)).toBeVisible();
    expect(screen.getByText(t.polling)).toBeVisible();

    await tick(2_100);
    expect(await screen.findByText(t.status.rendering)).toBeVisible();
    await tick(2_100);
    expect(await screen.findByText(t.status.completed)).toBeVisible();
    expect(await screen.findByText(/Raport za okres .*: Gotowy\./)).toBeVisible(); // live-region announcement

    const callsAtTerminal = state.calls;
    expect(callsAtTerminal).toBe(3);
    await tick(120_000); // far beyond every backoff step
    expect(state.calls).toBe(callsAtTerminal);
    expect(screen.queryByText(t.polling)).not.toBeInTheDocument();
  });

  it('also stops on a failed report and shows the reason in plain Polish', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    const state = { calls: 0 };
    server.use(
      http.get('/api/reports', () => {
        state.calls++;
        return HttpResponse.json([
          fx.report({ status: 'failed', failureCode: 'timed_out', failedStep: 'render' }),
        ]);
      }),
    );
    renderApp('/raporty');
    expect(await screen.findByText(t.failure.timed_out)).toBeVisible();
    expect(screen.queryByRole('button', { name: /Pobierz raport PDF/ })).not.toBeInTheDocument();
    const calls = state.calls;
    await tick(60_000);
    expect(state.calls).toBe(calls);
  });
});

describe('Reports: download', () => {
  it('fetches the PDF with the bearer header (never a token in the URL) and confirms', async () => {
    let auth: string | null = null;
    let url = '';
    server.use(
      http.get('/api/reports', () => HttpResponse.json([fx.report({ status: 'completed' })])),
      http.get('/api/reports/:id/download', ({ request }) => {
        auth = request.headers.get('authorization');
        url = request.url;
        return new HttpResponse(new Uint8Array([0x25, 0x50, 0x44, 0x46]), {
          headers: { 'content-type': 'application/pdf' },
        });
      }),
    );
    const createObjectURL = vi.fn(() => 'blob:test');
    URL.createObjectURL = createObjectURL;
    URL.revokeObjectURL = vi.fn();
    const user = userEvent.setup();
    renderApp('/raporty');
    const item = await screen.findByRole('article');
    await user.click(within(item).getByRole('button', { name: /Pobierz raport PDF/ }));

    expect(await screen.findByText(t.downloaded)).toBeVisible();
    expect(auth).toBe('Bearer test-token');
    expect(url).not.toContain('test-token');
    expect(createObjectURL).toHaveBeenCalledOnce();
  });

  it('shows a mapped error when the file is gone', async () => {
    server.use(
      http.get('/api/reports', () => HttpResponse.json([fx.report({ status: 'completed' })])),
      http.get('/api/reports/:id/download', () =>
        HttpResponse.json(fx.problem(404, 'reports.file_missing'), { status: 404, ...problemJson }),
      ),
    );
    const user = userEvent.setup();
    renderApp('/raporty');
    const item = await screen.findByRole('article');
    await user.click(within(item).getByRole('button', { name: /Pobierz raport PDF/ }));
    expect(
      await screen.findByText(`${t.downloadFailed} ${pl.errors.byCode['reports.file_missing']}`),
    ).toBeVisible();
  });
});
