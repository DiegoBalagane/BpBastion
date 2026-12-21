import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { axe } from 'jest-axe';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { pl } from '../../i18n/pl';
import { problem, day, emptyDay, reading, slot, today } from '../../test/fixtures';
import { renderApp, signedIn } from '../../test/render';
import { server } from '../../test/server';

const f = pl.today.form;

async function openMorningForm(user: ReturnType<typeof userEvent.setup>) {
  const card = await screen.findByRole('article', { name: pl.slots.morning });
  await user.click(within(card).getByRole('button', { name: pl.today.add }));
  return within(await screen.findByRole('form', { name: f.titleAdd }));
}

describe('Today: slot status', () => {
  it('shows each slot status as text, not only as colour or glyph', async () => {
    signedIn();
    server.use(
      http.get('/api/days/:date', () =>
        HttpResponse.json(day([slot('morning', 'done', [reading(120, 78)]), slot('evening', 'overdue')])),
      ),
    );
    renderApp('/');

    const morning = await screen.findByRole('article', { name: pl.slots.morning });
    const evening = screen.getByRole('article', { name: pl.slots.evening });
    expect(within(morning).getByText(pl.slots.done)).toBeVisible();
    expect(within(evening).getByText(pl.slots.overdue)).toBeVisible();
  });

  it('shows the missing status and the slot window', async () => {
    signedIn();
    server.use(http.get('/api/days/:date', () => HttpResponse.json(emptyDay())));
    renderApp('/');
    const morning = await screen.findByRole('article', { name: pl.slots.morning });
    expect(within(morning).getByText(pl.slots.missing)).toBeVisible();
    expect(within(morning).getByText(pl.today.slotTime('07:00', '09:00'))).toBeVisible();
  });

  it('classifies a session average with a neutral text label', async () => {
    signedIn();
    const s = slot('morning', 'done', [reading(136, 80)]);
    s.average = { systolic: 136, diastolic: 80, pulse: null, pulsePressure: 56 };
    server.use(http.get('/api/days/:date', () => HttpResponse.json(day([s, slot('evening', 'missing')]))));
    renderApp('/');
    const morning = await screen.findByRole('article', { name: pl.slots.morning });
    expect(within(morning).getByText(pl.status.elevated)).toBeVisible();
  });
});

describe('Today: reading form validation', () => {
  it('shows required, range and order messages and does not call the API', async () => {
    signedIn();
    let posts = 0;
    server.use(
      http.get('/api/days/:date', () => HttpResponse.json(emptyDay())),
      http.post('/api/readings', () => {
        posts++;
        return HttpResponse.json({});
      }),
    );
    const user = userEvent.setup();
    renderApp('/');
    const form = await openMorningForm(user);

    await user.click(form.getByRole('button', { name: f.save }));
    expect(await form.findAllByText(f.errors.required)).toHaveLength(2);
    expect(form.getByRole('alert')).toHaveTextContent(f.summary);

    await user.type(form.getByLabelText(f.systolic), '300');
    expect(form.getByText(f.errors.systolicRange)).toBeVisible();

    await user.clear(form.getByLabelText(f.systolic));
    await user.type(form.getByLabelText(f.systolic), '90');
    await user.type(form.getByLabelText(f.diastolic), '95');
    await user.click(form.getByRole('button', { name: f.save }));
    expect(await form.findByText(f.errors.order)).toBeVisible();
    expect(form.getByLabelText(f.diastolic)).toHaveAttribute('aria-invalid', 'true');
    expect(posts).toBe(0);
  });
});

describe('Today: submit', () => {
  it('sends the typed values, then shows the saved reading', async () => {
    signedIn();
    let stored: ReturnType<typeof reading>[] = [];
    let body: unknown;
    server.use(
      http.get('/api/days/:date', () =>
        HttpResponse.json(
          day([slot('morning', stored.length ? 'done' : 'missing', stored), slot('evening', 'missing')]),
        ),
      ),
      http.post('/api/readings', async ({ request }) => {
        body = await request.json();
        stored = [reading(122, 79, 'new')];
        return HttpResponse.json({ readingId: 'new' }, { status: 201 });
      }),
    );
    const user = userEvent.setup();
    renderApp('/');
    const form = await openMorningForm(user);

    await user.type(form.getByLabelText(f.systolic), '122');
    await user.type(form.getByLabelText(f.diastolic), '79');
    await user.click(form.getByRole('button', { name: f.save }));

    expect(await screen.findByText(pl.today.saved)).toBeVisible();
    expect(body).toMatchObject({
      systolic: 122,
      diastolic: 79,
      pulse: null,
      note: null,
      slot: 'morning',
      date: today(),
    });
    const card = screen.getByRole('article', { name: pl.slots.morning });
    expect(within(card).getByLabelText(pl.today.ariaReading(1, `122/79 ${pl.today.unit}`))).toBeVisible();
  });

  it('maps a ProblemDetails code to Polish text and keeps the form open', async () => {
    signedIn();
    server.use(
      http.get('/api/days/:date', () => HttpResponse.json(emptyDay())),
      http.post('/api/readings', () =>
        HttpResponse.json(problem(409, 'concurrency.conflict'), {
          status: 409,
          headers: { 'content-type': 'application/problem+json' },
        }),
      ),
    );
    const user = userEvent.setup();
    renderApp('/');
    const form = await openMorningForm(user);
    await user.type(form.getByLabelText(f.systolic), '120');
    await user.type(form.getByLabelText(f.diastolic), '80');
    await user.click(form.getByRole('button', { name: f.save }));

    expect(await form.findByText(new RegExp(pl.errors.byCode['concurrency.conflict'] ?? ''))).toBeVisible();
    expect(form.getByLabelText(f.systolic)).toHaveValue('120');
  });

  it('falls back to the status text when the code is unknown (429)', async () => {
    signedIn();
    server.use(
      http.get('/api/days/:date', () => HttpResponse.json(emptyDay())),
      http.post('/api/readings', () => HttpResponse.json(problem(429), { status: 429 })),
    );
    const user = userEvent.setup();
    renderApp('/');
    const form = await openMorningForm(user);
    await user.type(form.getByLabelText(f.systolic), '120');
    await user.type(form.getByLabelText(f.diastolic), '80');
    await user.click(form.getByRole('button', { name: f.save }));
    expect(await form.findByText(new RegExp(pl.errors.byStatus[429] ?? ''))).toBeVisible();
  });
});

describe('Today: critical reading (BR-7)', () => {
  it('shows the persistent banner with the value and the 112 guidance', async () => {
    signedIn();
    server.use(
      http.get('/api/days/:date', () =>
        HttpResponse.json(day([slot('morning', 'done', [reading(190, 115)]), slot('evening', 'missing')])),
      ),
    );
    renderApp('/');
    const banner = await screen.findByRole('alert', { name: pl.today.critical.title });
    expect(within(banner).getByText(pl.today.critical.title)).toBeVisible();
    expect(banner).toHaveTextContent('112');
    expect(banner).toHaveTextContent('190/115');
    expect(within(banner).getByRole('link', { name: '112' })).toHaveAttribute('href', 'tel:112');
  });

  it('shows no banner for a high but not critical reading', async () => {
    signedIn();
    server.use(
      http.get('/api/days/:date', () =>
        HttpResponse.json(day([slot('morning', 'done', [reading(179, 109)]), slot('evening', 'missing')])),
      ),
    );
    renderApp('/');
    await screen.findByRole('article', { name: pl.slots.morning });
    expect(screen.queryByRole('alert', { name: pl.today.critical.title })).not.toBeInTheDocument();
  });
});

describe('Today: accessibility', () => {
  it('has no axe violations with the form open, errors shown and a critical banner', async () => {
    signedIn();
    server.use(
      http.get('/api/days/:date', () =>
        HttpResponse.json(day([slot('morning', 'done', [reading(190, 115)]), slot('evening', 'missing')])),
      ),
    );
    const user = userEvent.setup();
    const { container } = renderApp('/');
    const evening = await screen.findByRole('article', { name: pl.slots.evening });
    await user.click(within(evening).getByRole('button', { name: pl.today.add }));
    await user.click(await screen.findByRole('button', { name: f.save }));
    await screen.findAllByText(f.errors.required);
    expect(await axe(container)).toHaveNoViolations();
  });
});
