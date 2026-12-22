import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { beforeEach, describe, expect, it } from 'vitest';
import type { ReadingView } from '../../api/queries';
import { pl } from '../../i18n/pl';
import * as fx from '../../test/fixtures';
import { renderApp, signedIn } from '../../test/render';
import { server } from '../../test/server';

const t = pl.today;
let stored: ReadingView[];

beforeEach(() => {
  signedIn();
  stored = [fx.reading(142, 88, 'r1')];
  server.use(
    http.get('/api/days/:date', () =>
      HttpResponse.json(
        fx.day([
          fx.slot('morning', stored.length ? 'done' : 'missing', stored),
          fx.slot('evening', 'missing'),
        ]),
      ),
    ),
  );
});

const morning = async () => within(await screen.findByRole('article', { name: pl.slots.morning }));

describe('Today: correct a reading (BR-14)', () => {
  it('starts from the stored values, sends the corrected ones and shows them', async () => {
    let sent: { id: string; body: unknown } | undefined;
    server.use(
      http.put('/api/readings/:id', async ({ params, request }) => {
        sent = { id: String(params['id']), body: await request.json() };
        stored = [fx.reading(124, 88, 'r1')];
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const user = userEvent.setup();
    renderApp('/');
    const card = await morning();
    await user.click(card.getByRole('button', { name: new RegExp(`^${t.edit}`) }));
    const systolic = await card.findByLabelText(t.form.systolic);
    expect(systolic).toHaveValue('142');
    expect(card.getByLabelText(t.form.diastolic)).toHaveValue('88');

    await user.clear(systolic);
    await user.type(systolic, '124');
    await user.click(card.getByRole('button', { name: t.form.saveEdit }));

    expect(await card.findByText(t.updated)).toBeVisible();
    expect(sent).toEqual({ id: 'r1', body: { systolic: 124, diastolic: 88, pulse: null, note: null } });
    expect(card.getByLabelText(t.ariaReading(1, `124/88 ${t.unit}`))).toBeVisible();
  });
});

describe('Today: remove a reading (BR-14)', () => {
  it('removes only after the confirmation', async () => {
    const removed: string[] = [];
    server.use(
      http.delete('/api/readings/:id', ({ params }) => {
        removed.push(String(params['id']));
        stored = [];
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const user = userEvent.setup();
    renderApp('/');
    const card = await morning();

    await user.click(card.getByRole('button', { name: new RegExp(`^${t.remove}`) }));
    await user.click(card.getByRole('button', { name: t.cancel }));
    expect(removed).toEqual([]);

    await user.click(card.getByRole('button', { name: new RegExp(`^${t.remove}`) }));
    await user.click(card.getByRole('button', { name: t.confirmRemoveYes }));

    expect(await card.findByText(t.removed)).toBeVisible();
    expect(removed).toEqual(['r1']);
    expect(await card.findByText(t.noReadings)).toBeVisible();
  });

  it('keeps the reading and explains when the server refuses', async () => {
    server.use(
      http.delete('/api/readings/:id', () =>
        HttpResponse.json(fx.problem(409, 'concurrency.conflict'), { status: 409 }),
      ),
    );
    const user = userEvent.setup();
    renderApp('/');
    const card = await morning();
    await user.click(card.getByRole('button', { name: new RegExp(`^${t.remove}`) }));
    await user.click(card.getByRole('button', { name: t.confirmRemoveYes }));

    expect(await card.findByText(new RegExp(pl.errors.byCode['concurrency.conflict'] ?? ''))).toBeVisible();
    expect(card.getByLabelText(t.ariaReading(1, `142/88 ${t.unit}`))).toBeVisible();
  });
});

describe('Today: session capacity (BR-3)', () => {
  it('offers no fourth reading', async () => {
    stored = [fx.reading(120, 80, 'a'), fx.reading(121, 80, 'b'), fx.reading(122, 80, 'c')];
    renderApp('/');
    const card = await morning();
    expect(card.getByText(t.full)).toBeVisible();
    expect(card.queryByRole('button', { name: t.addAnother })).not.toBeInTheDocument();
  });
});
