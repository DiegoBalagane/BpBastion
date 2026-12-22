import { readFile } from 'node:fs/promises';
import { expect, test } from '@playwright/test';
import { consentPl } from '../src/i18n/privacy';
import { pl } from '../src/i18n/pl';
import { accountLink, messagesTo, normalize, pdfText, throwawayUser } from './support';

/**
 * The stack must run with open registration (REGISTRATION_ENABLED=true).
 *
 * Acceptance scenario (stage 10): register -> confirm the address -> sign in -> record a critical reading -> alert visible -> e-mail arrives ->
 * request a report -> Completed -> the downloaded file is a valid PDF carrying the disclaimer.
 * No fixed sleeps: every wait is on an observable condition (web-first assertions and expect.poll).
 */
const user = throwawayUser();

test.afterEach(async ({ page }) => {
  // Remove the throwaway account (GDPR erasure endpoint) so reruns leave nothing behind. page.request shares the
  // browser context, so it carries the HttpOnly refresh cookie. Best effort: a failed run may not have registered.
  const request = page.request;
  const refreshed = await request
    .post('/api/auth/refresh', { headers: { 'X-BP-CSRF': '1' } })
    .catch(() => null);
  if (!refreshed?.ok()) return;
  const { accessToken } = (await refreshed.json()) as { accessToken: string };
  await request.delete('/api/me', {
    headers: { Authorization: `Bearer ${accessToken}` },
    data: { password: user.password },
  });
});

test('register, critical reading, alert, e-mail, report, PDF', async ({ page }) => {
  // 1. Register, confirm the address through the e-mailed link, sign in.
  await page.goto('/rejestracja');
  await page.getByLabel(pl.auth.displayName).fill(user.displayName);
  await page.getByLabel(pl.auth.email).fill(user.email);
  await page.getByLabel(pl.auth.password, { exact: true }).fill(user.password);
  await page.getByRole('checkbox', { name: consentPl.checkbox }).check();
  await page.getByRole('button', { name: pl.auth.submitRegister }).click();
  await expect(page.getByText(pl.auth.registered)).toBeVisible();

  let link: string | null = null;
  await expect
    .poll(async () => (link = await accountLink(user.email)), {
      message: 'confirmation e-mail in Mailpit',
      timeout: 60_000,
    })
    .not.toBeNull();
  await page.goto(link!);
  await page.getByLabel(pl.auth.password, { exact: true }).fill(user.password);
  await page.getByRole('button', { name: pl.account.confirmSubmit }).click();
  await expect(page.getByText(pl.account.confirmDone)).toBeVisible();

  await page.getByRole('link', { name: pl.account.toLogin }).click();
  await page.getByLabel(pl.auth.email).fill(user.email);
  await page.getByLabel(pl.auth.password, { exact: true }).fill(user.password);
  await page.getByRole('button', { name: pl.auth.submitLogin }).click();
  await expect(page.getByRole('heading', { level: 1, name: pl.pages.today.title })).toBeVisible();

  // 2. Record a critical reading in the morning slot.
  const morning = page.getByRole('article', { name: pl.slots.morning });
  await morning.getByRole('button', { name: pl.today.add }).click();
  const form = page.getByRole('form', { name: pl.today.form.titleAdd });
  await form.getByLabel(pl.today.form.systolic).fill('190');
  await form.getByLabel(pl.today.form.diastolic).fill('115');
  await form.getByRole('button', { name: pl.today.form.save }).click();
  await expect(page.getByText(pl.today.saved)).toBeVisible();

  // BR-7: the persistent banner with the 112 guidance.
  const banner = page.getByRole('alert', { name: pl.today.critical.title });
  await expect(banner).toContainText('112');
  await expect(banner).toContainText('190/115');

  // 3. The alert appears (raised in-process after the commit, but the list is refetched on demand).
  await page
    .getByRole('navigation', { name: pl.a11y.mainNav })
    .getByRole('link', { name: pl.nav.alerts })
    .click();
  await expect(page.getByRole('heading', { level: 1, name: pl.pages.alerts.title })).toBeVisible();
  const alertCard = page.getByRole('article', { name: pl.alerts.types['criticalReading'] ?? '' });
  await expect(alertCard).toBeVisible();
  await expect(alertCard).toContainText(pl.alerts.severity.critical);

  // 4. The ALARM e-mail reaches Mailpit through outbox -> RabbitMQ -> Worker -> SMTP.
  await expect
    .poll(async () => (await messagesTo(user.email)).map((m) => m.Subject), {
      message: 'alert e-mail in Mailpit',
      timeout: 60_000,
      intervals: [500, 1_000, 2_000],
    })
    .toContainEqual(expect.stringContaining('ALARM'));

  // 5. Request a report for the default range and wait for the terminal state by polling the UI.
  await page
    .getByRole('navigation', { name: pl.a11y.mainNav })
    .getByRole('link', { name: pl.nav.reports })
    .click();
  await expect(page.getByRole('heading', { level: 1, name: pl.pages.reports.title })).toBeVisible();
  await page.getByRole('button', { name: pl.reports.form.submit }).click();
  const item = page
    .getByRole('article')
    .filter({ has: page.getByRole('heading', { level: 3 }) })
    .first();
  await expect(item.getByText(new RegExp(`${pl.reports.status.completed}$`))).toBeVisible({
    timeout: 120_000,
  });

  // 6. Download: a real PDF with the disclaimer.
  const downloadPromise = page.waitForEvent('download');
  await item.getByRole('button', { name: /Pobierz raport PDF/ }).click();
  const download = await downloadPromise;
  const path = await download.path();
  const bytes = new Uint8Array(await readFile(path));

  expect(new TextDecoder().decode(bytes.slice(0, 5))).toBe('%PDF-');
  expect(new TextDecoder().decode(bytes.slice(-1024))).toContain('%%EOF');
  const { pages, text } = await pdfText(bytes);
  expect(pages).toBeGreaterThanOrEqual(1);
  expect(text).toContain(normalize(pl.disclaimer));
  expect(text).toMatch(/190[,.]0\/115[,.]0/); // the recorded reading, formatted by the report
  expect(text).toContain('Wartość krytyczna'); // and the critical alert section

  // The report e-mail (with the PDF attached) arrives as well.
  await expect
    .poll(async () => (await messagesTo(user.email)).some((m) => m.Attachments > 0), {
      message: 'report e-mail with attachment',
      timeout: 60_000,
    })
    .toBe(true);

  // Nothing leaked into web storage.
  const stored = await page.evaluate(() =>
    JSON.stringify({ ...window.localStorage, ...window.sessionStorage }),
  );
  expect(stored).not.toContain(user.password);
});
