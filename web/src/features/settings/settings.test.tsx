import { fireEvent, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { beforeEach, describe, expect, it } from 'vitest';
import { pl } from '../../i18n/pl';
import * as fx from '../../test/fixtures';
import { renderApp, signedIn } from '../../test/render';
import { server } from '../../test/server';
import { validateSettings, type FormValues } from './validation';

const t = pl.settings;

beforeEach(() => signedIn());

const group = (name: string) => within(screen.getByRole('group', { name }));

async function setup() {
  const user = userEvent.setup();
  renderApp('/ustawienia');
  await screen.findByRole('button', { name: t.save });
  return user;
}

async function typeInto(user: ReturnType<typeof userEvent.setup>, el: HTMLElement, value: string) {
  await user.clear(el);
  await user.type(el, value);
}

describe('Settings: validation', () => {
  it('disables save until something changes', async () => {
    await setup();
    expect(screen.getByRole('button', { name: t.save })).toBeDisabled();
  });

  it('rejects thresholds outside the safe bounds and names the allowed range', async () => {
    const user = await setup();
    await typeInto(user, group(t.thresholdGroup.normal).getByLabelText(t.systolicShort), '150');
    await user.click(screen.getByRole('button', { name: t.save }));
    expect(await screen.findAllByText(t.thresholdErrors.range(100, 140))).not.toHaveLength(0);
  });

  it('rejects thresholds that do not rise: normal <= elevated < critical', async () => {
    const user = await setup();
    await typeInto(user, group(t.thresholdGroup.elevated).getByLabelText(t.systolicShort), '125');
    await user.click(screen.getByRole('button', { name: t.save }));
    expect((await screen.findAllByText(t.thresholdErrors.order)).length).toBeGreaterThan(0);
  });

  it('requires the morning slot to be earlier than the evening slot', async () => {
    const user = await setup();
    fireEvent.change(screen.getByLabelText(t.morning), { target: { value: '21:00' } });
    await user.click(screen.getByRole('button', { name: t.save }));
    expect((await screen.findAllByText(t.scheduleErrors.order)).length).toBeGreaterThan(0);
  });

  it('asks for the current password only when the e-mail changes', async () => {
    const user = await setup();
    expect(screen.queryByLabelText(t.currentPassword)).not.toBeInTheDocument();

    await typeInto(user, screen.getByLabelText(t.email), 'new@example.test');
    expect(screen.getByLabelText(t.currentPassword)).toBeVisible();
    await user.click(screen.getByRole('button', { name: t.save }));
    expect((await screen.findAllByText(t.accountErrors.password)).length).toBeGreaterThan(0);
  });

  it('does not call the API while the form is invalid', async () => {
    let puts = 0;
    server.use(
      http.put('/api/settings', () => {
        puts++;
        return HttpResponse.json(fx.settings());
      }),
    );
    const user = await setup();
    await typeInto(user, screen.getByLabelText(t.grace), '999');
    await user.click(screen.getByRole('button', { name: t.save }));
    expect((await screen.findAllByText(t.scheduleErrors.grace)).length).toBeGreaterThan(0);
    expect(puts).toBe(0);
  });
});

describe('Settings: save', () => {
  it('sends the typed thresholds in the API shape and confirms', async () => {
    let body: unknown;
    server.use(
      http.put('/api/settings', async ({ request }) => {
        body = await request.json();
        return HttpResponse.json(fx.settings({ graceMinutes: 90 }));
      }),
    );
    const user = await setup();
    await typeInto(user, screen.getByLabelText(t.grace), '90');
    await typeInto(user, group(t.thresholdGroup.critical).getByLabelText(t.diastolicShort), '115');
    await user.click(screen.getByRole('button', { name: t.save }));

    expect(await screen.findByText(t.saved)).toBeVisible();
    expect(body).toMatchObject({
      graceMinutes: 90,
      morningSlotTime: '07:00:00',
      eveningSlotTime: '20:00:00',
      thresholds: { normalSystolicBelow: 130, criticalDiastolicFrom: 115, criticalSystolicFrom: 180 },
      currentPassword: null,
    });
  });

  it('maps a server-side problem code to Polish text', async () => {
    server.use(
      http.put('/api/settings', () =>
        HttpResponse.json(fx.problem(400, 'settings.thresholds_outside_safe_bounds'), {
          status: 400,
          headers: { 'content-type': 'application/problem+json' },
        }),
      ),
    );
    const user = await setup();
    await typeInto(user, screen.getByLabelText(t.grace), '60');
    await user.click(screen.getByRole('button', { name: t.save }));
    // Shown twice by design: inline in the form and as a toast (live region).
    const message = `${t.saveFailed} ${pl.errors.byCode['settings.thresholds_outside_safe_bounds']}`;
    expect((await screen.findAllByText(message)).length).toBeGreaterThan(0);
  });

  it('shows the non-medical-advice warning next to the thresholds', async () => {
    await setup();
    expect(screen.getByText(t.thresholdsWarningTitle)).toBeVisible();
  });
});

describe('validateSettings (pure)', () => {
  const ok: FormValues = {
    timeZoneId: 'Europe/Warsaw',
    morning: '07:00',
    evening: '20:00',
    grace: '120',
    normalSys: '130',
    normalDia: '80',
    elevatedSys: '135',
    elevatedDia: '85',
    criticalSys: '180',
    criticalDia: '110',
    reminderOptOut: false,
    displayName: 'Anna',
    email: 'anna@example.test',
    currentPassword: '',
  };
  const opts = {
    zones: new Set(['Europe/Warsaw']),
    originalZone: 'Europe/Warsaw',
    originalEmail: 'anna@example.test',
  };

  it('accepts the defaults', () => {
    expect(validateSettings(ok, opts)).toEqual({});
  });

  it.each([
    ['criticalSys', '161', undefined],
    ['criticalSys', '159', t.thresholdErrors.range(160, 200)],
    ['criticalSys', '201', t.thresholdErrors.range(160, 200)],
    ['normalDia', '59', t.thresholdErrors.range(60, 90)],
    ['normalDia', '91', t.thresholdErrors.range(60, 90)],
  ] as const)('bound check %s=%s', (key, v, msg) => {
    expect(validateSettings({ ...ok, [key]: v }, opts)[key]).toBe(msg);
  });

  it('rejects an unknown time zone but tolerates the already-saved one', () => {
    expect(validateSettings({ ...ok, timeZoneId: 'Mars/Base' }, opts).timeZoneId).toBe(
      t.timeZoneErrors.invalid,
    );
    expect(
      validateSettings({ ...ok, timeZoneId: 'Legacy/Zone' }, { ...opts, originalZone: 'Legacy/Zone' })
        .timeZoneId,
    ).toBeUndefined();
  });

  it('limits the grace period to 480 minutes', () => {
    expect(validateSettings({ ...ok, grace: '480' }, opts).grace).toBeUndefined();
    expect(validateSettings({ ...ok, grace: '481' }, opts).grace).toBe(t.scheduleErrors.grace);
  });
});
