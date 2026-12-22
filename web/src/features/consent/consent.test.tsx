import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { axe } from 'jest-axe';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { pl } from '../../i18n/pl';
import { consentPl, privacyPl } from '../../i18n/privacy';
import { CONSENT_VERSION } from '../../lib/consent';
import * as fx from '../../test/fixtures';
import { mockHealthyApi } from '../../test/handlers';
import { renderApp, signedIn, signedOut } from '../../test/render';
import { server } from '../../test/server';

const none = () => fx.consent({ granted: false, grantedVersion: null, grantedAt: null });

describe('health data consent', () => {
  it('registration needs the separate box and sends the version it showed', async () => {
    signedOut();
    let body: unknown;
    server.use(
      http.post('/api/auth/register', async ({ request }) => {
        body = await request.json();
        return new HttpResponse(null, { status: 202 });
      }),
    );
    const user = userEvent.setup();
    renderApp('/rejestracja');
    await user.type(await screen.findByLabelText(pl.auth.displayName), 'Anna');
    await user.type(screen.getByLabelText(pl.auth.email), 'anna@example.test');
    await user.type(screen.getByLabelText(pl.auth.password), 'correct-horse-battery');
    const box = screen.getByRole('checkbox', { name: consentPl.checkbox });
    expect(box).not.toBeChecked();

    await user.click(screen.getByRole('button', { name: pl.auth.submitRegister }));
    expect(await screen.findByText(consentPl.required)).toBeVisible();
    expect(body).toBeUndefined();

    await user.click(box);
    await user.click(screen.getByRole('button', { name: pl.auth.submitRegister }));
    await waitFor(() => expect(body).toMatchObject({ healthConsentVersion: CONSENT_VERSION }));
  });

  it('asks an existing account before showing any health data, then lets it in', async () => {
    signedIn();
    mockHealthyApi();
    let granted = false;
    let healthCalls = 0;
    server.use(
      http.get('/api/me/consent', () => HttpResponse.json(granted ? fx.consent() : none())),
      http.post('/api/me/consent', () => {
        granted = true;
        return new HttpResponse(null, { status: 204 });
      }),
      http.get('/api/days/:date', () => (healthCalls++, HttpResponse.json(fx.emptyDay()))),
    );
    const user = userEvent.setup();
    const { container } = renderApp('/');
    expect(await screen.findByRole('heading', { level: 1, name: consentPl.gateTitle })).toBeVisible();
    expect(screen.getByRole('button', { name: pl.settings.export.button })).toBeVisible();
    expect(screen.getByRole('button', { name: pl.settings.delete.open })).toBeVisible();
    expect(healthCalls).toBe(0);
    expect(await axe(container)).toHaveNoViolations();

    await user.click(screen.getByRole('checkbox', { name: consentPl.checkbox }));
    await user.click(screen.getByRole('button', { name: consentPl.gateSubmit }));
    expect(await screen.findByRole('heading', { level: 1, name: pl.pages.today.title })).toBeVisible();
  });

  it('can be withdrawn in the settings, which closes the views', async () => {
    signedIn();
    mockHealthyApi();
    let granted = true;
    server.use(
      http.get('/api/me/consent', () => HttpResponse.json(granted ? fx.consent() : none())),
      http.delete('/api/me/consent', () => {
        granted = false;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const user = userEvent.setup();
    renderApp('/ustawienia');
    await user.click(await screen.findByRole('button', { name: consentPl.withdraw }));
    await user.click(screen.getByRole('button', { name: consentPl.confirmWithdraw, hidden: true }));
    expect(await screen.findByRole('heading', { level: 1, name: consentPl.gateTitle })).toBeVisible();
  });

  it('the privacy policy is public, linked from the footer and marks what is still missing', async () => {
    signedOut();
    const { container } = renderApp('/polityka-prywatnosci');
    expect(await screen.findByRole('heading', { level: 1, name: privacyPl.title })).toBeVisible();
    expect(screen.getByRole('link', { name: privacyPl.link })).toHaveAttribute(
      'href',
      '/polityka-prywatnosci',
    );
    expect(container.querySelectorAll('mark').length).toBeGreaterThan(0);
    expect(await axe(container)).toHaveNoViolations();
  });
});
